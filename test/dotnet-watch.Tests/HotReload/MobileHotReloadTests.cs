// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Microsoft.DotNet.Watch.UnitTests;

[TestClass]
public class MobileHotReloadTests : DotNetWatchTestBase
{
    // Matches WebSocket URLs like ws://localhost:12345 where port is non-zero
    private static readonly Regex WebSocketServerStartedPattern = new(@"WebSocket server started at: ws://localhost:([1-9]\d*)");

    /// <summary>
    /// Tests that hot reload works for projects with the HotReloadWebSockets capability.
    /// Mobile workloads (Android, iOS) add this capability to indicate WebSocket transport should be used.
    /// </summary>
    [TestMethod]
    public async Task HotReload_WithWebSocketCapability()
    {
        var testAsset = TestAssets.CopyTestAsset("WatchMobileApp")
            .WithSource();
        var programPath = Path.Combine(testAsset.Path, "Program.cs");
        AddInitializationHandler(programPath);

        App.Start(testAsset, []);

        await App.WaitUntilOutputContains("<Connection established>");
        await App.WaitUntilOutputContains("Started");
        App.AssertOutputDoesNotContain("Failed to establish connection: ");
        await App.WaitUntilOutputContains(MessageDescriptor.WaitingForChanges);

        // Verify the app is detected as requiring WebSocket transport with a dynamically assigned port
        await App.WaitUntilOutputContains(MessageDescriptor.ApplicationKind_WebSockets);
        await App.WaitUntilOutputContains(WebSocketServerStartedPattern);
        await App.WaitUntilOutputContains("WebSocket client connected");

        // Apply a hot reload change
        UpdateSourceFile(programPath, src => src.Replace(
            """Console.WriteLine(".");""",
            """Console.WriteLine("Changed!");"""));

        await App.AssertOutputLineStartsWith("Changed!");
        await App.WaitUntilOutputContains("Exception from 'InitializationHandler.OnInitialized': System.InvalidOperationException: Handler failed");
    }

    [TestMethod]
    [DataRow("ws://127.0.0.1:0", null)]
    [DataRow("http://127.0.0.1:0", "Invalid DOTNET_WATCH_HOTRELOAD_WEBSOCKET_ENDPOINT")]
    public void ReportsInitializationFailureWithoutWatch(string endpoint, string? expectedReason)
    {
        var testAsset = TestAssets.CopyTestAsset("WatchMobileApp", identifier: expectedReason == null ? "Unavailable" : "InvalidEndpoint").WithSource();
        var programPath = Path.Combine(testAsset.Path, "Program.cs");
        AddInitializationHandler(programPath);
        File.WriteAllText(programPath, File.ReadAllText(programPath).Replace("while (true)", "while (args.Length == 0)"));

        var watchDirectory = Path.GetDirectoryName(typeof(HotReloadAppModel).Assembly.Location)!;
        var hookPath = Path.Combine(watchDirectory, "hotreload", "net10.0", "Microsoft.Extensions.DotNetDeltaApplier.dll");
        using var rsa = RSA.Create(2048);
        var result = new DotnetCommand(Logger, "run",
            "-e", $"DOTNET_STARTUP_HOOKS={hookPath}",
            "-e", $"DOTNET_WATCH_HOTRELOAD_WEBSOCKET_ENDPOINT={endpoint}",
            "-e", $"DOTNET_WATCH_HOTRELOAD_WEBSOCKET_KEY={Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())}",
            "--", "exit")
        {
            WorkingDirectory = testAsset.Path,
        }.Execute();

        Assert.AreEqual(0, result.ExitCode);
        var output = result.StdOut;
        Assert.IsNotNull(output);
        Assert.DoesNotContain("<Connection established>", output);
        const string prefix = "Failed to establish connection: ";
        var failure = Assert.ContainsSingle(output.Split(Environment.NewLine).Where(line => line.StartsWith(prefix, StringComparison.Ordinal)));
        Assert.IsFalse(string.IsNullOrWhiteSpace(failure[prefix.Length..]));
        if (expectedReason != null)
        {
            Assert.StartsWith(prefix + expectedReason, failure);
        }

        Assert.Contains($"{failure}{Environment.NewLine}Started", output);
    }

