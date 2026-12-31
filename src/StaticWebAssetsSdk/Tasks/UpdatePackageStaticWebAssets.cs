// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using Microsoft.AspNetCore.StaticWebAssets.Tasks.Utils;
using Microsoft.Build.Framework;

namespace Microsoft.AspNetCore.StaticWebAssets.Tasks;

[MSBuildMultiThreadableTask]
public class UpdatePackageStaticWebAssets : Task, IMultiThreadableTask
{
    /// <inheritdoc/>
    public TaskEnvironment TaskEnvironment { get; set; } = TaskEnvironment.Fallback;

    [Required]
    public ITaskItem[] Assets { get; set; }

    public string IntermediateOutputPath { get; set; }

    public string ProjectPackageId { get; set; }

    public string ProjectBasePath { get; set; }

    [Output]
    public ITaskItem[] UpdatedAssets { get; set; }

    [Output]
    public ITaskItem[] OriginalAssets { get; set; }

    [Output]
    public ITaskItem[] RemappedEndpoints { get; set; }

    [Output]
    public ITaskItem[] OriginalFrameworkEndpoints { get; set; }

    public ITaskItem[] Endpoints { get; set; }

    public override bool Execute()
    {
        try
        {
            var originalAssets = new List<ITaskItem>();
            var updatedAssets = new List<ITaskItem>();
            var assetMapping = new Dictionary<string, (string NewIdentity, string OldBasePath)>(OSPath.PathComparer);
            var endpointsByAssetFile = Endpoints is { Length: > 0 }
                ? StaticWebAssetEndpoint.ToAssetFileDictionary(Endpoints)
                : null;

            for (var i = 0; i < Assets.Length; i++)
            {
                var candidate = Assets[i];
                var sourceType = candidate.GetMetadata(nameof(StaticWebAsset.SourceType));

                if (StaticWebAsset.SourceTypes.IsPackage(sourceType))
                {
                    originalAssets.Add(candidate);
                    var asset = StaticWebAsset.FromV1TaskItem(candidate, TaskEnvironment);
                    RestoreFingerprintToken(asset, endpointsByAssetFile);
                    updatedAssets.Add(asset.ToTaskItem());
                }
                else if (StaticWebAsset.SourceTypes.IsFramework(sourceType))
                {
                    originalAssets.Add(candidate);
                    var asset = StaticWebAsset.FromV1TaskItem(candidate, TaskEnvironment);

                    // Restore the token while the asset still has the package identity and base path that the
                    // package endpoints refer to. Materialization strips tokens when computing the file path.
                    RestoreFingerprintToken(asset, endpointsByAssetFile);
                    var (transformed, oldPath, oldBasePath) = StaticWebAsset.MaterializeFrameworkAsset(
                        asset, IntermediateOutputPath, ProjectPackageId, ProjectBasePath, Log, TaskEnvironment);
                    if (transformed != null)
                    {
                        updatedAssets.Add(transformed.ToTaskItem());
                        assetMapping[oldPath] = (transformed.Identity, oldBasePath);
                    }
                }
            }

            OriginalAssets = [.. originalAssets];
            UpdatedAssets = [.. updatedAssets];

            if (Endpoints != null && assetMapping.Count > 0)
            {
                RemapEndpoints(assetMapping);
            }
        }
        catch (Exception ex)
        {
            Log.LogError(ex.ToString());
        }

        return !Log.HasLoggedErrors;
    }

