// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace Microsoft.DotNet.HotReload;

/// <summary>
/// Hosts the browser tools provider and communicates with browser tools clients.
/// Associated with a project instance.
/// </summary>
/// <remarks>
/// Not sealed to allow test overrides.
/// </remarks>
internal partial class BrowserRefreshServer(
    ILogger logger,
    Func<int, ILogger> connectionServerLoggerFactory,
    Func<int, ILogger> connectionAgentLoggerFactory,
    Func<SharedSecretProvider?> sessionKeyFactory,
    string middlewareAssemblyPath,
    bool useGatewayProxy,
    bool suppressTimeouts)
    : IAsyncDisposable
{
    private static int s_lastConnectionId;

    /// <summary>
    /// Guards the connection list, the retained updates and the baseline epoch together.
    /// Publishing a connection with its replay snapshot and appending an update batch with the list
    /// of connections that receive it live must be mutually atomic, otherwise a browser connecting
    /// concurrently would either apply a batch twice or miss it entirely.
    /// </summary>
    private readonly object _stateGuard = new();

    private readonly List<BrowserConnection> _activeConnections = [];
    private ImmutableArray<BrowserToolsUpdateBatch> _retainedUpdates = [];
    private int _epoch;

    private readonly TaskCompletionSource<None> _browserConnected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // initialized by StartAsync
    private WebServerHost? _lazyHost;

    public virtual async ValueTask DisposeAsync()
    {
        BrowserConnection[] connectionsToDispose;
        lock (_stateGuard)
        {
            connectionsToDispose = [.. _activeConnections];
            _activeConnections.Clear();
        }

        foreach (var connection in connectionsToDispose)
        {
            connection.Dispose();
        }

        if (_lazyHost is { } host)
        {
            await host.DisposeAsync();
        }
    }

    public ILogger Logger
        => logger;

    internal Uri ProviderAddress
        => new((_lazyHost ?? throw new InvalidOperationException("Server not started")).HttpEndpoints.First(
            static endpoint => endpoint.StartsWith("http:", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Discards the updates retained for the previous application baseline and closes the browser
    /// connections bound to it, so that browsers connecting afterwards only observe the new
    /// baseline. Returns the epoch that identifies the new baseline; update batches produced by a
    /// client of an earlier baseline are dropped.
    /// </summary>
    internal int ResetUpdates()    {
        BrowserConnection[] connectionsToDispose;
        int epoch;

        lock (_stateGuard)
        {
            _retainedUpdates = [];
            epoch = ++_epoch;
            connectionsToDispose = [.. _activeConnections];
            _activeConnections.Clear();
        }

        foreach (var connection in connectionsToDispose)
        {
            connection.Dispose();
        }

        return epoch;
    }

    /// <summary>
    /// The updates a browser connecting right now would replay before observing any live message.
    /// </summary>
    internal ImmutableArray<BrowserToolsUpdateBatch> GetRetainedUpdates()
    {
        lock (_stateGuard)
        {
            return _retainedUpdates;
        }
    }

    /// <summary>
    /// Configures the application process to expose the browser tools provider on its own origin.
    /// How that is done depends on the host, so the app model supplies the implementation.
    /// </summary>
    public void ConfigureLaunchEnvironment(IDictionary<string, string> builder)
    {
        var providerUrl = ProviderAddress.AbsoluteUri;

        builder[MiddlewareEnvironmentVariables.AspNetCoreAutoReloadProviderAddress] = providerUrl;

        // Loading the assembly as a startup hook makes the out-of-application BrowserRefresh
        // assembly resolvable when ASP.NET Core activates its hosting startup by simple name.
        builder.InsertListItem(MiddlewareEnvironmentVariables.DotNetStartupHooks, middlewareAssemblyPath, Path.PathSeparator);
        builder.InsertListItem(MiddlewareEnvironmentVariables.AspNetCoreHostingStartupAssemblies, Path.GetFileNameWithoutExtension(middlewareAssemblyPath), MiddlewareEnvironmentVariables.AspNetCoreHostingStartupAssembliesSeparator);

        if (logger.IsEnabled(LogLevel.Trace))
        {
            // enable debug logging from the hosting startup:
            builder[MiddlewareEnvironmentVariables.LoggingLevel] = "Debug";
        }

        // A standalone WebAssembly app is served by the Blazor Gateway, a YARP based
        // host that does not activate ASP.NET Core hosting startups. Reserve a proxy route on it that
        // forwards RoutePrefix to the provider. The hosting startup
        // configuration above is still applied because older target frameworks
        // are served by blazor-devserver, which is a regular ASP.NET Core host.
        if (useGatewayProxy)
        {
            const string routeAndClusterName = "dotnet-browser-tools";

            builder[$"ReverseProxy__Routes__{routeAndClusterName}__ClusterId"] = routeAndClusterName;
            builder[$"ReverseProxy__Routes__{routeAndClusterName}__Order"] = "-1000";
            builder[$"ReverseProxy__Routes__{routeAndClusterName}__Match__Path"] = BrowserToolsProtocol.RoutePrefix + "/{**catch-all}";
            builder[$"ReverseProxy__Clusters__{routeAndClusterName}__Destinations__provider__Address"] = providerUrl;
        }
    }

    // for testing:
    private protected virtual async ValueTask<WebServerHost> CreateAndStartHostAsync(WebSocketConfig webSocketConfig, CancellationToken cancellationToken)
    {
#if NET
        var server = await KestrelWebSocketServer.StartServerAsync(
            webSocketConfig,
            context => HandleRequestAsync(webSocketConfig, context),
            cancellationToken);
#else
        var server = NetFrameworkWebSocketServer.StartServer(
            webSocketConfig,
            HandleRequestAsync,
            Logger);
#endif

        return new WebServerHost(server, server.ServerUrls, server.HttpServerUrls);
    }

    public async ValueTask StartAsync(WebSocketConfig webSocketConfig, CancellationToken cancellationToken)
    {
        if (_lazyHost != null)
        {
            throw new InvalidOperationException("Server already started");
        }

        // The browser reaches the provider through the application's own origin, so the provider only
        // listens on loopback. DOTNET_WATCH_AUTO_RELOAD_WS_HOSTNAME no longer applies to this hop.
        webSocketConfig = webSocketConfig.WithHostName(null);

        _lazyHost = await CreateAndStartHostAsync(webSocketConfig, cancellationToken);

        // URLs are only available after the server has started.
        logger.Log(LogEvents.RefreshServerRunningAt, string.Join(",", _lazyHost.WebSocketEndpoints));
    }

    /// <summary>
    /// The complete HTTP surface of the browser tools provider.
    ///
    /// The provider serves no executable content: the browser tools client and its configuration are
    /// part of the application build output, which is what makes authenticating the provider with the
    /// build pinned public key meaningful. Its settings response only reports provider availability.
    /// </summary>
    internal async Task HandleRequestAsync(WebSocketConfig webSocketConfig, HttpContext context)
    {
        if (context.WebSockets.IsWebSocketRequest &&
            (!Uri.TryCreate(context.Request.Headers.Origin.FirstOrDefault(), UriKind.Absolute, out var originUri) ||
             !webSocketConfig.GetAllowedOriginDomains().Contains(originUri.Host, StringComparer.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        context.Response.Headers.CacheControl = "no-store";

        if (!HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        var path = context.Request.Path.Value;

        if (path == BrowserToolsProtocol.RoutePrefix + BrowserToolsProtocol.ClearCachePath)
        {
            context.Response.Headers.Append("Clear-Site-Data", "\"cache\"");
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        if (path == BrowserToolsProtocol.RoutePrefix + BrowserToolsProtocol.HotReloadSettingsPath)
        {
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{ \"hotReload\": true }", context.RequestAborted);
            return;
        }

        if (path != BrowserToolsProtocol.RoutePrefix + BrowserToolsProtocol.ConnectPath)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var subProtocol = context.WebSockets.WebSocketRequestedProtocols is [var requestedSubProtocol]
            ? requestedSubProtocol
            : null;

        if (subProtocol == null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var sessionKey = sessionKeyFactory();
        if (sessionKey == null)
        {
            // The browser tools build outputs can't be used.
            // The launch fails instead of silently continuing without browser tools, because a provider whose
            // key the application does not pin can never be authenticated by the browser and every browser
            // tools feature would appear to be broken for no visible reason.
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return;
        }

        string sharedSecret;
        using (sessionKey)
        {
            // The browser generated secret, encrypted with the build-pinned public key, is the only
            // credential. Reject before upgrading the connection so an unauthenticated peer never gets
            // a socket.
            try
            {
                sharedSecret = sessionKey.DecryptSecret(WebUtility.UrlDecode(subProtocol));
            }
            catch (Exception e)
            {
                Logger.LogDebug("Rejecting a browser connection with an invalid encrypted secret: {Message}", e.Message);
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
        }

        var clientSocket = await context.WebSockets.AcceptWebSocketAsync(subProtocol);

        var connection = OnBrowserConnected(clientSocket, sharedSecret);
        await InitializeBrowserConnectionAsync(connection, context.RequestAborted);
        await connection.Disconnected.Task;
    }

    /// <summary>
    /// Takes ownership of the <paramref name="clientSocket"/>.
    /// Publishes the connection and captures the updates it has to replay atomically.
    /// </summary>
    protected BrowserConnection OnBrowserConnected(WebSocket clientSocket, string? sharedSecret)
    {
        bool connectionPublished = false;
        try
        {
            var connectionId = Interlocked.Increment(ref s_lastConnectionId);
            var serverLogger = connectionServerLoggerFactory(connectionId);
            var agentLogger = connectionAgentLoggerFactory(connectionId);

            BrowserConnection connection;
            lock (_stateGuard)
            {
                connection = new BrowserConnection(clientSocket, sharedSecret, connectionId, serverLogger, agentLogger, _retainedUpdates);
                _activeConnections.Add(connection);
            }

            connectionPublished = true;

            serverLogger.Log(LogEvents.ConnectedToRefreshServer);
            _browserConnected.TrySetResult(default);
            return connection;
        }
        finally
        {
            if (!connectionPublished)
            {
                clientSocket.Dispose();
            }
        }
    }

    /// <summary>
    /// Sends the session initialization message, which carries the updates the browser has to apply
    /// before it observes any live message, and waits for the browser to acknowledge it. Live
    /// messages queued for the connection in the meantime are released once this completes.
    /// </summary>
    protected async ValueTask InitializeBrowserConnectionAsync(BrowserConnection connection, CancellationToken cancellationToken)
    {
        var message = SerializeJson(new JsonInitializeSessionRequest
        {
            SharedSecret = connection.SharedSecret,
            Updates = connection.PendingReplayUpdates,
        });

        bool? initialized = null;
        if (await connection.TrySendMessageAsync(message, cancellationToken))
        {
            initialized = await connection.TryReceiveMessageAsync(
                new ResponseFunc<bool>(static (value, logger) => ReceiveUpdateApplyResponse(value, logger)),
                cancellationToken);
        }

        if (initialized != true)
        {
            connection.ServerLogger.LogDebug("Failed to initialize the browser tools session.");
            connection.Dispose();
            return;
        }

        connection.Initialized.TrySetResult(true);
    }

    internal static bool ReceiveUpdateApplyResponse(ReadOnlySpan<byte> value, ILogger logger)
    {
        var data = DeserializeJson<JsonApplyDeltasResponse>(value);

        foreach (var entry in data.Log)
        {
            HotReloadClient.ReportLogEntry(logger, entry.Message, (AgentMessageSeverity)entry.Severity);
        }

        return data.Success;
    }

    /// <summary>
    /// For testing.
    /// </summary>
    internal void EmulateClientConnected()
    {
        _browserConnected.TrySetResult(default);
    }

    public async Task WaitForClientConnectionAsync(CancellationToken cancellationToken)
    {
        using var progressCancellationSource = new CancellationTokenSource();

        // It make take a while to connect since the app might need to build first.
        // Indicate progress in the output. Start with 60s and then report progress every 10s.
        var firstReportSeconds = TimeSpan.FromSeconds(60);
        var nextReportSeconds = TimeSpan.FromSeconds(10);

        var reportDelayInSeconds = firstReportSeconds;
        var connectionAttemptReported = false;

        var progressReportingTask = Task.Run(async () =>
        {
            try
            {
                while (!progressCancellationSource.Token.IsCancellationRequested)
                {
                    await Task.Delay(suppressTimeouts ? TimeSpan.MaxValue : reportDelayInSeconds, progressCancellationSource.Token);

                    connectionAttemptReported = true;
                    reportDelayInSeconds = nextReportSeconds;
                    logger.LogInformation("Connecting to the browser ...");
                }
            }
            catch (OperationCanceledException)
            {
                // nop
            }
        }, progressCancellationSource.Token);

        // Work around lack of Task.WaitAsync(cancellationToken) on .NET Framework:
        cancellationToken.Register(() => _browserConnected.TrySetCanceled());

        try
        {
            await _browserConnected.Task;
        }
        finally
        {
            await progressCancellationSource.CancelAsync();
        }

        if (connectionAttemptReported)
        {
            logger.LogInformation("Browser connection established.");
        }
    }

    private IReadOnlyCollection<BrowserConnection> GetOpenBrowserConnections()
    {
        lock (_stateGuard)
        {
            return [.. _activeConnections.Where(b => b.ClientSocket.State == WebSocketState.Open)];
        }
    }

    /// <summary>
    /// Retains <paramref name="batch"/> for browsers that connect later and captures the connections
    /// that have to receive it live. Both happen under a single lock: a browser that registers before
    /// the append receives the batch live and not in its replay snapshot, and a browser that registers
    /// after it receives it in the snapshot and is not in the captured list. Hence every browser
    /// applies every batch exactly once, in order, without any wire level update identity.
    ///
    /// Returns false if <paramref name="epoch"/> is stale, which means the batch was produced by a
    /// client of a previous application baseline and must be dropped.
    /// </summary>
    private bool TryAppendUpdate(int epoch, BrowserToolsUpdateBatch batch, out IReadOnlyCollection<BrowserConnection> liveConnections)
    {
        lock (_stateGuard)
        {
            if (epoch != _epoch)
            {
                liveConnections = [];
                return false;
            }

            _retainedUpdates = _retainedUpdates.Add(batch);
            liveConnections = [.. _activeConnections.Where(b => b.ClientSocket.State == WebSocketState.Open)];
            return true;
        }
    }

    /// <summary>
    /// Retains a managed code update batch and delivers it to the browsers connected at that moment.
    /// </summary>
    /// <returns>
    /// True unless a browser reported that it failed to apply the update, or if the batch belongs to
    /// a superseded baseline and was dropped. When several browsers are connected the result is the
    /// last reported one, which matches the pre-existing behavior of this path.
    /// </returns>
    internal async ValueTask<bool> SendManagedCodeUpdateAsync<TRequest>(
        int epoch,
        BrowserToolsUpdateBatch batch,
        Func<string?, TRequest> request,
        CancellationToken cancellationToken)
    {
        if (!TryAppendUpdate(epoch, batch, out var liveConnections))
        {
            logger.LogDebug("Discarding an update batch produced for a superseded application baseline.");
            return true;
        }

        var result = await SendAndReceiveAsync(
            liveConnections,
            request,
            new ResponseFunc<bool>(static (value, logger) => ReceiveUpdateApplyResponse(value, logger)),
            cancellationToken);

        return result ?? true;
    }

    private void DisposeClosedBrowserConnections()
    {
        List<BrowserConnection>? lazyConnectionsToDispose = null;

        lock (_stateGuard)
        {
            var j = 0;
            for (var i = 0; i < _activeConnections.Count; i++)
            {
                var connection = _activeConnections[i];
                if (connection.ClientSocket.State == WebSocketState.Open)
                {
                    _activeConnections[j++] = connection;
                }
                else
                {
                    lazyConnectionsToDispose ??= [];
                    lazyConnectionsToDispose.Add(connection);
                }
            }

            _activeConnections.RemoveRange(j, _activeConnections.Count - j);
        }

        if (lazyConnectionsToDispose != null)
        {
            foreach (var connection in lazyConnectionsToDispose)
            {
                connection.Dispose();
            }
        }
    }

    public static ReadOnlyMemory<byte> SerializeJson<TValue>(TValue value)
        => JsonSerializer.SerializeToUtf8Bytes(value, GetJsonTypeInfo<TValue>());

    public static TValue DeserializeJson<TValue>(ReadOnlySpan<byte> value)
        => JsonSerializer.Deserialize(value, GetJsonTypeInfo<TValue>()) ?? throw new InvalidDataException("Unexpected null object");

    private static JsonTypeInfo<TValue> GetJsonTypeInfo<TValue>()
        => BrowserRefreshJsonContext.Default.GetTypeInfo(typeof(TValue)) as JsonTypeInfo<TValue>
            ?? throw new NotSupportedException($"No JSON serialization metadata for '{typeof(TValue)}'.");

    public ValueTask SendJsonMessageAsync<TValue>(TValue value, CancellationToken cancellationToken)
        => SendAsync(SerializeJson(value), cancellationToken);

    public ValueTask SendReloadMessageAsync(CancellationToken cancellationToken)
    {
        logger.Log(LogEvents.ReloadingBrowser);
        return SendAsync(JsonReloadRequest.Message, cancellationToken);
    }

    public ValueTask SendWaitMessageAsync(CancellationToken cancellationToken)
    {
        logger.Log(LogEvents.SendingWaitMessage);
        return SendAsync(JsonWaitRequest.Message, cancellationToken);
    }

    private async ValueTask SendAsync(ReadOnlyMemory<byte> messageBytes, CancellationToken cancellationToken)
    {
        await SendAndReceiveAsync<ReadOnlyMemory<byte>, None>(request: _ => messageBytes, response: null, cancellationToken);
    }

    internal ValueTask<TResult?> SendAndReceiveAsync<TRequest, TResult>(
        Func<string?, TRequest>? request,
        ResponseFunc<TResult>? response,
        CancellationToken cancellationToken)
        where TResult : struct
        => SendAndReceiveAsync(GetOpenBrowserConnections(), request, response, cancellationToken);

    internal virtual async ValueTask<TResult?> SendAndReceiveAsync<TRequest, TResult>(
        IReadOnlyCollection<BrowserConnection> openConnections,
        Func<string?, TRequest>? request,
        ResponseFunc<TResult>? response,
        CancellationToken cancellationToken)
        where TResult : struct
    {
        var responded = false;
        var result = default(TResult?);

        // Each connection owns its socket, so run them concurrently. Sequential delivery would let a
        // browser that has not acknowledged its session initialization yet hold up every other
        // browser, since the wait below has no timeout by design.
        var exchanges = new List<Task<(bool received, TResult? result, bool responded)>>(openConnections.Count);
        foreach (var connection in openConnections)
        {
            exchanges.Add(ExchangeAsync(connection));
        }

        // Fold in connection order so the observable outcome matches a sequential exchange.
        foreach (var (received, connectionResult, connectionResponded) in await Task.WhenAll(exchanges))
        {
            if (received)
            {
                result = connectionResult;
            }

            responded |= connectionResponded;
        }

        if (openConnections.Count == 0)
        {
            logger.Log(LogEvents.NoBrowserConnected);
        }
        else if (response != null && !responded)
        {
            logger.Log(LogEvents.FailedToReceiveResponseFromConnectedBrowser);
        }

        DisposeClosedBrowserConnections();
        return result;

        async Task<(bool received, TResult? result, bool responded)> ExchangeAsync(BrowserConnection connection)
        {
            // Live messages must not overtake the session initialization message, which carries the
            // updates produced before the connection was established.
            if (!await connection.Initialized.Task.WaitAsync(cancellationToken))
            {
                return (false, null, false);
            }

            if (request != null)
            {
                var requestValue = request(connection.SharedSecret);
                var requestBytes = requestValue is ReadOnlyMemory<byte> bytes ? bytes : SerializeJson(requestValue);

                if (!await connection.TrySendMessageAsync(requestBytes, cancellationToken))
                {
                    return (false, null, false);
                }
            }

            if (response == null)
            {
                return (false, null, true);
            }

            var connectionResult = await connection.TryReceiveMessageAsync(response, cancellationToken);
            return (true, connectionResult, connectionResult != null);
        }
    }

    public ValueTask RefreshBrowserAsync(CancellationToken cancellationToken)
    {
        logger.Log(LogEvents.RefreshingBrowser);
        return SendAsync(JsonRefreshBrowserRequest.Message, cancellationToken);
    }

    public ValueTask ReportDiagnosticsAsync(ImmutableArray<(string message, HotReloadDiagnosticKind kind)> diagnostics, CancellationToken cancellationToken)
    {
        logger.Log(LogEvents.UpdatingDiagnostics);
        return SendJsonMessageAsync(new JsonReportDiagnosticsRequest
        {
            Diagnostics = diagnostics.Select(static d => new JsonDiagnostic { Message = d.message, Kind = (int)d.kind })
        }, cancellationToken);
    }

    public async ValueTask UpdateStaticAssetsAsync(IEnumerable<string> relativeUrls, CancellationToken cancellationToken)
    {
        // Serialize all requests sent to a single server:
        foreach (var relativeUrl in relativeUrls)
        {
            logger.Log(LogEvents.SendingStaticAssetUpdateRequest, relativeUrl);
            var message = SerializeJson(new JasonUpdateStaticFileRequest { Path = relativeUrl });
            await SendAsync(message, cancellationToken);
        }
    }

    private readonly struct JsonWaitRequest
    {
        public string Type => "Wait";
        public static readonly ReadOnlyMemory<byte> Message = SerializeJson(new JsonWaitRequest());
    }

    private readonly struct JsonReloadRequest
    {
        public string Type => "Reload";
        public static readonly ReadOnlyMemory<byte> Message = SerializeJson(new JsonReloadRequest());
    }

    private readonly struct JsonRefreshBrowserRequest
    {
        public string Type => "RefreshBrowser";
        public static readonly ReadOnlyMemory<byte> Message = SerializeJson(new JsonRefreshBrowserRequest());
    }

    private readonly struct JsonReportDiagnosticsRequest
    {
        public string Type => "ReportDiagnostics";

        public IEnumerable<JsonDiagnostic> Diagnostics { get; init; }
    }

    private readonly struct JsonDiagnostic
    {
        public string Message { get; init; }
        public int Kind { get; init; }
    }

    private readonly struct JasonUpdateStaticFileRequest
    {
        public string Type => "UpdateStaticFile";
        public string Path { get; init; }
    }

    /// <summary>
    /// The first message sent on an accepted connection. It echoes the browser generated secret back
    /// so that the browser can authenticate the provider, and carries the updates produced before the
    /// connection was established. The browser applies them and acknowledges with
    /// <see cref="JsonApplyDeltasResponse"/> before it starts observing live messages.
    /// </summary>
    private readonly struct JsonInitializeSessionRequest
    {
        public string Type => "InitializeSession";
        public string? SharedSecret { get; init; }
        public ImmutableArray<BrowserToolsUpdateBatch> Updates { get; init; }
    }

    internal readonly struct JsonApplyDeltasResponse
    {
        public bool Success { get; init; }
        public IEnumerable<JsonLogEntry> Log { get; init; }
    }

    internal readonly struct JsonLogEntry
    {
        public string Message { get; init; }
        public int Severity { get; init; }
    }

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(JsonWaitRequest))]
    [JsonSerializable(typeof(JsonReloadRequest))]
    [JsonSerializable(typeof(JsonRefreshBrowserRequest))]
    [JsonSerializable(typeof(JsonReportDiagnosticsRequest))]
    [JsonSerializable(typeof(JasonUpdateStaticFileRequest))]
    [JsonSerializable(typeof(JsonInitializeSessionRequest))]
    [JsonSerializable(typeof(JsonApplyDeltasResponse))]
    [JsonSerializable(typeof(WebAssemblyHotReloadClient.JsonApplyManagedCodeUpdatesRequest))]
    private sealed partial class BrowserRefreshJsonContext : JsonSerializerContext;
}
