// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Bootstrapper.Commands.Runtime.Install;
using Microsoft.DotNet.Tools.Bootstrapper.Commands.Sdk.Install;
using Microsoft.DotNet.Tools.Bootstrapper.Shell;

namespace Microsoft.DotNet.Tools.Bootstrapper.Commands.Shared;

/// <summary>
/// Abstract base for SDK and Runtime install commands.
/// Exposes the shared command-line options so <see cref="InstallWorkflow"/>
/// can access them without taking a dozen parameters.
/// </summary>
internal abstract class InstallCommand : CommandBase
{
    private readonly Lazy<ChannelVersionResolver> _channelVersionResolver = new(() => new ChannelVersionResolver());

    public string? InstallPath { get; }
    public string? ManifestPath { get; }
    public bool Interactive { get; }
    public ProgressMode Progress { get; }
    internal IProgressTarget CommandProgressTarget => ProgressTarget;
    public Verbosity Verbosity { get; }
    public bool RequireMuxerUpdate { get; }
    public bool Untracked { get; }
    public bool DryRun { get; }
    public IEnvShellProvider? ShellProvider { get; }
    public bool MigrateFromSystem { get; }
    public virtual bool UpdateGlobalJson => false;
    public virtual IReadOnlyCollection<InstallComponent> MigrationComponents => [];

    public IDotnetEnvironmentManager DotnetEnvironment { get; }
    public ChannelVersionResolver ChannelVersionResolver => _channelVersionResolver.Value;

    /// <summary>The installs completed or found already present by this command, across every install batch it ran.</summary>
    internal List<InstallResult> CompletedInstalls { get; } = [];

    protected InstallCommand(
        ParseResult parseResult,
        string commandName,
        IDotnetEnvironmentManager? dotnetEnvironment = null)
        : base(parseResult, commandName)
    {
        InstallPath = parseResult.GetValue(CommonOptions.InstallPathOption);
        ManifestPath = parseResult.GetValue(CommonOptions.ManifestPathOption);
        Interactive = parseResult.GetValue(CommonOptions.InteractiveOption);
        Progress = CommonOptions.ResolveProgressMode(parseResult);
        Verbosity = parseResult.GetValue(CommonOptions.VerbosityOption);
        RequireMuxerUpdate = parseResult.GetValue(CommonOptions.RequireMuxerUpdateOption);
        Untracked = parseResult.GetValue(CommonOptions.UntrackedOption);
        DryRun = parseResult.GetValue(CommonOptions.DryRunOption);
        ShellProvider = parseResult.GetValue(CommonOptions.ShellOption);
        MigrateFromSystem = parseResult.GetValue(CommonOptions.MigrateFromSystemOption);

        DotnetEnvironment = dotnetEnvironment ?? new DotnetEnvironmentManager();
    }

    /// <inheritdoc/>
    internal override AdminModeSupport GetAdminModeSupport(Command command) =>
        command is RootCommand
            ? AdminModeSupport.Unsupported
            : AdminModeSupport.Allow(
                CommonOptions.UntrackedOption,
                CommonOptions.InteractiveOption,
                CommonOptions.NoProgressOption,
                CommonOptions.ProgressOption,
                CommonOptions.VerbosityOption,
                SdkInstallCommandParser.ChannelArguments,
                RuntimeInstallCommandParser.ComponentSpecsArgument);
}
