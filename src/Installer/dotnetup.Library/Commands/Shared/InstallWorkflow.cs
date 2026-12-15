// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.Deployment.DotNet.Releases;
using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Bootstrapper.Commands.Init;
using Microsoft.DotNet.Tools.Bootstrapper.Telemetry;
using Spectre.Console;
using SpectreAnsiConsole = Spectre.Console.AnsiConsole;

namespace Microsoft.DotNet.Tools.Bootstrapper.Commands.Shared;

/// <summary>
/// Shared installation workflow that handles the common installation logic for SDK and Runtime commands.
/// Generates install requests, validates paths, and either executes directly or delegates to the
/// init flow for environment configuration.
/// </summary>
internal class InstallWorkflow
{
    private readonly InstallCommand _command;
    private readonly InstallPathResolver _installPathResolver;
    private readonly AdminInstallRootResolver _adminInstallRootResolver;
    private readonly InitWorkflows? _initWorkflows;

    private readonly Lazy<DotnetInstallRootConfiguration?> _currentInstallRoot;

    public InstallWorkflow(InstallCommand command)
        : this(command, new AdminInstallRootResolver())
    {
    }

    internal InstallWorkflow(
        InstallCommand command,
        AdminInstallRootResolver adminInstallRootResolver,
        InitWorkflows? initWorkflows = null)
    {
        _command = command;
        _installPathResolver = new InstallPathResolver(command.DotnetEnvironment);
        _adminInstallRootResolver = adminInstallRootResolver;
        _initWorkflows = initWorkflows;
        _currentInstallRoot = new Lazy<DotnetInstallRootConfiguration?>(
            command.DotnetEnvironment.GetCurrentPathConfiguration);
    }

    /// <summary>
    /// Executes the install workflow for the given component specifications.
    /// Each spec is a (component, channel) pair where channel may be null (defaults to global.json or "latest").
    /// When an explicit install path is provided, installs directly.
    /// When interactive and no explicit path, routes through dotnetup onboarding/setup:
    /// first-use installs show the intro flow, while later installs reuse saved configuration.
    /// Otherwise, installs to the default/resolved path without prompting.
    /// </summary>
    public void Execute(MinimalInstallSpec[] componentSpecs)
    {
        bool runOnboarding = ShouldRunFirstUseOnboarding(DotnetupConfig.ReadEffectiveAccessMode(), _command.Interactive, _command.InstallPath, _command.MigrateFromSystem)
            && !InitWorkflows.HasLocalSdkPathGlobalJson();
        bool promptForStarterChannel = ShouldPromptForStarterChannel(runOnboarding, componentSpecs);
        List<ResolvedInstallRequest> requests;

        if (runOnboarding)
        {
            // Pre-resolve the user's requests unless we still need to prompt for a starter channel
            // (in which case the walkthrough generates them after the prompt).
            var initialRequests = promptForStarterChannel ? null : GenerateInstallRequests(componentSpecs);
            var workflows = _initWorkflows
                ?? new InitWorkflows(_command.DotnetEnvironment);
            requests = workflows.InitWalkthrough(_command, initialRequests);
            if (requests.Count == 0)
            {
                return;
            }
        }
        else
        {
            requests = GenerateInstallRequests(componentSpecs);
            if (_command.MigrateFromSystem)
            {
                requests = ExecuteWithMigration(requests);
            }
            else
            {
                ExecuteInstallRequests(requests);
            }
        }

        // Global.json update runs after install in all code paths, but only when
        // the command opted in (e.g. `sdk install --update-global-json`).
        // The init flow intentionally does NOT own this — only command-level
        // flags control whether the global.json file is mutated.
        if (_command.UpdateGlobalJson)
        {
            _command.DotnetEnvironment.ApplyGlobalJsonModifications(requests, _command.CompletedInstalls);
        }

    }

