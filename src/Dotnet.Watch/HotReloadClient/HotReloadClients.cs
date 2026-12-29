// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Microsoft.DotNet.HotReload;

/// <summary>
/// Facilitates Hot Reload updates across multiple clients/processes and browsers.
/// </summary>
/// <param name="clients">
/// Clients that handle managed updates and static asset updates (if <paramref name="useRefreshServerToApplyStaticAssets"/> is false).
/// It can be empty if managed agents are not supported, otherwise it comprises one primary client and optional secondary client.
/// </param>
/// <param name="browserRefreshServer">
/// Browser refresh server used to communicate managed code update status and errors to the browser,
/// and to apply static asset updates if <paramref name="useRefreshServerToApplyStaticAssets"/> is true.
/// </param>
/// <param name="useRefreshServerToApplyStaticAssets">
/// True to use <paramref name="browserRefreshServer"/> to apply static asset updates (if available).
/// False to use the <paramref name="clients"/> to apply static asset updates.
/// </param>
internal sealed class HotReloadClients(
    ImmutableArray<HotReloadClient> clients,
    BrowserRefreshServer? browserRefreshServer,
    bool useRefreshServerToApplyStaticAssets) : IDisposable
{
    /// <summary>
    /// Disposes all clients. Can occur unexpectedly whenever the process exits.
    /// </summary>
    public void Dispose()
    {
        foreach (var client in clients)
        {
            client.Dispose();
        }
    }

    /// <summary>
    /// True if Hot Reload is implemented via managed agents.
    /// The update itself might not be managed code update, it may be a static asset update implemented via a managed agent.
    /// </summary>
    public bool IsManagedAgentSupported
        => !clients.IsEmpty;

    public bool UseRefreshServerToApplyStaticAssets
        => useRefreshServerToApplyStaticAssets;

    public BrowserRefreshServer? BrowserRefreshServer
        => browserRefreshServer;

    public ImmutableArray<HotReloadClient> Clients
        => clients;

    /// <summary>
    /// Invoked when a rude edit is detected at runtime.
    /// May be invoked multiple times, by each client.
    /// </summary>
    public event Action<int, string> OnRuntimeRudeEdit
    {
        add
        {
            foreach (var client in clients)
            {
                client.OnRuntimeRudeEdit += value;
            }
        }
        remove
        {
            foreach (var client in clients)
            {
                client.OnRuntimeRudeEdit -= value;
            }
        }
    }

    internal void ConfigureLaunchEnvironment(IDictionary<string, string> environmentBuilder)
    {
        foreach (var client in clients)
        {
            client.ConfigureLaunchEnvironment(environmentBuilder);
        }

        browserRefreshServer?.ConfigureLaunchEnvironment(environmentBuilder);
    }

    /// <param name="environmentVariables">Environment variable to be set by the agent in the target process.</param>
    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    internal void InitiateConnection(IReadOnlyCollection<(string name, string value)> environmentVariables, CancellationToken cancellationToken)
    {
        foreach (var client in clients)
        {
            client.InitiateConnection(environmentVariables, cancellationToken);
        }
    }

    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    internal async ValueTask WaitForConnectionEstablishedAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(clients.Select(c => c.WaitForConnectionEstablishedAsync(cancellationToken)));
    }

    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public async ValueTask<ImmutableArray<HotReloadAgentInfo>> GetConnectedAgentsInfoAsync(CancellationToken cancellationToken)
    {
        if (!IsManagedAgentSupported)
        {
            return [];
        }

        if (clients is [var singleClient])
        {
            return [await singleClient.GetConnectedAgentInfoAsync(cancellationToken)];
        }

        return [.. await Task.WhenAll(clients.Select(c => c.GetConnectedAgentInfoAsync(cancellationToken)))];
    }

    /// <summary>
    /// Applies managed code updates to all clients.
    /// </summary>
    /// <param name="updates">Updates for each client. Must be of the same length as <see cref="Clients"/>.</param>
    /// <param name="applyOperationCancellationToken">Cancellation token for the apply operation that starts but not necessarily completes when this method returns.</param>
    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    /// <returns></returns>
    public async Task<Task<bool>> ApplyManagedCodeUpdatesAsync(ImmutableArray<ImmutableArray<HotReloadManagedCodeUpdate>> updates, CancellationToken applyOperationCancellationToken, CancellationToken cancellationToken)
    {
        // shouldn't be called if there are no clients
        Debug.Assert(IsManagedAgentSupported);
        Debug.Assert(updates.Length == clients.Length);

        // Apply to all processes.
        // The module the change is for does not need to be loaded to any of the processes, yet we still consider it successful if the application does not fail.
        // In each process we store the deltas for application when/if the module is loaded to the process later.
        // An error is only reported if the delta application fails, which would be a bug either in the runtime (applying valid delta incorrectly),
        // the compiler (producing wrong delta), or rude edit detection (the change shouldn't have been allowed).

        var applyTasks = await Task.WhenAll(
            clients.Zip(updates, (client, clientUpdates) => client.ApplyManagedCodeUpdatesAsync(clientUpdates, applyOperationCancellationToken, cancellationToken)));

        return CompleteApplyOperationAsync();

        async Task<bool> CompleteApplyOperationAsync()
        {
            var results = await Task.WhenAll(applyTasks);
            var success = results.All(isSuccess => isSuccess);
            if (browserRefreshServer != null && success)
            {
                await browserRefreshServer.RefreshBrowserAsync(cancellationToken);
            }

            return success;
        }
    }

    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public async ValueTask InitialUpdatesAppliedAsync(CancellationToken cancellationToken)
    {
        // shouldn't be called if there are no clients
        Debug.Assert(IsManagedAgentSupported);

        if (clients is [var singleClient])
        {
            await singleClient.InitialUpdatesAppliedAsync(cancellationToken);
        }
        else
        {
            await Task.WhenAll(clients.Select(c => c.InitialUpdatesAppliedAsync(cancellationToken)));
        }
    }

    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public async Task<Task> ApplyStaticAssetUpdatesAsync(IEnumerable<StaticWebAsset> assets, CancellationToken applyOperationCancellationToken, CancellationToken cancellationToken)
    {
        if (useRefreshServerToApplyStaticAssets)
        {
            Debug.Assert(browserRefreshServer != null);
            return browserRefreshServer.UpdateStaticAssetsAsync(assets.Select(static a => a.RelativeUrl), applyOperationCancellationToken).AsTask();
        }

        // shouldn't be called if there are no clients
        Debug.Assert(IsManagedAgentSupported);

        var updates = new List<HotReloadStaticAssetUpdate>();

        foreach (var asset in assets)
        {
            try
            {
                updates.Add(await HotReloadStaticAssetUpdate.CreateAsync(asset, cancellationToken));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                clients.First().Logger.LogError("Failed to read file {FilePath}: {Message}", asset.FilePath, e.Message);
                continue;
            }
        }

        return await ApplyStaticAssetUpdatesAsync([.. updates], applyOperationCancellationToken, cancellationToken);
    }

    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public async ValueTask<Task> ApplyStaticAssetUpdatesAsync(ImmutableArray<HotReloadStaticAssetUpdate> updates, CancellationToken applyOperationCancellationToken, CancellationToken cancellationToken)
    {
        // shouldn't be called if there are no clients
        Debug.Assert(IsManagedAgentSupported);
        Debug.Assert(!useRefreshServerToApplyStaticAssets);

        var applyTasks = await Task.WhenAll(clients.Select(c => c.ApplyStaticAssetUpdatesAsync(updates, applyOperationCancellationToken, cancellationToken)));

        return Task.WhenAll(applyTasks);
    }

    public Task ReportUpdateStartedAsync(CancellationToken applyOperationCancellationToken)
        => Task.WhenAll(clients.Select(c => c.ReportUpdateStartedAsync(applyOperationCancellationToken)));

    /// <summary>
    /// Reports diagnostics to the browser (if available) and queues them to the agents. An empty list clears earlier diagnostics.
    /// </summary>
    /// <param name="applyOperationCancellationToken">Cancellation token for the agent request. Should trigger on process termination.</param>
    /// <param name="cancellationToken">Cancellation token. The cancellation should trigger on process terminatation.</param>
    public async Task ReportDiagnosticsAsync(ImmutableArray<(string message, HotReloadDiagnosticKind kind)> diagnostics, CancellationToken applyOperationCancellationToken, CancellationToken cancellationToken)
    {
        if (browserRefreshServer != null)
        {
            await browserRefreshServer.ReportDiagnosticsAsync(diagnostics, cancellationToken);
        }

        await ReportDiagnosticsToAgentsAsync(diagnostics, applyOperationCancellationToken);
    }

    public Task ReportDiagnosticsToAgentsAsync(ImmutableArray<(string message, HotReloadDiagnosticKind kind)> diagnostics, CancellationToken applyOperationCancellationToken)
        => Task.WhenAll(clients.Select(c => c.ReportDiagnosticsAsync(diagnostics, applyOperationCancellationToken)));

    /// <summary>
    /// Returns union of capabilities reported by each agent.
    /// When applying changes the updates applied to a specific process will be filtered based on their required capabilities.
    /// </summary>
    public static ImmutableArray<string> UnionCapabilities(ImmutableArray<HotReloadAgentInfo> agentInfos)
        => agentInfos is [var singleInfo]
            ? singleInfo.ManagedCodeUpdateCapabilities
            : [.. agentInfos.SelectMany(r => r.ManagedCodeUpdateCapabilities).Distinct(StringComparer.Ordinal).OrderBy(c => c)];
}