    // Packages that use the .props package format (net10.0 and earlier) describe each asset with its fingerprint
    // token already resolved away, even though they still define the endpoints for the fingerprinted route:
    // * For an asset whose file is not fingerprinted ('lib#[.{fingerprint}]?.css'), RelativePath is 'lib.css'.
    // * For an asset whose file is fingerprinted ('Lib#[.{fingerprint}]!.bundle.scp.css' or
    //   'app#[.{fingerprint}].js'), RelativePath is 'Lib.{fingerprint}.bundle.scp.css' or 'app.{fingerprint}.js'.
    // Without the token, the endpoints defined downstream for this asset's compressed alternatives don't carry the
    // 'fingerprint' property, although the package's own fingerprinted endpoint does. Compression negotiation pairs
    // endpoints by that property, so the fingerprinted route is never content-negotiated. Restore the token from the
    // package endpoints, which produces the same asset definition that the JSON package manifest (net11.0+) preserves.
    // Only the default '.{fingerprint}' expression is recognized; assets using custom fingerprint expressions keep
    // their relative path.
    private void RestoreFingerprintToken(StaticWebAsset asset, IDictionary<string, List<StaticWebAssetEndpoint>> endpointsByAssetFile)
    {
        var fingerprint = asset.Fingerprint;
        var relativePath = asset.RelativePath;
        if (endpointsByAssetFile == null ||
            string.IsNullOrEmpty(fingerprint) ||
            string.IsNullOrEmpty(relativePath) ||
            relativePath.Contains("#[") ||
            asset.IsAlternativeAsset() ||
            !endpointsByAssetFile.TryGetValue(asset.Identity, out var endpoints))
        {
            return;
        }

        // Package endpoint routes include the package base path, also for framework assets (which ComputeLogicalPath
        // would compute without it).
        var logicalPath = StaticWebAsset.CombineNormalizedPaths("", asset.BasePath, relativePath, '/');
        if (!logicalPath.EndsWith(relativePath, StringComparison.Ordinal))
        {
            return;
        }

        var relativePathStart = logicalPath.Length - relativePath.Length;
        var fingerprintSegment = "." + fingerprint;
        foreach (var fingerprintedEndpoint in endpoints)
        {
            if (!IsCandidateEndpoint(fingerprintedEndpoint) || !HasProperty(fingerprintedEndpoint, "fingerprint", fingerprint))
            {
                continue;
            }

            var fingerprintedRoute = fingerprintedEndpoint.Route;

            // File is not fingerprinted: the fingerprinted route is the logical path with '.{fingerprint}' inserted
            // somewhere inside the relative path (for example before the extension, or before '.razor.js').
            var index = FindInsertedSegment(fingerprintedRoute, logicalPath, fingerprintSegment, relativePathStart);
            if (index >= 0)
            {
                UpdateRelativePath(asset, relativePath, relativePath.Insert(index - relativePathStart, "#[.{fingerprint}]?"), fingerprintedRoute);
                return;
            }

            // File is fingerprinted: the logical path is the fingerprinted route.
            if (!string.Equals(fingerprintedRoute, logicalPath, StringComparison.Ordinal))
            {
                continue;
            }

            // Preferred token ('!'): the package also defines an endpoint for the same asset whose route is the
            // logical path without '.{fingerprint}'.
            foreach (var endpoint in endpoints)
            {
                if (!IsCandidateEndpoint(endpoint))
                {
                    continue;
                }

                index = FindInsertedSegment(logicalPath, endpoint.Route, fingerprintSegment, relativePathStart);
                if (index >= 0)
                {
                    UpdateRelativePath(asset, relativePath, ReplaceSegmentWithToken(relativePath, index - relativePathStart, fingerprintSegment.Length, "#[.{fingerprint}]!"), fingerprintedRoute);
                    return;
                }
            }

            // Required token (no qualifier): there is no non-fingerprinted route, but the fingerprinted endpoint is
            // labeled with the logical path without '.{fingerprint}'.
            var label = GetPropertyValue(fingerprintedEndpoint, "label");
            index = string.IsNullOrEmpty(label) ? -1 : FindInsertedSegment(logicalPath, label, fingerprintSegment, relativePathStart);
            if (index >= 0)
            {
                UpdateRelativePath(asset, relativePath, ReplaceSegmentWithToken(relativePath, index - relativePathStart, fingerprintSegment.Length, "#[.{fingerprint}]"), fingerprintedRoute);
                return;
            }
        }
    }

    private static bool IsCandidateEndpoint(StaticWebAssetEndpoint endpoint) =>
        !string.IsNullOrEmpty(endpoint.Route) && (endpoint.Selectors == null || endpoint.Selectors.Length == 0);

    private static string ReplaceSegmentWithToken(string relativePath, int index, int segmentLength, string token) =>
        relativePath.Remove(index, segmentLength).Insert(index, token);