    private static void AddInitializationHandler(string programPath)
    {
        var source = File.ReadAllText(programPath).Replace("// <metadata update handler placeholder>", """
            [assembly: System.Reflection.Metadata.MetadataUpdateHandler(typeof(InitializationHandler))]
            """) + """

            class InitializationHandler
            {
                private static void OnInitialized(string? errorMessage)
                {
                    if (errorMessage != null)
                    {
                        Console.WriteLine($"Failed to establish connection: {errorMessage}");
                        return;
                    }

                    Console.WriteLine("<Connection established>");
                    throw new InvalidOperationException("Handler failed");
                }
            }
            """;

        File.WriteAllText(programPath, source);
    }

    [TestMethod]
    public async Task BootstrapValuesAreNotInheritedByRunOrBuild()
    {
        var testAsset = TestAssets.CopyTestAsset("WatchMobileApp").WithSource()
            .WithProjectChanges(project =>
            {
                project.Root!.Add(
                    new XElement("Target",
                        new XAttribute("Name", "CheckHotReloadBootstrapEnvironment"),
                        new XAttribute("BeforeTargets", "Build;ComputeRunArguments"),
                        new XElement("Error",
                            new XAttribute("Condition", "'$(DOTNET_WATCH_HOTRELOAD_WEBSOCKET_ENDPOINT)' != '' or '$(DOTNET_WATCH_HOTRELOAD_WEBSOCKET_KEY)' != ''"),
                            new XAttribute("Text", "Hot Reload bootstrap values must not be inherited by run or build."))));
            });

        App.Start(testAsset, []);
        await App.WaitUntilOutputContains("Started");
        await App.WaitUntilOutputContains("WebSocket client connected");
        App.AssertOutputDoesNotContain("Hot Reload bootstrap values must not be inherited");
    }

    [TestMethod]
    public async Task CtrlC_ShutsDownCleanly()
    {
        var testAsset = TestAssets.CopyTestAsset("WatchMobileApp")
            .WithSource();

        App.Start(testAsset, [], testFlags: TestFlags.ReadKeyFromStdin);

        await App.WaitUntilOutputContains("Started");
        await App.WaitUntilOutputContains(MessageDescriptor.WaitingForChanges);
        await App.WaitUntilOutputContains(WebSocketServerStartedPattern);
        await App.WaitUntilOutputContains("WebSocket client connected");

        App.Process.ClearOutput();
        App.SendControlC();

        await App.WaitUntilOutputContains(MessageDescriptor.ShutdownRequested);
        await App.WaitUntilOutputContains("exited with exit code");

        App.AssertOutputDoesNotContain("ObjectDisposedException");
        App.AssertOutputDoesNotContain("WebSocketException");
        App.AssertOutputDoesNotContain("An unexpected error occurred");
    }

    [TestMethod]
    public async Task CtrlR_RestartsCleanly()
    {
        var testAsset = TestAssets.CopyTestAsset("WatchMobileApp")
            .WithSource();

        App.Start(testAsset, [], testFlags: TestFlags.ReadKeyFromStdin);

        await App.WaitUntilOutputContains("Started");
        await App.WaitUntilOutputContains(MessageDescriptor.WaitingForChanges);
        await App.WaitUntilOutputContains(WebSocketServerStartedPattern);
        await App.WaitUntilOutputContains("WebSocket client connected");

        App.Process.ClearOutput();
        App.SendControlR();

        await App.WaitUntilOutputContains(MessageDescriptor.RestartRequested);

        // App should restart and output "Started" again (iteration 2)
        await App.WaitUntilOutputContains("DOTNET_WATCH_ITERATION = 2");
        await App.WaitUntilOutputContains("Started");

        App.AssertOutputDoesNotContain("ObjectDisposedException");
        App.AssertOutputDoesNotContain("WebSocketException");
        App.AssertOutputDoesNotContain("An unexpected error occurred");
    }
}