    /// <summary>
    /// Two-phase install flow used when <c>--migrate-from-system</c> is supplied without onboarding.
    /// Phase 1: install the user's primary requests plus any SDK migrations.
    /// Phase 2: install runtime / aspnetcore / windowsdesktop migrations whose shared-framework
    /// folder is not already present on disk after Phase 1 (avoids duplicate downloads).
    /// </summary>
    private List<ResolvedInstallRequest> ExecuteWithMigration(List<ResolvedInstallRequest> requests)
    {
        if (requests.Count == 0)
        {
            return requests;
        }

        var installRoot = requests[0].Request.InstallRoot;
        var toMigrate = MigrationWorkflow.GetMigrationCandidates(
            _command.DotnetEnvironment,
            _command.MigrationComponents);
        var migrationCandidates = MigrationWorkflow.BuildMigrationSelections(
            toMigrate,
            installRoot,
            _command.ManifestPath);
        var migrationSelections = MigrationWorkflow.FilterMigrationSelections(migrationCandidates, requests);

        if (migrationSelections.Count == 0)
        {
            SpectreAnsiConsole.MarkupLine(DotnetupTheme.Dim(
                "No matching untracked system .NET installs were found to migrate."));
            ExecuteInstallRequests(requests);
            return requests;
        }

        SpectreAnsiConsole.MarkupLine(DotnetupTheme.Dim(
            $"Migrating {migrationSelections.Count} matching system .NET channel(s) because --migrate-from-system was specified."));

        return MigrationWorkflow.ExecuteMigrationInPhases(
            requests, migrationSelections, _command, installRoot, _command.ManifestPath,
            runner: ExecuteInstallRequests);
    }

    /// <summary>
    /// Generates resolved install requests for the given component specifications.
    /// Handles path resolution, global.json channel inference (for SDK when no channel specified),
    /// install path validation, and version resolution via the channel version resolver.
    /// In admin mode, requests target the shared system location and use the Windows installer bundle
    /// (which requires <c>--untracked</c>), unless global.json sdk paths select a local, non-system
    /// directory; that directory receives an ordinary archive install instead.
    /// </summary>
    /// <param name="componentSpecs">The components and channels to install.</param>
    /// <param name="selectedAccessMode">
    /// The access mode the user just selected in the init form, which takes precedence over the saved mode.
    /// Accepting admin mode in the form stands in for <c>--untracked</c>. When null, the saved mode is used.
    /// </param>
    public List<ResolvedInstallRequest> GenerateInstallRequests(
        MinimalInstallSpec[] componentSpecs,
        DotnetAccessMode? selectedAccessMode = null)
    {
        string? globalJsonPath = GlobalJsonHelper.FindGlobalJsonPath(Environment.CurrentDirectory);
        if (globalJsonPath is not null && _command.UpdateGlobalJson)
        {
            // Fail before downloading and installing anything when the post-install update would fail.
            GlobalJsonHelper.ValidateGlobalJsonIsUpdatable(globalJsonPath);
        }

        GlobalJsonInfo? globalJson = globalJsonPath is not null && NeedsGlobalJsonContents(componentSpecs, _command.InstallPath)
            ? GlobalJsonHelper.LoadGlobalJson(globalJsonPath)
            : null;

        DotnetAccessMode? accessMode = selectedAccessMode ?? DotnetupConfig.ReadEffectiveAccessMode();
        var target = accessMode == DotnetAccessMode.Admin
            ? ResolveAdminModeInstallTarget(globalJson, untrackedAcknowledged: _command.Untracked || selectedAccessMode is not null)
            : ResolveUserInstallTarget(globalJson);

        var requests = new List<ResolvedInstallRequest>();
        foreach (var spec in componentSpecs)
        {
            var resolved = ResolveSpec(spec, target, globalJsonPath, globalJson);
            requests.Add(resolved);
        }

        return requests;
    }

    /// <summary>
    /// The global.json contents are needed only to choose the install path (no explicit path) or the
    /// SDK channel (an SDK spec without a channel). Otherwise only the file's location is used, so a
    /// malformed global.json does not block an install that never relies on it.
    /// </summary>
    internal static bool NeedsGlobalJsonContents(MinimalInstallSpec[] componentSpecs, string? installPath)
        => installPath is null
            || componentSpecs.Any(spec => spec.Component == InstallComponent.SDK && spec.VersionOrChannel is null);