    private void UpdateRelativePath(StaticWebAsset asset, string relativePath, string updatedRelativePath, string fingerprintedRoute)
    {
        asset.RelativePath = updatedRelativePath;
        Log.LogMessage(MessageImportance.Low, "Restored fingerprint token for package asset '{0}': relative path '{1}' updated to '{2}' from endpoint '{3}'.",
            asset.Identity, relativePath, updatedRelativePath, fingerprintedRoute);
    }

    // Returns the index at which 'segment' was inserted into 'path' to produce 'pathWithSegment', considering only
    // insertion points at or after 'minIndex', or -1 when 'pathWithSegment' is not such an insertion.
    private static int FindInsertedSegment(string pathWithSegment, string path, string segment, int minIndex)
    {
        if (pathWithSegment.Length != path.Length + segment.Length || minIndex > path.Length)
        {
            return -1;
        }

        for (var index = pathWithSegment.IndexOf(segment, minIndex, StringComparison.Ordinal);
            index >= 0;
            index = pathWithSegment.IndexOf(segment, index + 1, StringComparison.Ordinal))
        {
            if (string.CompareOrdinal(pathWithSegment, 0, path, 0, index) == 0 &&
                string.CompareOrdinal(pathWithSegment, index + segment.Length, path, index, path.Length - index) == 0)
            {
                return index;
            }
        }

        return -1;
    }

    private static bool HasProperty(StaticWebAssetEndpoint endpoint, string name, string value) =>
        string.Equals(GetPropertyValue(endpoint, name), value, StringComparison.Ordinal);

    private static string GetPropertyValue(StaticWebAssetEndpoint endpoint, string name)
    {
        foreach (var property in endpoint.EndpointProperties ?? [])
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private void RemapEndpoints(Dictionary<string, (string NewIdentity, string OldBasePath)> assetMapping)
    {
        var remappedEndpoints = new List<StaticWebAssetEndpoint>();
        var originalEndpointItems = new List<ITaskItem>();
        var parsedEndpoints = StaticWebAssetEndpoint.FromItemGroup(Endpoints);

        var endpointsByRoute = new Dictionary<string, List<(StaticWebAssetEndpoint Parsed, int OriginalIndex)>>(StringComparer.Ordinal);
        for (var i = 0; i < parsedEndpoints.Length; i++)
        {
            var endpoint = parsedEndpoints[i];
            if (!endpointsByRoute.TryGetValue(endpoint.Route, out var group))
            {
                group = [];
                endpointsByRoute[endpoint.Route] = group;
            }
            group.Add((endpoint, i));
        }

        var routeSegments = new List<PathTokenizer.Segment>();
        var basePathSegments = new List<PathTokenizer.Segment>();

        foreach (var kvp in endpointsByRoute)
        {
            var group = kvp.Value;
            var groupNeedsRemapping = false;
            foreach (var (endpoint, _) in group)
            {
                if (!string.IsNullOrEmpty(endpoint.AssetFile) && assetMapping.ContainsKey(endpoint.AssetFile))
                {
                    groupNeedsRemapping = true;
                    break;
                }
            }

            if (groupNeedsRemapping)
            {
                foreach (var (endpoint, originalIndex) in group)
                {
                    // Capture the original endpoint task item for removal.
                    originalEndpointItems.Add(Endpoints[originalIndex]);

                    if (!string.IsNullOrEmpty(endpoint.AssetFile) && assetMapping.TryGetValue(endpoint.AssetFile, out var info))
                    {
                        var oldAssetFile = endpoint.AssetFile;
                        endpoint.AssetFile = info.NewIdentity;

                        StaticWebAssetEndpoint.RemapEndpointRoute(endpoint, info.OldBasePath, ProjectBasePath, routeSegments, basePathSegments);

                        Log.LogMessage(MessageImportance.Low, "Remapped endpoint route from '{0}' to '{1}', AssetFile from '{2}' to '{3}'.",
                            kvp.Key, endpoint.Route, oldAssetFile, info.NewIdentity);
                    }
                    remappedEndpoints.Add(endpoint);
                }
            }
        }

        OriginalFrameworkEndpoints = [.. originalEndpointItems];
        RemappedEndpoints = StaticWebAssetEndpoint.ToTaskItems(remappedEndpoints);
    }

}
