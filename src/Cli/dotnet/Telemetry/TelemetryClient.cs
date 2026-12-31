// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Frozen;
using System.Diagnostics;
using Microsoft.DotNet.Cli.InternalMicrosoft;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.Configurer;

#if MICROSOFT_ENABLE_TELEMETRY_AZURE_MONITOR
using Azure.Monitor.OpenTelemetry.Exporter;
#endif
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Microsoft.DotNet.Cli.Telemetry;

public class TelemetryClient : ITelemetryClient
{
    private const int LocalTracePersistenceTimeoutMilliseconds = 100;

    private static FrozenDictionary<string, string?> s_commonProperties = [];
    private readonly TelemetryCommonProperties _commonPropertiesCollector;
    private Task? _trackEventTask;

    private static readonly MeterProviderBuilder s_metricsProviderBuilder;
    private static MeterProvider? s_metricsProvider;
    private static readonly TracerProviderBuilder s_tracerProviderBuilder;
    private static TracerProvider? s_tracerProvider;
    private static readonly List<Activity> s_activities = [];
    private static readonly InternalMicrosoftTelemetry s_internalMicrosoftTelemetry = new();
    private static int s_providerShutdownRegistered;

#if MICROSOFT_ENABLE_TELEMETRY_AZURE_MONITOR
    private static readonly string s_connectionString = "InstrumentationKey=74cc1c9e-3e6e-4d05-b3fc-dde9101d0254;IngestionEndpoint=https://southcentralus-0.in.applicationinsights.azure.com/;LiveEndpoint=https://southcentralus.livediagnostics.monitor.azure.com/;ApplicationId=c5108c2c-b0c5-43c6-a703-424eae223a75";
    private static readonly string s_defaultStorageDirectory = Path.Combine(CliFolderPathCalculator.DotnetUserProfileFolderPath, "TelemetryStorageService");
    // Note: The TelemetryClient instance constructor takes in an environment provider. These fields don't use that currently.
    private static readonly string? s_environmentStoragePath = Env.GetEnvironmentVariable(EnvironmentVariableNames.DOTNET_CLI_TELEMETRY_STORAGE_PATH);
    private static readonly string s_telemetryStorageDirectory = string.IsNullOrWhiteSpace(s_environmentStoragePath) ? s_defaultStorageDirectory : s_environmentStoragePath;
#endif
    private static readonly string? s_diskLogPath = Env.GetEnvironmentVariable(EnvironmentVariableNames.DOTNET_CLI_TELEMETRY_LOG_PATH);
    private static readonly bool s_disableTraceExport = Env.GetEnvironmentVariableAsBool(EnvironmentVariableNames.DOTNET_CLI_TELEMETRY_DISABLE_TRACE_EXPORT);
    // The OTLP exporter is enabled when:
    //   1. The SDK-specific DOTNET_CLI_TELEMETRY_ENABLE_EXPORTER env var is true, or
    //   2. Any of the standard OpenTelemetry OTLP exporter env vars are set (per
    //      https://opentelemetry.io/docs/specs/otel/protocol/exporter/), signaling that
    //      the user has configured an OTLP endpoint/protocol/headers and intends to export.
    // When enabled, AddOtlpExporter() is called without an inline configuration callback,
    // which lets the OpenTelemetry SDK's OtlpExporterOptions read the standard env vars
    // itself to determine endpoint, protocol, headers, timeout, etc.
    private static readonly bool s_enableOtlpExporter =
        Env.GetEnvironmentVariableAsBool(EnvironmentVariableNames.DOTNET_CLI_TELEMETRY_ENABLE_EXPORTER)
        || (!Env.GetEnvironmentVariableAsBool(EnvironmentVariableNames.OTEL_SDK_DISABLED) && IsOtlpExporterConfiguredByStandardEnvVars());

    private static readonly bool s_isCIEnvironment = new CIEnvironmentDetectorForTelemetry().IsCIEnvironment();
    private static readonly int s_shutdownTimeoutMs = GetShutdownTimeoutMs(
        Env.GetEnvironmentVariable(EnvironmentVariableNames.DOTNET_CLI_TELEMETRY_SHUTDOWN_TIMEOUT_MS));

    /// <summary>
    /// Returns true if any of the standard OpenTelemetry OTLP exporter environment variables
    /// are set, signaling that the user has configured the OTLP exporter and expects it to be used.
    /// See https://opentelemetry.io/docs/specs/otel/protocol/exporter/.
    /// </summary>
    private static bool IsOtlpExporterConfiguredByStandardEnvVars() => Env.AnyEnvironmentVariablesSet(EnvironmentVariableNames.OtlpExporterEnvVars);