    /// <summary>Where install requests are directed and how they are installed.</summary>
    /// <param name="InstallRoot">The root that receives the install.</param>
    /// <param name="PathResolution">How the root was chosen, for telemetry.</param>
    /// <param name="Mechanism">Whether .NET is extracted from an archive or installed by the Windows installer bundle.</param>
    /// <param name="Untracked">Whether the target forces untracked installs regardless of <c>--untracked</c>.</param>
    /// <param name="RequireReleasesJsonSignature">Whether downloads must be covered by the signed releases.json manifest.</param>
    private sealed record InstallTarget(
        DotnetInstallRoot InstallRoot,
        InstallPathResolver.InstallPathResolutionResult PathResolution,
        InstallMechanism Mechanism,
        bool Untracked,
        bool RequireReleasesJsonSignature);

    private InstallTarget ResolveUserInstallTarget(GlobalJsonInfo? globalJson)
    {
        var pathResolution = _installPathResolver.Resolve(_command.InstallPath, globalJson);

        ValidateInstallPath(pathResolution.ResolvedInstallPath, pathResolution.PathSource, _command.ManifestPath);

        var installRoot = new DotnetInstallRoot(
            pathResolution.ResolvedInstallPath,
            InstallerUtilities.GetDefaultInstallArchitecture());

        return new InstallTarget(installRoot, pathResolution, InstallMechanism.Archive, Untracked: false, RequireReleasesJsonSignature: false);
    }

