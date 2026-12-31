// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;

namespace Microsoft.DotNet.Watch.UnitTests;

[TestClass]
public class ProcessRunnerTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task ReportsOutputWrittenDuringTermination()
    {
        var output = new ConcurrentQueue<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outputBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseOutput = new ManualResetEventSlim();
        using var terminationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);

        var processSpec = CreateShellSpec(
            """
            trap 'echo "cleanup 1"; echo "cleanup 2"; exit 0' TERM
            echo started
            while :; do sleep 0.1; done
            """,
            line =>
            {
                output.Enqueue(line);
                switch (line)
                {
                    case "started":
                        started.SetResult();
                        break;

                    case "cleanup 1":
                        // Keep the output unread until after the process exits.
                        outputBlocked.SetResult();
                        releaseOutput.Wait(s_timeout, CancellationToken.None);
                        break;
                }
            });

        var processRunner = new ProcessRunner(processCleanupTimeout: s_timeout) { OutputDrainTimeout = s_timeout };
        var runTask = processRunner.RunAsync(processSpec, new TestLogger(), launchResult: null, terminationSource.Token);

        try
        {
            await started.Task.WaitAsync(s_timeout, TestContext.CancellationToken);
            await terminationSource.CancelAsync();
            await outputBlocked.Task.WaitAsync(s_timeout, TestContext.CancellationToken);

            // Gives a runner that doesn't wait for the output time to finish. The delay can't fail a runner that does.
            await Task.WhenAny(runTask, Task.Delay(TimeSpan.FromSeconds(1), TestContext.CancellationToken));
            Assert.IsFalse(runTask.IsCompleted, "The runner must wait for the output of the terminated process.");
        }
        finally
        {
            releaseOutput.Set();
        }

        Assert.AreEqual(0, await runTask.WaitAsync(s_timeout, TestContext.CancellationToken));
        Assert.AreSequenceEqual(["started", "cleanup 1", "cleanup 2"], output);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task DoesNotWaitIndefinitelyForOutputHeldOpenByDescendant()
    {
        var descendantId = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var terminationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);

        // The background process inherits the output pipes and outlives the shell.
        var processSpec = CreateShellSpec(
            """
            trap 'exit 0' TERM
            sleep 300 &
            echo $!
            while :; do sleep 0.1; done
            """,
            line => descendantId.TrySetResult(int.Parse(line)));

        var processRunner = new ProcessRunner(processCleanupTimeout: s_timeout) { OutputDrainTimeout = TimeSpan.FromMilliseconds(100) };
        var runTask = processRunner.RunAsync(processSpec, new TestLogger(), launchResult: null, terminationSource.Token);

        using var descendant = Process.GetProcessById(await descendantId.Task.WaitAsync(s_timeout, TestContext.CancellationToken));
        try
        {
            await terminationSource.CancelAsync();
            Assert.AreEqual(0, await runTask.WaitAsync(s_timeout, TestContext.CancellationToken));
            Assert.IsFalse(descendant.HasExited);
        }
        finally
        {
            descendant.Kill();
        }
    }

    private static ProcessSpec CreateShellSpec(string script, Action<string> onOutput)
        => new()
        {
            Executable = "/bin/sh",
            Arguments = ["-c", script],
            IsUserApplication = true,
            OnOutput = line => onOutput(line.Content),
        };
}
