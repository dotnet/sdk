// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Microsoft.DotNet.HotReload;

internal abstract class HotReloadClient(ILogger logger, ILogger agentLogger) : IDisposable
{
    /// <summary>
    /// List of modules that can't receive changes anymore.
    /// A module is added when a change is requested for it that is not supported by the runtime.
    /// </summary>
    private readonly HashSet<Guid> _frozenModules = [];

    public readonly ILogger Logger = logger;
    public readonly ILogger AgentLogger = agentLogger;

    private int _updateBatchId;

    /// <summary>
    /// Updates that were sent over to the agent while the process has been suspended.
    /// </summary>
    private readonly object _pendingUpdatesGate = new();
    private Task _pendingUpdates = Task.CompletedTask;

    /// <summary>
    /// Invoked when a rude edit is detected at runtime.
    /// </summary>
    public event Action<int, string>? OnRuntimeRudeEdit;

    // for testing
    internal Task PendingUpdates
        => _pendingUpdates;

    /// <summary>
    /// .NET Framework runtime does not support adding MethodImpl entries, therefore the capability is not in the baseline capability set.
    /// All other runtimes (.NET and Mono) support it and rather than servicing all of them we include the capability here.
    /// </summary>
    protected static ImmutableArray<string> AddImplicitCapabilities(IEnumerable<string> capabilities)
        => [.. capabilities, "AddExplicitInterfaceImplementation"];

    public abstract void ConfigureLaunchEnvironment(IDictionary<string, string> environmentBuilder);

    /// <summary>
    /// Initiates connection with the agent in the target process.
    /// </summary>
    /// <param name="environmentVariables">Environment variable to be set by the agent in the target process.</param>
    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public abstract void InitiateConnection(IReadOnlyCollection<(string name, string value)> environmentVariables, CancellationToken cancellationToken);

    /// <summary>
    /// Waits until the connection with the agent is established.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public abstract Task WaitForConnectionEstablishedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns information about the connected agent.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public abstract Task<HotReloadAgentInfo> GetConnectedAgentInfoAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns a task that applies managed code updates to the target process.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel creation of the apply task.</param>
    /// <param name="applyOperationCancellationToken">The token to be used to cancel the apply operation. Should trigger on process terminatation.</param>
    public abstract Task<Task<bool>> ApplyManagedCodeUpdatesAsync(ImmutableArray<HotReloadManagedCodeUpdate> updates, CancellationToken applyOperationCancellationToken, CancellationToken cancellationToken);

    /// <summary>
    /// Returns a task that applies static asset updates to the target process.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel creation of the apply task.</param>
    /// <param name="applyOperationCancellationToken">The token to be used to cancel the apply operation. Should trigger on process terminatation.</param>
    public abstract Task<Task<bool>> ApplyStaticAssetUpdatesAsync(ImmutableArray<HotReloadStaticAssetUpdate> updates, CancellationToken applyOperationCancellationToken, CancellationToken cancellationToken);

    /// <summary>
    /// Notifies the agent that the initial set of updates has been applied and the user code in the process can start executing.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public abstract Task InitialUpdatesAppliedAsync(CancellationToken cancellationToken);

    public virtual Task ReportUpdateStartedAsync(CancellationToken applyOperationCancellationToken)
        => Task.CompletedTask;

    /// <summary>
    /// Queues a notification that invokes <c>ReportDiagnostics</c> metadata update handlers in the target process.
    /// </summary>
    public virtual Task ReportDiagnosticsAsync(ImmutableArray<(string message, HotReloadDiagnosticKind kind)> diagnostics, CancellationToken applyOperationCancellationToken)
        => Task.CompletedTask;

    /// <summary>
    /// Disposes the client. Can occur unexpectedly whenever the process exits.
    /// </summary>
    public abstract void Dispose();

    protected void RuntimeRudeEditDetected(int errorCode, string message)
        => OnRuntimeRudeEdit?.Invoke(errorCode, message);

    public static void ReportLogEntry(ILogger logger, string message, AgentMessageSeverity severity)
    {
        var level = severity switch
        {
            AgentMessageSeverity.Error => LogLevel.Error,
            AgentMessageSeverity.Warning => LogLevel.Warning,
            _ => LogLevel.Debug
        };

        logger.Log(level, message);
    }

    protected async Task<IReadOnlyList<HotReloadManagedCodeUpdate>> FilterApplicableUpdatesAsync(ImmutableArray<HotReloadManagedCodeUpdate> updates, CancellationToken cancellationToken)
    {
        var agentInfo = await GetConnectedAgentInfoAsync(cancellationToken);
        var applicableUpdates = new List<HotReloadManagedCodeUpdate>();

        foreach (var update in updates)
        {
            if (_frozenModules.Contains(update.ModuleId))
            {
                // can't update frozen module:
                continue;
            }

            if (update.RequiredCapabilities.Except(agentInfo.ManagedCodeUpdateCapabilities).Any())
            {
                // required capability not available:
                _frozenModules.Add(update.ModuleId);
            }
            else
            {
                applicableUpdates.Add(update);
            }
        }

        return applicableUpdates;
    }

    /// <summary>
    /// Queues a batch of updates to be applied in the target process.
    /// </summary>
    protected Task<bool> QueueUpdateBatchAsync(Func<int, ValueTask<bool>> sendAndReceive, CancellationToken applyOperationCancellationToken)
    {
        var completionSource = new TaskCompletionSource<bool>();

        var batchId = _updateBatchId++;

        Task previous;
        lock (_pendingUpdatesGate)
        {
            previous = _pendingUpdates;

            _pendingUpdates = Task.Run(async () =>
            {
                await previous;

                try
                {
                    Logger.Log(LogEvents.SendingUpdateBatch, batchId);
                    completionSource.SetResult(await sendAndReceive(batchId));
                }
                catch (OperationCanceledException)
                {
                    // Don't report an error when cancelled. The process has terminated or the host is shutting down in that case.
                    // Best effort: There is an inherent race condition due to time between the process exiting and the cancellation token triggering.
                    Logger.Log(LogEvents.UpdateBatchCanceled, batchId);
                    completionSource.SetCanceled();
                }
                catch (Exception e)
                {
                    Logger.Log(LogEvents.UpdateBatchFailedWithError, batchId, e.ToString());
                    completionSource.SetResult(false);
                }
            }, applyOperationCancellationToken);
        }

        return completionSource.Task;
    }
}
