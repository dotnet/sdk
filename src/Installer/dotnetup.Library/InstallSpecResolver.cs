// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text.Json;
using Microsoft.Deployment.DotNet.Releases;
using Microsoft.Dotnet.Installation.Internal;

namespace Microsoft.DotNet.Tools.Bootstrapper;

/// <summary>
/// Resolves saved specs against installations in the same root and architecture.
/// Reads current repository requirements without modifying specs or installations.
/// Callers handle inactive registrations and report errors.
/// </summary>
internal static class InstallSpecResolver
{
    public static InstallSpecResolution Resolve(InstallSpec spec, IEnumerable<Installation> installations)
    {
        var result = Evaluate(spec);
        if (result.Spec is { } requirement)
        {
            result.MatchingInstallations = GetMatchingInstallations(spec, requirement, installations).ToList();
        }
        return result;
    }

    /// <summary>
    /// Returns installations eligible for <paramref name="requirement"/>, newest first. Repository requirements
    /// also match stabilized builds through their product version.
    /// </summary>
    public static IEnumerable<Installation> GetMatchingInstallations(InstallSpec spec, UpdateChannel requirement, IEnumerable<Installation> installations) =>
        GetMatchingInstallations(spec.Component, requirement, installations,
            i => i.Component, i => ReleaseVersion.TryParse(i.Version, out var version) ? version : null,
            spec.InstallSource == InstallSource.GlobalJson
                ? i => ReleaseVersion.TryParse(i.ProductVersion, out var version) ? version : null : null);

    /// <summary>Returns eligible installations ordered newest first.</summary>
    public static IEnumerable<T> GetMatchingInstallations<T>(InstallComponent component, UpdateChannel requirement,
        IEnumerable<T> installations, Func<T, InstallComponent> getComponent, Func<T, ReleaseVersion?> getVersion,
        Func<T, ReleaseVersion?>? getProductVersion)
        where T : class =>
        installations.Where(i => getComponent(i) == component)
            .Select(i => (Installation: i, Version: getVersion(i)))
            .Where(i => i.Version is { } version && (requirement.IsSatisfiedBy(version) ||
                (getProductVersion?.Invoke(i.Installation) is { } productVersion && requirement.IsSatisfiedBy(productVersion))))
            .OrderByDescending(i => i.Version)
            .Select(i => i.Installation);

    /// <summary>
    /// Evaluates a requirement using the supplied parsed contents, or the current file when none are supplied.
    /// </summary>
    public static InstallSpecResolution Evaluate(InstallSpec spec, GlobalJsonContents? globalJsonContents = null)
    {
        if (spec.InstallSource != InstallSource.GlobalJson)
        {
            return new InstallSpecResolution { Spec = new UpdateChannel(spec.VersionOrChannel) };
        }

        try
        {
            if (string.IsNullOrEmpty(spec.GlobalJsonPath))
            {
                throw new JsonException(string.Format(CultureInfo.InvariantCulture,
                    Strings.GlobalJsonMissingPath, spec.Component.GetDisplayName(), spec.VersionOrChannel));
            }
            var sdk = globalJsonContents is not null
                ? GlobalJsonChannelResolver.GetSdkSection(globalJsonContents)
                : GlobalJsonChannelResolver.ReadSdkSection(spec.GlobalJsonPath);
            return new InstallSpecResolution
            {
                IsActive = sdk is not null,
                GlobalJsonSdk = sdk,
                Spec = sdk is not null ? GlobalJsonChannelResolver.CreateChannel(sdk) : null
            };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new InstallSpecResolution { IsActive = false };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new InstallSpecResolution
            {
                Spec = spec.MinimumVersion is { } minimum && spec.AllowPrerelease is { } previews
                    ? new UpdateChannel(spec.VersionOrChannel, new ReleaseVersion(minimum), previews) : null,
                Failure = ex is JsonException json && !string.IsNullOrEmpty(spec.GlobalJsonPath)
                    ? GlobalJsonHelper.CreateMalformedGlobalJsonException(spec.GlobalJsonPath, json)
                    : GlobalJsonHelper.CreateUnreadableGlobalJsonException(spec.GlobalJsonPath, ex)
            };
        }
    }

    /// <summary>
    /// Evaluates the SDK requirement of the global.json file a command relies on, using its already
    /// parsed <paramref name="contents"/>. Returns null when the file has no SDK version.
    /// </summary>
    /// <exception cref="DotnetInstallException">The file has invalid SDK settings.</exception>
    public static UpdateChannel? EvaluateGlobalJsonForCommand(string globalJsonPath, GlobalJsonContents contents)
    {
        var evaluation = Evaluate(new InstallSpec
        {
            Component = InstallComponent.SDK, InstallSource = InstallSource.GlobalJson, GlobalJsonPath = globalJsonPath
        }, contents);
        return evaluation.Failure is { } failure ? throw failure : evaluation.Spec;
    }
}
