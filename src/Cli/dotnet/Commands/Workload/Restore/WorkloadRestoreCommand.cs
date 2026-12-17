// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.CommandLine;
using Microsoft.Build.Execution;
using Microsoft.Build.Logging;
using Microsoft.DotNet.Cli.Commands.Workload.Install;
using Microsoft.DotNet.Cli.Commands.Workload.Update;
using Microsoft.DotNet.Cli.Extensions;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.NET.Sdk.WorkloadManifestReader;

namespace Microsoft.DotNet.Cli.Commands.Workload.Restore;

internal sealed class WorkloadRestoreCommand : WorkloadCommandBase<WorkloadRestoreCommandDefinition>
{
    private readonly ParseResult _result;
    private readonly IEnumerable<string> _slnOrProjectArgument;

    public WorkloadRestoreCommand(ParseResult result, IReporter reporter = null)
        : base(result, reporter: reporter)
    {
        _result = result;
        _slnOrProjectArgument = result.GetValue(Definition.SlnOrProjectArgument);
    }

    public override int Execute(CancellationToken cancellationToken)
    {
        string currentDirectory = Directory.GetCurrentDirectory();
        List<string> allProjects = DiscoverAllProjects(
            currentDirectory,
            cancellationToken,
            _slnOrProjectArgument).Distinct().ToList();

        bool hasExplicitRestoreMode =
            _result.GetValue(Definition.WorkloadSetVersionOption)?.Any() == true ||
            !string.IsNullOrWhiteSpace(_result.GetValue(Definition.FromRollbackFileOption)) ||
            _result.GetValue(Definition.PrintDownloadLinkOnlyOption) ||
            !string.IsNullOrWhiteSpace(_result.GetValue(Definition.DownloadToCacheOption)) ||
            !string.IsNullOrWhiteSpace(_result.GetValue(Definition.SdkVersionOption)) ||
            !string.IsNullOrWhiteSpace(SdkDirectoryWorkloadManifestProvider.GlobalJsonReader.GetWorkloadVersionFromGlobalJson(
                SdkDirectoryWorkloadManifestProvider.GetGlobalJsonPath(currentDirectory), out _));

        // Only probe before update when no workloads are installed yet; otherwise keep the
        // update-first order so installed workloads are updated and CachingWorkloadResolver sees new manifests.
        List<WorkloadId> allWorkloadId = !hasExplicitRestoreMode && !WorkloadInstallDetector.HasInstalledWorkloadsForCurrentBand()
            ? RunTargetToGetWorkloadIds(allProjects)
            : null;
        if (allWorkloadId is { Count: 0 })
        {
            return 0;
        }

        var workloadResolverFactory = new WorkloadResolverFactory();
        var creationResult = workloadResolverFactory.Create();
        var workloadInstaller = WorkloadInstallerFactory.GetWorkloadInstaller(NullReporter.Instance, new SdkFeatureBand(creationResult.SdkVersion),
                                    creationResult.WorkloadResolver, Verbosity, creationResult.UserProfileDir, VerifySignatures, PackageDownloader,
                                    creationResult.DotnetPath, TempDirectoryPath, null, RestoreActionConfiguration, elevationRequired: true);
        var recorder = new WorkloadHistoryRecorder(
                           creationResult.WorkloadResolver,
                           workloadInstaller,
                           () => workloadResolverFactory.CreateForWorkloadSet(
                               creationResult.DotnetPath,
                               creationResult.SdkVersion.ToString(),
                               creationResult.UserProfileDir,
                               null));
        recorder.HistoryRecord.CommandName = "restore";

        recorder.Run(() =>
        {
            new WorkloadUpdateCommand(_result, recorder: recorder, isRestoring: true).Execute(cancellationToken);

            allWorkloadId ??= RunTargetToGetWorkloadIds(allProjects);
            if (allWorkloadId.Count == 0)
            {
                return;
            }

            Reporter.WriteLine(string.Format(CliCommandStrings.InstallingWorkloads, string.Join(" ", allWorkloadId)));

            new WorkloadInstallCommand(_result,
                workloadIds: allWorkloadId.Select(a => a.ToString()).ToList().AsReadOnly(),
                skipWorkloadManifestUpdate: true)
            {
                IsRunningRestore = true
            }.Execute(cancellationToken);
        });

        workloadInstaller.Shutdown();

        return 0;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL2026", Justification = "Temporary unblock for dotnet/msbuild#14064 (MSBuild build APIs are now [RequiresUnreferencedCode]). dotnet CLI runs MSBuild in-proc (not trimmed). Remove when dotnet/sdk#55225 is fixed.")]
    private List<WorkloadId> RunTargetToGetWorkloadIds(IEnumerable<string> allProjects)
    {
        const string GetRequiredWorkloadsTargetName = "_GetRequiredWorkloads";

        var globalProperties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"SkipResolvePackageAssets", "true"}
        };

