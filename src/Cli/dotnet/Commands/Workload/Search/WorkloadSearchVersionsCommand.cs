// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Deployment.DotNet.Releases;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Commands.Workload.Install;
using Microsoft.DotNet.Cli.Extensions;
using Microsoft.DotNet.Cli.NuGetPackageDownloader;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.Configurer;
using Microsoft.NET.Sdk.WorkloadManifestReader;

namespace Microsoft.DotNet.Cli.Commands.Workload.Search;

internal sealed class WorkloadSearchVersionsCommand : WorkloadCommandBase<WorkloadSearchVersionsCommandDefinition>
{
    private readonly ReleaseVersion _sdkVersion;
    private readonly int _numberOfWorkloadSetsToTake;
    private readonly string _workloadSetOutputFormat;
    private readonly IInstaller _installer;
    private readonly IEnumerable<string> _workloadVersion;
    private readonly bool _includePreviews;
    private readonly IWorkloadResolver _resolver;
    private readonly PackageSourceLocation _packageSourceLocation;

    public WorkloadSearchVersionsCommand(
        ParseResult result,
        IReporter reporter = null,
        IWorkloadResolverFactory workloadResolverFactory = null,
        IInstaller installer = null,
        INuGetPackageDownloader nugetPackageDownloader = null,
        IWorkloadResolver resolver = null,
        ReleaseVersion sdkVersion = null)
        : base(result, reporter, nugetPackageDownloader: nugetPackageDownloader)
    {
        workloadResolverFactory ??= new WorkloadResolverFactory();

        if (!string.IsNullOrEmpty(result.GetValue(Definition.Parent.VersionOption)))
        {
            throw new GracefulException(CliCommandStrings.SdkVersionOptionNotSupported);
        }

        var creationResult = workloadResolverFactory.Create();

        _sdkVersion = sdkVersion ?? creationResult.SdkVersion;
        _resolver = resolver ?? creationResult.WorkloadResolver;

        _numberOfWorkloadSetsToTake = result.GetValue(Definition.TakeOption);
        _workloadSetOutputFormat = result.GetValue(Definition.FormatOption);

        _packageSourceLocation = result.ToPackageSourceLocation(Definition.ConfigOption, Definition.SourceOption);

        // For these operations, we don't have to respect 'msi' because they're equivalent between the two workload
        // install types, and FileBased is much easier to work with.
        _installer = installer ?? GenerateInstaller(Reporter, new SdkFeatureBand(_sdkVersion), _resolver, Verbosity, TempDirectoryPath, _packageSourceLocation, RestoreActionConfiguration);

        _workloadVersion = result.GetValue(Definition.WorkloadVersionArgument);

        _includePreviews = result.HasOption(Definition.IncludePreviewsOption) ?
            result.GetValue(Definition.IncludePreviewsOption) :
            new SdkFeatureBand(_sdkVersion).IsPrerelease;

    }

    private static IInstaller GenerateInstaller(IReporter reporter, SdkFeatureBand sdkFeatureBand, IWorkloadResolver workloadResolver, VerbosityOptions verbosity, string tempDirPath, PackageSourceLocation packageSourceLocation, RestoreActionConfig restoreActionConfig)
    {
        return new FileBasedInstaller(
            reporter,
            sdkFeatureBand,
            workloadResolver,
            CliFolderPathCalculator.DotnetUserProfileFolderPath,
            nugetPackageDownloader: null,
            dotnetDir: Path.GetDirectoryName(Environment.ProcessPath),
            // Share the command's temp directory so the workload set package downloaded and extracted for
            // `search version <version>` is deleted with it.
            tempDirPath: tempDirPath,
            verbosity: verbosity,
            packageSourceLocation: packageSourceLocation,
            restoreActionConfig: restoreActionConfig ?? new RestoreActionConfig(),
            nugetPackageDownloaderVerbosity: VerbosityOptions.quiet
            );
    }