    /// <summary>
    /// Returns the shutdown timeout in milliseconds, defaulting to five seconds.
    /// DOTNET_CLI_TELEMETRY_SHUTDOWN_TIMEOUT_MS can override the default with a positive value.
    /// Locally Azure Monitor persists pending telemetry at shutdown without waiting for its drain.
    /// </summary>
    internal static int GetShutdownTimeoutMs(string? envValue)
    {
        const int defaultTimeoutMs = 5_000;
        if (!string.IsNullOrEmpty(envValue) && int.TryParse(envValue, out var parsed) && parsed > 0)
        {
            return parsed;
        }
        return defaultTimeoutMs;
    }

    public static string? CurrentSessionId { get; private set; } = null;
    internal static bool IsInitialized { get; private set; }
    internal static TelemetryClient? Instance { get; private set; }
    public static bool DisabledForTests
    {
        get => field;
        set
        {
            field = value;
            // When disabled, clear the session ID.
            if (field)
            {
                CurrentSessionId = null;
                IsInitialized = false;
                Instance = null;
            }
        }
    } = false;
    public static ActivityContext ParentActivityContext { get; private set; }
    public static ActivityKind ActivityKind { get; private set; }

    public bool Enabled { get; }

    static TelemetryClient()
    {
        s_metricsProviderBuilder = Sdk.CreateMeterProviderBuilder()
            .ConfigureResource(r => { r.AddService("dotnet-cli", serviceVersion: Product.Version); })
            .AddMeter(Activities.Source.Name)
            .AddMeter(Activities.PerformanceSource.Name)
            .AddRuntimeInstrumentation();

        if (s_enableOtlpExporter)
        {
            s_metricsProviderBuilder.AddOtlpExporter();
        }

        s_tracerProviderBuilder = Sdk.CreateTracerProviderBuilder()
            .ConfigureResource(r => { r.AddService("dotnet-cli", serviceVersion: Product.Version); })
            .AddSource(Activities.Source.Name)
            .AddSource(Activities.PerformanceSource.Name)
            .AddProcessor(new InternalMicrosoftTelemetryProcessor(s_internalMicrosoftTelemetry))
            .SetSampler(new AlwaysOnSampler());

        if (s_enableOtlpExporter)
        {
            s_tracerProviderBuilder.AddOtlpExporter();
        }

        if (!string.IsNullOrWhiteSpace(s_diskLogPath))
        {
            s_tracerProviderBuilder.AddInMemoryExporter(s_activities);
        }

#if MICROSOFT_ENABLE_TELEMETRY_AZURE_MONITOR
        if (!s_disableTraceExport && !string.IsNullOrWhiteSpace(s_connectionString))
        {
            AppContext.SetSwitch("Azure.Monitor.OpenTelemetry.Exporter.DisablePersistOnShutdown", s_isCIEnvironment);
            AppContext.SetData("Azure.Monitor.OpenTelemetry.Exporter.ShutdownDrainBudgetMilliseconds", 0); //  background upload will occur next time - reduce exit latency. This only impacts storage persistThenDrain, so not CI.
            AppContext.SetSwitch("Azure.Monitor.OpenTelemetry.Exporter.PersistOnForceFlush", !s_isCIEnvironment);
            // The storage sub directory name otherwise hashes the process name and AppContext.BaseDirectory, which differ
            // between dotnet.dll and dotnet-aot. Sharing it lets each entry point drain telemetry the other persisted.
            AppContext.SetData("Azure.Monitor.OpenTelemetry.Exporter.StorageSubDirectory", "dotnet-cli");
            s_tracerProviderBuilder.AddAzureMonitorTraceExporter(options =>
            {
                options.ConnectionString = s_connectionString;
                options.EnableLiveMetrics = false;
                options.EnableStandardMetrics = false;
                options.EnablePerformanceCounters = false;
                options.StorageDirectory = s_telemetryStorageDirectory;
                options.Retry.NetworkTimeout = TimeSpan.FromMilliseconds(s_shutdownTimeoutMs);
            });
            s_tracerProviderBuilder.SetSampler(new AlwaysOnSampler());
        }
#endif

        var parentActivityContext = GetParentActivityContext();
        ActivityKind = GetActivityKind(parentActivityContext);
        ParentActivityContext = parentActivityContext ?? default;
    }

    public TelemetryClient() : this(null) { }

