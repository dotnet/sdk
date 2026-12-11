// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.NET.TestFramework.Diagnostics;
using Microsoft.NET.TestFramework.Generated;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.NET.Infrastructure.Tests;

[TestClass]
public sealed class TestCommandCancellationTests : SdkTest
{
    [TestMethod]
    public async Task InjectedHooksLinkTestCancellationToChildProcessOnlyWhenEnabled()
    {
        string childDirectory = Path.Combine(
            SdkTestContext.Current.TestExecutionDirectory,
            "TestCommandCancellation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(childDirectory);

        try
        {
            File.WriteAllText(Path.Combine(childDirectory, "Directory.Build.props"), "<Project />");
            File.WriteAllText(Path.Combine(childDirectory, "Directory.Build.targets"), "<Project />");
            string projectPath = Path.Combine(childDirectory, "BlockingChild.proj");
            File.WriteAllText(projectPath, """
                <Project>
                  <UsingTask TaskName="BlockUntilReleased"
                             TaskFactory="RoslynCodeTaskFactory"
                             AssemblyFile="$(MSBuildToolsPath)\Microsoft.Build.Tasks.Core.dll">
                    <ParameterGroup>
                      <ReadyFile ParameterType="System.String" Required="true" />
                      <ReleaseFile ParameterType="System.String" Required="true" />
                    </ParameterGroup>
                    <Task>
                      <Code Type="Fragment" Language="cs"><![CDATA[
                        System.IO.File.WriteAllText(ReadyFile, "ready");
                        while (!System.IO.File.Exists(ReleaseFile))
                        {
                            System.Threading.Thread.Sleep(25);
                        }
                        return true;
                      ]]></Code>
                    </Task>
                  </UsingTask>
                  <Target Name="Block">
                    <BlockUntilReleased ReadyFile="$(ReadyFile)" ReleaseFile="$(ReleaseFile)" />
                  </Target>
                </Project>
                """);

            await RunChildScenario(projectPath, childDirectory, linkTestCancellation: true);
            await RunChildScenario(projectPath, childDirectory, linkTestCancellation: false);
        }
        finally
        {
            Directory.Delete(childDirectory, recursive: true);
        }
    }

    private async Task RunChildScenario(string projectPath, string childDirectory, bool linkTestCancellation)
    {
        using var cancellation = new CancellationTokenSource();
        var options = new TestStateDiagnosticsOptions
        {
            StartWatchdogThread = false,
            LinkTestCancellationToChildProcesses = linkTestCancellation,
        };
        using var diagnostics = new TestStateDiagnostics(
            options,
            ProcessAmbientStateSource.Instance,
            new InMemoryTestStateDiagnosticsSink());

        string readyFile = Path.Combine(childDirectory, Guid.NewGuid().ToString("N") + ".ready");
        string releaseFile = Path.Combine(childDirectory, Guid.NewGuid().ToString("N") + ".release");

        var processStarted = new TaskCompletionSource<Process>(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new DotnetCommand(
            Log,
            "msbuild",
            projectPath,
            "-target:Block",
            "-nologo",
            "-verbosity:quiet",
            $"-property:ReadyFile={readyFile}",
            $"-property:ReleaseFile={releaseFile}")
            .WithWorkingDirectory(childDirectory);
        command.ProcessStartedHandler = process => processStarted.TrySetResult(process);

        var hookContext = new HookTestContext(cancellation);
        Task<CommandResult> commandTask = ExecuteThroughInjectedHook(diagnostics, hookContext, command);
        Process? process = null;

        try
        {
            process = await processStarted.Task.WaitAsync(TimeSpan.FromMinutes(2), TestContext.CancellationToken);
            await WaitForFile(readyFile);

            cancellation.Cancel();

            if (linkTestCancellation)
            {
                await process.WaitForExitAsync(TestContext.CancellationToken).WaitAsync(TimeSpan.FromMinutes(1));
                Assert.IsTrue(process.HasExited, "The blocking child should be terminated by test cancellation.");
                await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () => await commandTask);
            }
            else
            {
                Assert.IsFalse(process.HasExited, "Without a test cancellation link, the child should keep running.");
                File.WriteAllText(releaseFile, "continue");
                CommandResult result = await commandTask.WaitAsync(TimeSpan.FromMinutes(1), TestContext.CancellationToken);
                Assert.AreEqual(0, result.ExitCode, "The diagnostics-disabled control should let the child finish normally.");
                Assert.IsTrue(process.HasExited, "The child should exit after the control releases it.");
            }
        }
        finally
        {
            if (process is { HasExited: false })
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }

            File.WriteAllText(releaseFile, "continue");
            try
            {
                await commandTask.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
            }
            catch (Exception exception) when (exception is InvalidOperationException or TimeoutException or OperationCanceledException)
            {
            }
        }
    }

    private static Task<CommandResult> ExecuteThroughInjectedHook(
        TestStateDiagnostics diagnostics,
        TestContext hookContext,
        TestCommand command)
    {
        Task<CommandResult>? commandTask = null;
        RunInIsolatedFlow(() =>
        {
            TestStateDiagnostics.UseInCurrentFlow(diagnostics);
            TestStateDiagnosticsHooks.BeginTestAttempt(hookContext);
            commandTask = Task.Run(() =>
            {
                try
                {
                    return command.Execute();
                }
                finally
                {
                    TestStateDiagnosticsHooks.EndTestAttempt(hookContext);
                }
            });
        });

        return commandTask!;
    }

    private async Task WaitForFile(string path)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!File.Exists(path))
        {
            if (stopwatch.Elapsed > TimeSpan.FromMinutes(2))
            {
                Assert.Fail($"The blocking child did not create its ready file '{path}'.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.CancellationToken);
        }
    }

    private static void RunInIsolatedFlow(Action action)
        => ExecutionContext.Run(ExecutionContext.Capture()!, _ => action(), null);

    private sealed class HookTestContext(CancellationTokenSource cancellation) : TestContext
    {
        public override CancellationTokenSource CancellationTokenSource => cancellation;

        public override string FullyQualifiedTestClassName => nameof(TestCommandCancellationTests);

        public override string TestName => nameof(InjectedHooksLinkTestCancellationToChildProcessOnlyWhenEnabled);

        public override UnitTestOutcome CurrentTestOutcome => UnitTestOutcome.Passed;

        public override IDictionary<string, object?> Properties { get; } = new Dictionary<string, object?>();

        public override void AddResultFile(string fileName) { }

        public override void Write(string? message) { }

        public override void Write(string format, params object?[] args) { }

        public override void WriteLine(string? message) { }

        public override void WriteLine(string format, params object?[] args) { }

        public override void DisplayMessage(MessageLevel messageLevel, string message) { }
    }
}