        var allWorkloadId = new List<WorkloadId>();
        foreach (string projectFile in allProjects)
        {
            var project = new ProjectInstance(projectFile, globalProperties, null);
            if (!project.Targets.ContainsKey(GetRequiredWorkloadsTargetName))
            {
                continue;
            }

            bool buildResult = project.Build([GetRequiredWorkloadsTargetName],
                loggers: [
                    new ConsoleLogger(Verbosity.ToLoggerVerbosity())
                ],
                remoteLoggers: [],
                targetOutputs: out var targetOutputs);

            if (buildResult == false)
            {
                throw new GracefulException(
                    string.Format(
                        CliCommandStrings.FailedToRunTarget,
                        projectFile),
                    isUserError: false);
            }

            var targetResult = targetOutputs[GetRequiredWorkloadsTargetName];
            allWorkloadId.AddRange(targetResult.Items.Select(item => new WorkloadId(item.ItemSpec)));
        }

        allWorkloadId = [.. allWorkloadId.Distinct()];
        return allWorkloadId;
    }


    internal static List<string> DiscoverAllProjects(
        string currentDirectory,
        CancellationToken cancellationToken,
        IEnumerable<string> slnOrProjectArgument = null)
    {
        var slnFiles = new List<string>();
        var projectFiles = new List<string>();
        if (slnOrProjectArgument == null || !slnOrProjectArgument.Any())
        {
            slnFiles = [.. SlnFileFactory.ListSolutionFilesInDirectory(currentDirectory, includeSolutionFilterFiles: true)];
            projectFiles.AddRange(Directory.GetFiles(currentDirectory, "*.*proj"));
        }
        else
        {
            slnFiles = [.. slnOrProjectArgument
                .Where(s =>
                    Path.GetExtension(s).Equals(".sln", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(s).Equals(".slnx", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(s).Equals(".slnf", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFullPath)];
            projectFiles = [.. slnOrProjectArgument
                .Where(s => Path.GetExtension(s).EndsWith("proj", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFullPath)];
        }

        foreach (string solutionFilePath in slnFiles)
        {
            var solutionFile = SlnFileFactory.CreateFromFileOrDirectory(solutionFilePath, cancellationToken);
            var projectPathBaseDirectory = Path.GetDirectoryName(solutionFilePath)!;

            if (Path.GetExtension(solutionFilePath).Equals(".slnf", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(solutionFile.Description))
            {
                projectPathBaseDirectory = Path.GetDirectoryName(solutionFile.Description)!;
            }

            projectFiles.AddRange(solutionFile.SolutionProjects.Select(
                p => Path.GetFullPath(p.FilePath, projectPathBaseDirectory)));
        }

        if (projectFiles.Count == 0)
        {
            throw new GracefulException(
                CliCommandStrings.CouldNotFindAProject,
                currentDirectory, "--project");
        }

        return projectFiles;
    }
}