    public TelemetryClient(string? sessionId, IEnvironmentProvider? environmentProvider = null)
    {
        environmentProvider ??= new EnvironmentProvider();
        _commonPropertiesCollector = new TelemetryCommonProperties(environmentProvider: environmentProvider);

        // This is some kind of special condition for MSBuild-related tests.
        if (DisabledForTests)
        {
            return;
        }

        Instance = this;
        IsInitialized = true;

        Enabled = !environmentProvider.GetEnvironmentVariableAsBool(EnvironmentVariableNames.TELEMETRY_OPTOUT,
            // When building in the official CI pipeline, this makes the complier enable telemetry by default. Otherwise, it is disabled.
            // It is the reason tests don't send telemetry, because we don't run tests in the official CI pipeline.
            defaultValue: CompileOptions.TelemetryOptOutDefault);
        if (!Enabled)
        {
            return;
        }

        try
        {
            var initialSessionId = !string.IsNullOrEmpty(sessionId)
                ? sessionId
                : environmentProvider.GetEnvironmentVariable(EnvironmentVariableNames.DOTNET_CLI_TELEMETRY_SESSIONID);

            CurrentSessionId ??= !string.IsNullOrEmpty(initialSessionId) ? initialSessionId : Guid.NewGuid().ToString();

            // Collect the properties before creating the providers, so that a failure leaves no exporter running.
            s_commonProperties = _commonPropertiesCollector.GetTelemetryCommonProperties(CurrentSessionId);

            if (s_metricsProvider is null || s_tracerProvider is null)
            {
                // Create a new OTel meter and tracer provider.
                // It is important to keep the provider instances active throughout the process lifetime.
                s_metricsProvider ??= s_metricsProviderBuilder.Build();
                s_tracerProvider ??= s_tracerProviderBuilder.Build();
            }

            s_internalMicrosoftTelemetry.Start(
                () => InternalMicrosoftDetector.CreateDefault(
                    Path.Join(CliFolderPathCalculator.DotnetUserProfileFolderPath, "internal-microsoft", "detector.json"),
                    s_isCIEnvironment,
                    Product.Version),
                CancellationToken.None);
        }
        catch (Exception e)
        {
            // Telemetry is best-effort: this constructor runs in Program's static constructor, where an
            // unhandled exception would prevent every command from running.
            Debug.WriteLine($"Failed to initialize telemetry: {e}");
            Enabled = false;
        }
    }