    /// <summary>
    /// Resolves the target in admin mode. When global.json sdk paths name a literal directory outside the
    /// system .NET location, .NET is extracted there from the archive, as in user mode, because the Windows
    /// installer bundle cannot install to that directory; that install is tracked unless <c>--untracked</c>
    /// is passed. Otherwise, including for the <c>$host$</c> sentinel, the bundle installs to the shared
    /// Program Files location, which requires <c>--untracked</c> (or an admin selection in the init form).
    /// Explicit install paths are rejected earlier by the admin mode command gate.
    /// </summary>
    private InstallTarget ResolveAdminModeInstallTarget(GlobalJsonInfo? globalJson, bool untrackedAcknowledged)
    {
        if (globalJson?.SdkPath is string globalJsonSdkPath
            && !InstallPathClassifier.IsAdminInstallPath(globalJsonSdkPath))
        {
            // The signed manifest is always preferred, and `BlockUnsignedDownloads` is enforced elsewhere - don't block a local repo with a daily SDK.
            return ResolveUserInstallTarget(globalJson);
        }

        if (!untrackedAcknowledged)
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.AdminModeRequiresUntracked,
                "dotnetup is in admin mode, which installs .NET system-wide with the official Windows installers and does not track those installations. " +
                "Run the command again with --untracked.");
        }

        var installRoot = _adminInstallRootResolver.Resolve(InstallerUtilities.GetDefaultInstallArchitecture());
        var systemPathResolution = new InstallPathResolver.InstallPathResolutionResult(installRoot.Path, InstallPathFromGlobalJson: null, PathSource.Default);
        return new InstallTarget(installRoot, systemPathResolution, InstallMechanism.WindowsInstallerBundle, Untracked: true, RequireReleasesJsonSignature: true);
    }

    internal static bool ShouldRunFirstUseOnboarding(DotnetAccessMode? accessMode, bool interactive, string? installPath, bool migrateFromSystem = false)
    {
        return !migrateFromSystem &&
            interactive &&
            installPath is null &&
            accessMode is null;
    }

    internal static bool ShouldPromptForStarterChannel(bool runOnboarding, MinimalInstallSpec[] componentSpecs)
    {
        // Only prompt for the starter channel on a first-run SDK install with no version/channel.
        // Other components (runtime, aspnetcore, etc.) carry their own resolution and should not
        // be silently turned into an SDK install via the starter-channel prompt.
        return runOnboarding &&
            componentSpecs is [{ Component: InstallComponent.SDK, VersionOrChannel: null }];
    }

    /// <summary>
    /// Resolves a single <see cref="MinimalInstallSpec"/> to a <see cref="ResolvedInstallRequest"/>
    /// by inferring the channel (from global.json or "latest"), resolving the version, and recording telemetry.
    /// </summary>
    /// <param name="spec">The component and optional version or channel to install.</param>
    /// <param name="target">Where and how the install is performed.</param>
    /// <param name="globalJsonPath">The global.json that applies to the current directory, if any.</param>
    /// <param name="globalJson">The parsed global.json, when its contents are needed for this install.</param>
    private ResolvedInstallRequest ResolveSpec(
        MinimalInstallSpec spec,
        InstallTarget target,
        string? globalJsonPath,
        GlobalJsonInfo? globalJson)
    {
        var component = spec.Component;
        var explicitChannel = spec.VersionOrChannel;

        var (channel, isFromGlobalJson) = ResolveChannel(component, explicitChannel, globalJson);

        // Validate the channel format before any network calls so bogus inputs (e.g. "preview-daily",
        // "100-daily", typos) fail fast with a clean InvalidChannel error instead of bubbling up as
        // a 404 from the release manifest or aka.ms redirect.
        if (!ChannelVersionResolver.IsValidChannelFormat(channel.Name))
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.InvalidChannel,
                $"'{channel.Name}' is not a recognized .NET version or channel for {component.GetDisplayName()}. "
                + "Use a channel like 'latest', 'lts', 'preview', a version scope like '10.0' or '10.0.1xx', "
                + "a daily-build scope like '10.0-daily' or '10.0.1xx-daily', or a fully-qualified version like '10.0.103'.");
        }

        var request = new DotnetInstallRequest(
            target.InstallRoot,
            channel,
            component,
            new InstallRequestOptions
            {
                ManifestPath = _command.ManifestPath,
                RequireMuxerUpdate = _command.RequireMuxerUpdate,
                InstallSource = isFromGlobalJson ? InstallSource.GlobalJson : InstallSource.Explicit,
                GlobalJsonPath = (isFromGlobalJson || _command.UpdateGlobalJson) ? globalJsonPath : null,
                Untracked = _command.Untracked || target.Untracked,
                Verbosity = _command.Verbosity,
                InstallMechanism = target.Mechanism,
                RequireReleasesJsonSignature = target.RequireReleasesJsonSignature,
            });

        var resolvedVersion = _command.ChannelVersionResolver.GetLatestVersionForChannel(
            request.Channel, request.Component, request.InstallRoot.Architecture, out bool usedDailyFallback);

        if (resolvedVersion is null)
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.VersionNotFound,
                $"Could not resolve channel '{channel.Name}' to a .NET version for {component.GetDisplayName()}.");
        }

        var resolved = new ResolvedInstallRequest(request, resolvedVersion) { UsedDailyFallback = usedDailyFallback };

        RecordInstallTelemetry(
            component, explicitChannel,
            _command.InstallPath, globalJsonPath,
            target.PathResolution, channel.Name, resolved);

        return resolved;
    }

    /// <summary>
    /// Determines the channel for an install spec. If the user provided an explicit channel, uses that.
    /// For SDK installs with no explicit channel, tries to infer from global.json.
    /// Falls back to "latest" if nothing else applies.
    /// </summary>
    internal static (UpdateChannel Channel, bool IsFromGlobalJson) ResolveChannel(
        InstallComponent component,
        string? explicitChannel,
        GlobalJsonInfo? globalJson)
    {
        if (explicitChannel is not null)
        {
            return (new UpdateChannel(explicitChannel), false);
        }

        if (component == InstallComponent.SDK && globalJson is not null)
        {
            if (InstallSpecResolver.EvaluateGlobalJsonForCommand(globalJson.GlobalJsonPath, globalJson.GlobalJsonContents) is { } channelFromGlobalJson)
            {
                SpectreAnsiConsole.MarkupLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}]{1} {2} will be installed since {3} specifies that version.[/]",
                    DotnetupTheme.Current.Dim,
                    component.GetDisplayName(),
                    channelFromGlobalJson.Name,
                    globalJson.GlobalJsonPath));
                return (channelFromGlobalJson, true);
            }
        }

        return (new UpdateChannel(ChannelVersionResolver.LatestChannel), false);
    }

    /// <summary>
    /// Executes resolved install requests via the install executor as a concurrent batch.
    /// Records install-result telemetry and rethrows the first failure, if any.
    /// </summary>
    private void ExecuteInstallRequests(List<ResolvedInstallRequest> requests)
    {
        InstallExecutor.ExecuteInstallsAndThrowOnFailure(requests, _command.Progress, _command.CommandProgressTarget, _command);
    }

    private void ValidateInstallPath(string installPath, PathSource pathSource, string? manifestPath)
    {
        // Block install paths that point to existing files (not directories)
        if (File.Exists(installPath))
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.InstallPathIsFile,
                $"The install path '{installPath}' is an existing file, not a directory. " +
                "Please specify a directory path for the installation.");
        }

        // Block system-managed install paths — dotnetup should not install there
        if (InstallPathClassifier.IsAdminInstallPath(installPath))
        {
            _command.SetCommandTag(TelemetryTagNames.InstallPathType, "system");
            _command.SetCommandTag(TelemetryTagNames.InstallPathSource, pathSource.ToString().ToLowerInvariant());
            throw new DotnetInstallException(
                DotnetInstallErrorCode.AdminPathBlocked,
                $"The install path '{installPath}' is a system-managed .NET location. " +
                "dotnetup cannot install to the default system .NET directory (Program Files\\dotnet on Windows, /usr/share/dotnet on Linux/macOS). " +
                "Use your system package manager or the official installer for system-wide installations, or choose a different path.");
        }

        if (!_command.Untracked)
        {
            ValidateNoUntrackedArtifacts(installPath, manifestPath);
        }
    }

    /// <summary>
    /// Throws if the install path contains .NET artifacts that are not tracked in the manifest.
    /// This is intentionally skipped when <c>--untracked</c> is specified, since untracked installs
    /// are expected to coexist with artifacts not in the manifest.
    /// </summary>
    internal static void ValidateNoUntrackedArtifacts(string installPath, string? manifestPath)
    {
        var installRoot = new DotnetInstallRoot(installPath, InstallerUtilities.GetDefaultInstallArchitecture());
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(manifestPath);
        if (!manifest.IsRootTracked(installRoot)
            && DotnetupSharedManifest.HasDotnetArtifacts(installRoot.Path))
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.InstallPathHasUntrackedArtifacts,
                $"The install path '{installRoot.Path}' already contains a .NET installation that is not tracked by dotnetup. " +
                "To avoid conflicts, use a different install path, remove the existing installation first, " +
                "or use the --untracked option to install without tracking.");
        }
    }

    private void RecordInstallTelemetry(
        InstallComponent component,
        string? requestedVersionOrChannel,
        string? explicitInstallPath,
        string? globalJsonPath,
        InstallPathResolver.InstallPathResolutionResult pathResolution,
        string resolvedChannel,
        ResolvedInstallRequest resolved)
    {
        string requestSource = requestedVersionOrChannel is not null
            ? "explicit"
            : globalJsonPath is not null
                ? "default-globaljson"
                : "default-latest";

        var currentInstallRoot = _currentInstallRoot.Value;

        _command.SetCommandTag(TelemetryTagNames.InstallComponent, component.ToString());
        _command.SetCommandTag(TelemetryTagNames.InstallRequestedVersion, VersionSanitizer.Sanitize(requestedVersionOrChannel));
        _command.SetCommandTag(TelemetryTagNames.InstallPathExplicit, (explicitInstallPath is not null).ToString());
        _command.SetCommandTag(TelemetryTagNames.InstallHasGlobalJson, (globalJsonPath is not null).ToString());
        _command.SetCommandTag(TelemetryTagNames.InstallExistingInstallType, currentInstallRoot is null ? "none" : InstallPathClassifier.ClassifyInstallPath(currentInstallRoot.Path));
        _command.SetCommandTag(TelemetryTagNames.InstallPathType, InstallPathClassifier.ClassifyInstallPath(pathResolution.ResolvedInstallPath, pathResolution.PathSource));
        _command.SetCommandTag(TelemetryTagNames.InstallPathSource, pathResolution.PathSource.ToString().ToLowerInvariant());
        _command.SetCommandTag(TelemetryTagNames.InstallMechanism, resolved.Request.Options.InstallMechanism.ToString().ToLowerInvariant());
        _command.SetCommandTag(TelemetryTagNames.InstallResolvedVersion, resolved.ResolvedVersion.ToString());
        _command.SetCommandTag(TelemetryTagNames.DotnetRequestSource, requestSource);
        _command.SetCommandTag(TelemetryTagNames.DotnetRequested, VersionSanitizer.Sanitize(resolvedChannel));
    }
}