    protected override int ExecuteCore(CancellationToken cancellationToken)
    {
        if (_workloadVersion.Count() == 0)
        {
            List<string> versions;
            try
            {
                versions = GetVersions(_numberOfWorkloadSetsToTake, cancellationToken);
            }
            catch (NuGetPackageNotFoundException)
            {
                Utils.Reporter.Error.WriteLine(string.Format(CliCommandStrings.NoWorkloadVersionsFound, new SdkFeatureBand(_sdkVersion)));
                return 0;
            }

            if (_workloadSetOutputFormat?.Equals("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                Reporter.WriteLine(JsonSerializer.Serialize(versions.Select(version => new Dictionary<string, string>()
                {
                    { "workloadVersion", version }
                }), WorkloadSearchVersionsJsonSerializerContext.Default.IEnumerableDictionaryStringString));
            }
            else
            {
                Reporter.WriteLine(string.Join('\n', versions));
            }
        }
        else if (_workloadVersion.Any(v => v.Contains('@')))
        {
            var versions = FindBestWorkloadSetsFromComponents(cancellationToken)?.Take(_numberOfWorkloadSetsToTake);
            if (versions is null)
            {
                return 0;
            }

            if (!versions.Any())
            {
                Reporter.WriteLine(string.Format(CliCommandStrings.WorkloadVersionWithSpecifiedManifestNotFound, string.Join(' ', _workloadVersion)));
            }
            else if (_workloadSetOutputFormat?.Equals("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                Reporter.WriteLine(JsonSerializer.Serialize(versions.Select(version => version.ToDictionary(_ => "workloadVersion", v => v)), WorkloadSearchVersionsJsonSerializerContext.Default.IEnumerableDictionaryStringString));
            }
            else
            {
                Reporter.WriteLine(string.Join('\n', versions));
            }
        }
        else
        {
            var workloadSet = _installer.GetWorkloadSetContents(_workloadVersion.Single(), cancellationToken);
            if (_workloadSetOutputFormat?.Equals("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                var set = new WorkloadSet() { ManifestVersions = workloadSet.ManifestVersions };
                Reporter.WriteLine(JsonSerializer.Serialize(new Dictionary<string, Dictionary<string, string>>()
                {
                    { "manifestVersions", set.ToDictionaryForJson() }
                }, WorkloadSearchVersionsJsonSerializerContext.Default.DictionaryStringDictionaryStringString));
            }
            else
            {
                PrintableTable<KeyValuePair<ManifestId, (ManifestVersion Version, SdkFeatureBand FeatureBand)>> table = new();
                table.AddColumn(CliCommandStrings.WorkloadManifestIdColumn, manifest => manifest.Key.ToString());
                table.AddColumn(CliCommandStrings.WorkloadManifestFeatureBandColumn, manifest => manifest.Value.FeatureBand.ToString());
                table.AddColumn(CliCommandStrings.WorkloadManifestVersionColumn, manifest => manifest.Value.Version.ToString());
                table.PrintRows(workloadSet.ManifestVersions, l => Reporter.WriteLine(l));
            }
        }

        return 0;
    }

    private List<string> GetVersions(
        int numberOfWorkloadSetsToTake,
        CancellationToken cancellationToken)
    {
        return GetVersions(
            numberOfWorkloadSetsToTake,
            new SdkFeatureBand(_sdkVersion),
            _installer,
            _includePreviews,
            PackageDownloader,
            _resolver,
            cancellationToken,
            _packageSourceLocation,
            RestoreActionConfiguration,
            TempDirectoryPath);
    }

    private static List<string> GetVersions(
        int numberOfWorkloadSetsToTake,
        SdkFeatureBand featureBand,
        IInstaller installer,
        bool includePreviews,
        INuGetPackageDownloader packageDownloader,
        IWorkloadResolver resolver,
        CancellationToken cancellationToken,
        PackageSourceLocation packageSourceLocation,
        RestoreActionConfig restoreActionConfig,
        string tempDirPath)
    {
        installer ??= GenerateInstaller(Utils.Reporter.NullReporter, featureBand, resolver, VerbosityOptions.d, tempDirPath, packageSourceLocation, restoreActionConfig);
        var packageId = installer.GetManifestPackageId(new ManifestId("Microsoft.NET.Workloads"), featureBand);

        return [.. packageDownloader.GetLatestPackageVersions(packageId, numberOfWorkloadSetsToTake, cancellationToken, packageSourceLocation: packageSourceLocation, includePreview: includePreviews)
            .GetAwaiter().GetResult()
            .Select(version => featureBand.GetWorkloadSetPackageVersion(version.ToString()))];
    }

    private IEnumerable<string> FindBestWorkloadSetsFromComponents(CancellationToken cancellationToken)
    {
        return FindBestWorkloadSetsFromComponents(
            new SdkFeatureBand(_sdkVersion),
            _installer,
            _includePreviews,
            PackageDownloader,
            _workloadVersion,
            _resolver,
            _numberOfWorkloadSetsToTake,
            cancellationToken,
            _packageSourceLocation,
            RestoreActionConfiguration,
            TempDirectoryPath);
    }

    /// <param name="tempDirPath">The temp directory to give the installer created when <paramref name="installer"/> is
    /// <see langword="null"/>. Pass the calling command's directory so it is deleted with the command.</param>
    public static IEnumerable<string> FindBestWorkloadSetsFromComponents(
        SdkFeatureBand featureBand,
        IInstaller installer,
        bool includePreviews,
        INuGetPackageDownloader packageDownloader,
        IEnumerable<string> workloadVersions,
        IWorkloadResolver resolver,
        int numberOfWorkloadSetsToTake,
        CancellationToken cancellationToken,
        PackageSourceLocation packageSourceLocation = null,
        RestoreActionConfig restoreActionConfig = null,
        string tempDirPath = null)
    {
        installer ??= GenerateInstaller(Utils.Reporter.NullReporter, featureBand, resolver, VerbosityOptions.d, tempDirPath, packageSourceLocation, restoreActionConfig);
        List<string> versions;
        try
        {
            // 0 indicates 'give all versions'. Not all will match, so we don't know how many we will need
            versions = GetVersions(0, featureBand, installer, includePreviews, packageDownloader, resolver, cancellationToken, packageSourceLocation, restoreActionConfig, tempDirPath);
        }
        catch (NuGetPackageNotFoundException)
        {
            Utils.Reporter.Error.WriteLine(string.Format(CliCommandStrings.NoWorkloadVersionsFound, featureBand));
            return null;
        }

        var manifestIdsAndVersions = workloadVersions.Select(version =>
        {
            var split = version.Split('@');
            return (new ManifestId(resolver.GetManifestFromWorkload(new WorkloadId(split[0])).Id), new ManifestVersion(split[1]));
        });

        // Since these are ordered by version (descending), the first is the highest version
        return versions.Where(version =>
        {
            var manifestVersions = installer.GetWorkloadSetContents(version, cancellationToken).ManifestVersions;
            return manifestIdsAndVersions.All(tuple => manifestVersions.ContainsKey(tuple.Item1) && manifestVersions[tuple.Item1].Version.Equals(tuple.Item2));
        }).Take(numberOfWorkloadSetsToTake);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(IEnumerable<Dictionary<string, string>>))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, string>>))]
internal partial class WorkloadSearchVersionsJsonSerializerContext : JsonSerializerContext;