    /// <summary>
    /// Derives the parent activity context. Checks runtime properties first (set by the AOT
    /// bridge via <c>hostfxr_set_runtime_property_value</c>). If no runtime parent is set,
    /// takes both <c>TRACEPARENT</c> and <c>TRACESTATE</c> from the environment.
    /// </summary>
    internal static ActivityContext? GetParentActivityContext()
    {
        // Runtime properties take precedence — they are set by the AOT bridge when it
        // falls back to the managed CLI so that the managed spans become children of the
        // AOT-side main activity.
        var traceParent = AppContext.GetData(Activities.TRACEPARENT) as string;
        // A runtime parent may intentionally have no state. Do not mix it with environment state.
        var traceState = AppContext.GetData(Activities.TRACESTATE) as string;

        // Fall back to the environment for external callers, trimming both values as MTP does.
        if (string.IsNullOrEmpty(traceParent))
        {
            traceParent = Env.GetEnvironmentVariable(Activities.TRACEPARENT)?.Trim();
            traceState = Env.GetEnvironmentVariable(Activities.TRACESTATE)?.Trim();
        }

        if (string.IsNullOrEmpty(traceParent))
        {
            return null;
        }

        var carrierMap = new Dictionary<string, IEnumerable<string>?> { { "traceparent", [traceParent] } };

        if (!string.IsNullOrEmpty(traceState))
        {
            carrierMap.Add("tracestate", [traceState]);
        }

        ActivityContext? parentContext = null;
        // Use the propagator to extract the parent activity context and kind.
        // For some reason, this isn't set by the OTel SDK like docs say it should be.
        Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]));
        parentContext = Propagators.DefaultTextMapPropagator.Extract(default, carrierMap, GetValueFromCarrier).ActivityContext;
        return parentContext;

        static IEnumerable<string>? GetValueFromCarrier(Dictionary<string, IEnumerable<string>?> carrier, string key) =>
            carrier.TryGetValue(key, out var value) ? value : null;
    }

    private static ActivityKind GetActivityKind(ActivityContext? parentActivityContext) =>
        parentActivityContext is ActivityContext { IsRemote: true } ? ActivityKind.Server : ActivityKind.Internal;

    public static void FlushProviders()
        => FlushProviders(0);

    internal static void FlushProviders(int exitCode)
    {
        if (s_isCIEnvironment || s_enableOtlpExporter)
        {
            // Shutdown drains the full export pipeline (BatchExportProcessor → Exporter.OnShutdown)
            // and waits for inflight HTTP POSTs to complete, bounded by the configured timeout.
            // This is necessary in CI because there is no subsequent invocation to drain, and
            // for OTLP because the exporter does not use the local persistent-storage pipeline.
            long started = Stopwatch.GetTimestamp();
            s_tracerProvider?.Shutdown(s_shutdownTimeoutMs);
            int remaining = Math.Max(0, s_shutdownTimeoutMs - (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            s_metricsProvider?.Shutdown(remaining);
        }
        else if (exitCode != 0)
        {
            const int errorShutdownTimeoutMs = 300;
#if MICROSOFT_ENABLE_TELEMETRY_AZURE_MONITOR
            const string drainBudgetName = "Azure.Monitor.OpenTelemetry.Exporter.ShutdownDrainBudgetMilliseconds";
            object? previousDrainBudget = AppContext.GetData(drainBudgetName);
            AppContext.SetData(drainBudgetName, errorShutdownTimeoutMs);
            try
            {
#endif
                s_tracerProvider?.Shutdown(errorShutdownTimeoutMs);
#if MICROSOFT_ENABLE_TELEMETRY_AZURE_MONITOR
            }
            finally
            {
                AppContext.SetData(drainBudgetName, previousDrainBudget);
            }
#endif
            s_metricsProvider?.Shutdown(timeoutMilliseconds: 10);
        }
        else
        {
            // This timeout includes batch serialization and the atomic storage write. Ten milliseconds can
            // interrupt the write before its temporary file is finalized, leaving nothing a later run can drain.
            s_tracerProvider?.Shutdown(LocalTracePersistenceTimeoutMilliseconds);
            s_metricsProvider?.Shutdown(timeoutMilliseconds: 10);
        }
    }

    internal static void ForceFlushProviders()
    {
        int timeout = s_isCIEnvironment || s_enableOtlpExporter
            ? s_shutdownTimeoutMs
            : LocalTracePersistenceTimeoutMilliseconds;
        long started = Stopwatch.GetTimestamp();
        s_tracerProvider?.ForceFlush(timeout);
        int remaining = Math.Max(0, timeout - (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        s_metricsProvider?.ForceFlush(remaining);
    }

    internal static void RegisterProviderShutdownOnProcessExit()
    {
        if (Interlocked.Exchange(ref s_providerShutdownRegistered, 1) != 0)
        {
            return;
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                FlushProviders();
            }
            catch
            {
                // Telemetry failures must not interfere with process shutdown.
            }
        };
    }

    public static void WriteLogIfNecessary()
    {
        if (string.IsNullOrWhiteSpace(s_diskLogPath))
        {
            return;
        }

        Activity[] activities = [.. s_activities];
        if (activities.Length > 0 && TelemetryDiskLogger.WriteLog(s_diskLogPath, activities))
        {
            foreach (Activity activity in activities)
            {
                s_activities.Remove(activity);
            }
        }
    }

    public void TrackEvent(string eventName, IDictionary<string, string?>? properties)
    {
        if (!Enabled)
        {
            return;
        }

        var tags = MakeTags(properties); // Capture before queueing: a later request can change the environment.

        // Continue the task in different threads.
        _trackEventTask = _trackEventTask == null
            ? Task.Run(() => TrackEventTask(eventName, tags))
            : _trackEventTask.ContinueWith(_ => TrackEventTask(eventName, tags));
    }

    public void ThreadBlockingTrackEvent(string eventName, IDictionary<string, string?>? properties)
    {
        if (!Enabled)
        {
            return;
        }

        TrackEventTask(eventName, MakeTags(properties));
    }

    internal void WaitForPendingEvents()
    {
        _trackEventTask?.GetAwaiter().GetResult();
    }

    internal static void WaitForInternalMicrosoftDetection() =>
        s_internalMicrosoftTelemetry.WaitForCompletion();

    private static void TrackEventTask(string eventName, ActivityTagsCollection? tags)
    {
        if (tags is not null)
        {
            var @event = new ActivityEvent($"dotnet/cli/{eventName}", tags: tags);
            Activity.Current?.AddEvent(@event);
        }
    }

    private ActivityTagsCollection? MakeTags(IDictionary<string, string?>? eventProperties)
    {
        try
        {
            // Snapshot before queueing: callers and reused MSBuild hosts can change their properties or environment.
            var contextProperties = _commonPropertiesCollector.GetTelemetryContextProperties();
            var common = s_commonProperties
                .Where(p => !contextProperties.ContainsKey(p.Key))
                .Select(p => new KeyValuePair<string, object?>(p.Key, p.Value));
            var properties = (eventProperties ?? new Dictionary<string, string?>())
                .Where(p => p.Value is not null && !contextProperties.ContainsKey(p.Key))
                .Select(p => new KeyValuePair<string, object?>(p.Key, p.Value))
                .OrderBy(p => p.Key);
            var context = contextProperties
                .Select(p => new KeyValuePair<string, object?>(p.Key, p.Value));
            ActivityTagsCollection tags = [.. common, .. properties, .. context];
            tags.Add("event id", Guid.NewGuid().ToString());
            return tags;
        }
        catch (Exception e)
        {
            Debug.Fail(e.ToString());
            return null;
        }
    }
}
