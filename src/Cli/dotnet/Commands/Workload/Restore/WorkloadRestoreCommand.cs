// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.CommandLine;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Exceptions;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;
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

    protected override int ExecuteCore(CancellationToken cancellationToken)
    {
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
            // First discover projects. This may return an error if no projects are found, and we shouldn't delay until after Update if that's the case.
            var allProjects = DiscoverAllProjects(
                Directory.GetCurrentDirectory(),
                cancellationToken,
                _slnOrProjectArgument).Distinct();

            // Then update manifests and install a workload set as necessary
            new WorkloadUpdateCommand(_result, recorder: recorder, isRestoring: true).Execute(cancellationToken);

            List<WorkloadId> allWorkloadId = RunTargetToGetWorkloadIds(allProjects);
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

        // Evaluation resolves MSBuild project SDKs in-process (for example via the NuGet SDK resolver),
        // so it needs the same environment as other in-process MSBuild operations, such as DOTNET_HOST_PATH
        // for NuGet credential provider plugins.
        using var _ = MSBuildForwardingAppWithoutLogging.SetMSBuildRequiredEnvironmentVariables();

        // Evaluation errors (for example, SDK resolver failures) are only logged, so collect them to report
        // why a project could not be evaluated. They are not written on success to keep the output unchanged.
        var evaluationErrors = new EvaluationErrorLogger();
        using var projectCollection = new ProjectCollection(
            globalProperties: null,
            loggers: [evaluationErrors],
            toolsetDefinitionLocations: ToolsetDefinitionLocations.Default);

        var allWorkloadId = new List<WorkloadId>();
        foreach (string projectFile in allProjects)
        {
            evaluationErrors.Clear();
            ProjectInstance project;
            try
            {
                project = new ProjectInstance(projectFile, globalProperties, toolsVersion: null, projectCollection);
            }
            catch (InvalidProjectFileException e)
            {
                throw new GracefulException(
                    string.Format(CliStrings.ProjectCouldNotBeEvaluated, projectFile, evaluationErrors.GetErrorDetails(e)),
                    e);
            }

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

    /// <summary>
    /// Collects the errors logged while evaluating a project so they can be reported when evaluation fails.
    /// </summary>
    private sealed class EvaluationErrorLogger : ILogger
    {
        private readonly List<BuildErrorEventArgs> _errors = [];

        public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Quiet;

        public string Parameters { get; set; }

        public void Initialize(IEventSource eventSource) => eventSource.ErrorRaised += (_, e) => _errors.Add(e);

        public void Shutdown()
        {
        }

        public void Clear() => _errors.Clear();

        public string GetErrorDetails(InvalidProjectFileException exception)
        {
            var details = _errors.Select(FormatError).ToList();
            if (!_errors.Any(e => string.Equals(e.Message, exception.BaseMessage, StringComparison.Ordinal)))
            {
                details.Add(exception.Message);
            }

            return string.Join(Environment.NewLine, details.Distinct());
        }

        private static string FormatError(BuildErrorEventArgs error)
        {
            string location = string.IsNullOrEmpty(error.File)
                ? string.Empty
                : error.LineNumber > 0 ? $"{error.File}({error.LineNumber},{error.ColumnNumber}): " : $"{error.File}: ";
            string code = string.IsNullOrEmpty(error.Code) ? string.Empty : $" {error.Code}";
            return $"{location}error{code}: {error.Message}";
        }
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
