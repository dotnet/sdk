// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.DotNet.Cli.TestApp;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Tests.Commands.Tool;

[TestClass]
public partial class SignalOwningChildExitCodeTests : SdkTest
{
    private const string ToolName = "signal-owning-tool";
    private const string ToolVersion = "1.0.0";
    private const string ReadyFileVariable = "SDK_TEST_SIGNAL_READY_FILE";

    [TestMethod]
    [DataRow("run")]
    [DataRow("manifest")]
    [DataRow("one-shot")]
    public Task ToolPreservesChildExitCodeAfterCooperativeInterrupt(string launch)
        => VerifyToolExitCodeAfterCooperativeInterrupt(launch, native: false);

    [TestMethod]
    [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)]
    public Task NativeToolRunPreservesChildExitCodeAfterCooperativeInterrupt()
    {
        RequireNativeCli();
        return VerifyToolExitCodeAfterCooperativeInterrupt("run", native: true);
    }

    private async Task VerifyToolExitCodeAfterCooperativeInterrupt(string launch, bool native)
    {
        var asset = CreateSignalHandlingApp(native ? $"native-{launch}" : launch);
        string feed = Path.Combine(asset.Path, "feed");
        string config = Path.Combine(asset.Path, "NuGet.Config");
        string packages = Path.Combine(asset.Path, "packages");
        TestCommand ToolCommand(params string[] args) => CreateCommand(asset.Path, args)
            .WithEnvironmentVariable("NUGET_PACKAGES", packages);

        File.WriteAllText(config, """
            <configuration>
              <packageSources>
                <clear />
                <add key="local" value="feed" />
              </packageSources>
            </configuration>
            """);

        ToolCommand("pack", "-o", feed, "-p:PackAsTool=true",
            $"-p:PackageId={ToolName}", $"-p:Version={ToolVersion}", $"-p:ToolCommandName={ToolName}")
            .Execute().Should().Pass();

        string[] args;
        if (launch == "one-shot")
        {
            args = ["tool", "execute", $"{ToolName}@{ToolVersion}", "--configfile", config];
        }
        else
        {
            ToolCommand("new", "tool-manifest").Execute().Should().Pass();
            ToolCommand("tool", "install", ToolName, "--version", ToolVersion, "--configfile", config)
                .Execute().Should().Pass();
            args = launch == "run" ? ["tool", "run", ToolName] : ["tool", "execute", ToolName, "--configfile", config];
        }

        await VerifyExitCodeAfterSigInt(ToolCommand(args), expectedExitCode: 3, watch: false, native);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WatchPreservesWatcherExitCodeAfterCooperativeInterrupt(bool native)
    {
        if (native)
        {
            RequireNativeCli();
        }

        var asset = CreateSignalHandlingApp(native ? "native-watch" : "managed-watch");
        File.WriteAllText(Path.Combine(asset.Path, "NuGet.Config"),
            "<configuration><packageSources><clear /></packageSources></configuration>");
        TestCommand command = CreateCommand(asset.Path, "watch", "--no-hot-reload")
            .WithEnvironmentVariable("__DOTNET_WATCH_TEST_FLAGS", "ReadKeyFromStdin")
            .WithEnvironmentVariable("DOTNET_STARTUP_HOOKS", typeof(RunApiTestApp).Assembly.Location)
            .WithEnvironmentVariable("DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER", "1")
            .WithEnvironmentVariable("MSBUILDDISABLENODEREUSE", "1");
        command.RedirectStandardInput = true;

        await VerifyExitCodeAfterSigInt(command, expectedExitCode: 0, watch: true, native);
    }

    private static void RequireNativeCli()
    {
        string nativeLibrary = OperatingSystem.IsWindows() ? "dotnet-aot.dll" : "libdotnet-aot.so";
        if (!File.Exists(Path.Combine(SdkTestContext.Current.ToolsetUnderTest.SdkFolderUnderTest, nativeLibrary)))
        {
            Assert.Inconclusive("The SDK under test does not contain the Native AOT CLI.");
        }
    }

    private TestAsset CreateSignalHandlingApp(string identifier)
    {
        var asset = TestAssetsManager.CopyTestAsset("HelloWorld", identifier: identifier).WithSource();
        File.WriteAllText(Path.Combine(asset.Path, "Program.cs"), $$"""
            using System;
            using System.IO;
            using System.Runtime.InteropServices;
            using System.Threading;

            using var interrupted = new ManualResetEventSlim();
            Console.CancelKeyPress += (_, args) =>
            {
                args.Cancel = true;
                interrupted.Set();
            };
            using var terminate = OperatingSystem.IsWindows()
                ? null
                : PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
                {
                    context.Cancel = true;
                    interrupted.Set();
                });
            string readyFile = Environment.GetEnvironmentVariable("{{ReadyFileVariable}}")!;
            File.WriteAllText(readyFile + ".tmp", Environment.ProcessId.ToString());
            File.Move(readyFile + ".tmp", readyFile, overwrite: true);
            if (!interrupted.Wait(TimeSpan.FromMinutes(2)))
            {
                return 1;
            }

            // Give the outer CLI time to observe its separately delivered SIGINT.
            Thread.Sleep(500);
            return 3;
            """);
        return asset;
    }

    private TestCommand CreateCommand(string directory, params string[] args)
        => new DotnetCommand(Log, args)
            .WithWorkingDirectory(directory)
            .WithEnvironmentVariable("DOTNET_CLI_HOME", directory)
            .WithEnvironmentVariable("DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "0")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1")
            .WithEnvironmentVariable("DOTNET_CLI_ENABLEAOT", "false");

    private async Task VerifyExitCodeAfterSigInt(TestCommand command, int expectedExitCode, bool watch, bool native)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        CancellationToken cancellationToken = timeout.Token;

        // A loopback exporter that withholds its reply keeps the outer CLI in shutdown
        // beyond the 200 ms deadline, without adding a delay hook to the product.
        using var collector = new TcpListener(IPAddress.Loopback, 0);
        collector.Start();
        string endpoint = $"http://{collector.LocalEndpoint}";
        command.WithEnvironmentVariable("DOTNET_CLI_ENABLEAOT", native ? "true" : "false")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "0")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_ENABLE_EXPORTER", "1")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_DISABLE_TRACE_EXPORT", "1")
            .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_SHUTDOWN_TIMEOUT_MS", "2500")
            .WithEnvironmentVariable("OTEL_SDK_DISABLED", "false")
            .WithEnvironmentVariable("NO_PROXY", "127.0.0.1")
            .WithEnvironmentVariable("no_proxy", "127.0.0.1")
            .WithEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", endpoint)
            .WithEnvironmentVariable("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf")
            .WithEnvironmentVariable("OTEL_EXPORTER_OTLP_TIMEOUT", "5000")
            .WithEnvironmentVariable("OTEL_BSP_SCHEDULE_DELAY", "600000")
            .WithEnvironmentVariable("OTEL_METRIC_EXPORT_INTERVAL", "600000");
        command.EnvironmentToRemove.AddRange(["DOTNET_CLI_TELEMETRY_LOG_PATH", "OTEL_EXPORTER_OTLP_HEADERS"]);
        foreach (string signal in new[] { "TRACES", "METRICS" })
        {
            command.WithEnvironmentVariable($"OTEL_EXPORTER_OTLP_{signal}_ENDPOINT", endpoint)
                .WithEnvironmentVariable($"OTEL_EXPORTER_OTLP_{signal}_PROTOCOL", "http/protobuf")
                .WithEnvironmentVariable($"OTEL_EXPORTER_OTLP_{signal}_TIMEOUT", "5000");
            command.EnvironmentToRemove.Add($"OTEL_EXPORTER_OTLP_{signal}_HEADERS");
        }

        command.CreateNewProcessGroup = OperatingSystem.IsWindows();
        ProcessStartInfo startInfo = command.GetProcessStartInfo();
        string intermediateDirectory = Path.Combine(startInfo.WorkingDirectory, "obj");
        Directory.CreateDirectory(intermediateDirectory);
        string readyFile = Path.Combine(intermediateDirectory, "child-ready");
        File.Delete(readyFile);
        startInfo.Environment[ReadyFileVariable] = readyFile;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        using var outer = Process.Start(startInfo)!;
        Task<string> output = outer.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> errors = outer.StandardError.ReadToEndAsync(cancellationToken);
        string CapturedOutput() =>
            (output.IsCompletedSuccessfully ? output.Result : "stdout still open.\n") +
            (errors.IsCompletedSuccessfully ? errors.Result : "stderr still open.\n");

        try
        {
            while (!File.Exists(readyFile))
            {
                if (outer.HasExited)
                {
                    Assert.Fail($"The CLI exited with {outer.ExitCode} before the child reported readiness:\n{CapturedOutput()}");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
            }

            if (native)
            {
                if (OperatingSystem.IsWindows())
                {
                    var modules = outer.Modules.Cast<ProcessModule>().Select(module => module.ModuleName);
                    modules.Should().Contain("dotnet-aot.dll").And.NotContain("coreclr.dll");
                }
                else
                {
                    string maps = File.ReadAllText($"/proc/{outer.Id}/maps");
                    maps.Should().Contain("libdotnet-aot.so").And.NotContain("libcoreclr.so");
                }
            }

            if (OperatingSystem.IsWindows())
            {
                // Ctrl+Break takes the same cooperative path as Ctrl+C, but can be
                // addressed to just the new process group instead of the test host.
                if (!GenerateConsoleCtrlEvent(1, (uint)outer.Id))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }
            else
            {
                outer.SafeHandle.Signal(PosixSignal.SIGINT).Should().BeTrue();
                if (!watch)
                {
                    int childPid = int.Parse(File.ReadAllText(readyFile), CultureInfo.InvariantCulture);
                    using var child = Process.GetProcessById(childPid);
                    child.SafeHandle.Signal(PosixSignal.SIGINT).Should().BeTrue();
                }
            }

            if (watch)
            {
                await outer.StandardInput.WriteAsync("\u0003".AsMemory(), cancellationToken);
                await outer.StandardInput.FlushAsync(cancellationToken);
            }

            await outer.WaitForExitAsync(cancellationToken);
            Assert.AreEqual(expectedExitCode, outer.ExitCode, CapturedOutput());
            // The listener's backlog holds the connection without replying, even after the CLI exits.
            Assert.IsTrue(collector.Pending(), "The CLI exited without connecting to the blocking telemetry endpoint.");
        }
        finally
        {
            timeout.Cancel();
            if (!outer.HasExited)
            {
                outer.Kill(entireProcessTree: true);
                await outer.WaitForExitAsync();
            }
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GenerateConsoleCtrlEvent(uint controlEvent, uint processGroupId);
}
