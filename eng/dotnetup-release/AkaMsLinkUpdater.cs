// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Microsoft.DotNet.Dotnetup.Release;

internal static class AkaMsLinkUpdater
{
    private const string ApiRoot = "https://redirectionapi-ame.trafficmanager.net/api/aka/1/ncd";
    private const string Owners = "marcpop;chethusk;daplaist;noahgilson";
    private const string GroupOwner = "dotnetShortlinkAdmins";
    private const string CreatedBy = "dn-bot";

    internal static async Task<AkaMsUpdateJournal> UpdateAsync(
        AkaChangePlan plan, CdnRelease cdn, HttpClient client, bool rollbackAllowed, Func<AkaMsUpdateJournal, Task> recordProgress)
    {
        AkaLinkPlanning.ValidateVerifiedTargets(plan, cdn);
        if (plan.Variant is not ("daily" or "preview") || !AkaLinkPlanning.IsChannelForVariant(plan) || plan.Changes.Length != 20)
        {
            throw new InvalidDataException("Aka.ms updates require the complete verified link plan for a supported channel.");
        }

        if (!AkaLinkPlanning.IsComparableVersion(plan.Version, plan.Variant))
        {
            throw new InvalidDataException($"Cannot compare the selected {plan.Variant} version: {plan.Version}");
        }

        List<AkaMsUpdateFile> files = [];
        AkaMsUpdateJournal journal = new(plan.AzureDevOpsBuildId, plan.Commit, plan.Variant, plan.Channel, plan.Version,
            rollbackAllowed, DateTimeOffset.UtcNow, "reading-current-links", null, []);
        await recordProgress(journal).ConfigureAwait(false);

        try
        {
            foreach (AkaChange change in plan.Changes)
            {
                ValidateChange(plan, change);
                using HttpResponseMessage response = await client.GetAsync($"{ApiRoot}/{change.ShortUrl["https://aka.ms/".Length..]}").ConfigureAwait(false);
                string? previousTarget;
                string operation;
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    previousTarget = null;
                    operation = "pending-create";
                }
                else if (response.StatusCode == HttpStatusCode.OK)
                {
                    using JsonDocument document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync().ConfigureAwait(false)).ConfigureAwait(false);
                    previousTarget = FindTargetUrl(document.RootElement)
                        ?? throw new InvalidDataException($"The aka.ms management API did not return a target for {change.ShortUrl}.");
                    int comparison = CompareTargetVersion(previousTarget, plan.Version, plan.Variant, change.Name);
                    if (comparison > 0 && !rollbackAllowed)
                    {
                        throw new InvalidOperationException(
                            $"Refusing to move {change.ShortUrl} from newer target {previousTarget} to {change.ProposedTarget}; set rollback=true to allow it.");
                    }

                    operation = previousTarget == change.ProposedTarget ? "already-current" : "pending-update";
                }
                else
                {
                    throw new HttpRequestException(
                        $"Failed to read current aka.ms target for {change.ShortUrl}: HTTP {(int)response.StatusCode}.",
                        null, response.StatusCode);
                }

                files.Add(new AkaMsUpdateFile(change.ShortUrl, previousTarget, change.ProposedTarget!, operation, null));
                journal = journal with { UpdatedAt = DateTimeOffset.UtcNow, Files = [.. files] };
                await recordProgress(journal).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or InvalidOperationException or JsonException or OperationCanceledException)
        {
            journal = journal with { UpdatedAt = DateTimeOffset.UtcNow, Status = "preflight-failed", Error = exception.Message, Files = [.. files] };
            await recordProgress(journal).ConfigureAwait(false);
            throw;
        }

        journal = journal with { UpdatedAt = DateTimeOffset.UtcNow, Status = "preflight-complete", Files = [.. files] };
        await recordProgress(journal).ConfigureAwait(false);

        for (int index = 0; index < files.Count; index++)
        {
            AkaMsUpdateFile file = files[index];
            if (file.OperationStatus is "already-current")
            {
                continue;
            }

            try
            {
                bool creating = file.OperationStatus == "pending-create";
                files[index] = file with { OperationStatus = creating ? "creating" : "updating" };
                journal = journal with { UpdatedAt = DateTimeOffset.UtcNow, Status = "updating", Files = [.. files] };
                await recordProgress(journal).ConfigureAwait(false);

                var link = new Dictionary<string, object?>
                {
                    ["shortUrl"] = file.ShortUrl["https://aka.ms/".Length..],
                    ["targetUrl"] = file.ProposedTarget,
                    ["owners"] = Owners,
                    ["lastModifiedBy"] = CreatedBy,
                    ["description"] = $"dotnetup {plan.Channel} release {plan.Version}",
                    ["groupOwner"] = GroupOwner,
                    ["isAllowParam"] = true
                };
                if (creating)
                {
                    link["createdBy"] = CreatedBy;
                    link["isVanity"] = true;
                }

                using HttpRequestMessage request = new(creating ? HttpMethod.Post : HttpMethod.Put, $"{ApiRoot}/bulk")
                {
                    Content = JsonContent.Create(new[] { link })
                };
                using HttpResponseMessage response = await client.SendAsync(request).ConfigureAwait(false);
                bool accepted = creating
                    ? response.StatusCode == HttpStatusCode.OK
                    : response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.NoContent;
                if (!accepted)
                {
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new HttpRequestException(
                        $"Failed to {(creating ? "create" : "update")} {file.ShortUrl}: HTTP {(int)response.StatusCode}. {body}",
                        null, response.StatusCode);
                }

                files[index] = file with { OperationStatus = creating ? "created" : "updated" };
                journal = journal with { UpdatedAt = DateTimeOffset.UtcNow, Files = [.. files] };
                await recordProgress(journal).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException)
            {
                files[index] = file with { OperationStatus = "failed", Error = exception.Message };
                journal = journal with { UpdatedAt = DateTimeOffset.UtcNow, Status = "update-failed", Error = exception.Message, Files = [.. files] };
                await recordProgress(journal).ConfigureAwait(false);
                throw;
            }
        }

        journal = journal with { UpdatedAt = DateTimeOffset.UtcNow, Status = "completed", Files = [.. files] };
        await recordProgress(journal).ConfigureAwait(false);
        return journal;
    }

    internal static int CompareTargetVersion(string targetUrl, string proposedVersion, string variant, string fileName)
    {
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? target) ||
            target.Scheme != Uri.UriSchemeHttps ||
            target.Query.Length != 0 ||
            target.Fragment.Length != 0 ||
            target.Host.Length == 0 ||
            !TryGetVersionAndFile(target.AbsolutePath, out string? targetVersion, out string? targetFile) ||
            targetFile != fileName)
        {
            throw new InvalidDataException($"Cannot establish the current dotnetup release version from aka.ms target: {targetUrl}");
        }

        return AkaLinkPlanning.CompareTargetVersion(targetUrl, proposedVersion, variant, fileName)
            ?? throw new InvalidDataException($"Cannot compare the current aka.ms target version '{targetVersion}' with the selected {variant} release.");
    }

    private static void ValidateChange(AkaChangePlan plan, AkaChange change)
    {
        bool validTarget = Uri.TryCreate(change.ProposedTarget, UriKind.Absolute, out Uri? target);
        if (change.ProposedTarget is null ||
            change.ShortUrl != AkaLinkPlanning.GetShortUrl(plan.Channel, change.Name) ||
            !validTarget ||
            target!.Scheme != Uri.UriSchemeHttps ||
            target.Host != "builds.dotnet.microsoft.com" ||
            !target.IsDefaultPort ||
            target.UserInfo.Length != 0 ||
            !TryGetVersionAndFile(target.AbsolutePath, out string? version, out string? file) ||
            version != plan.Version ||
            file != change.Name ||
            target.Query.Length != 0 ||
            target.Fragment.Length != 0)
        {
            throw new InvalidDataException($"Invalid aka.ms update plan entry: {change.ShortUrl}");
        }
    }

    private static string? FindTargetUrl(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name.Equals("targetUrl", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                {
                    return property.Value.GetString();
                }

                string? nested = FindTargetUrl(property.Value);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement value in element.EnumerateArray())
            {
                string? nested = FindTargetUrl(value);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static bool TryGetVersionAndFile(string path, out string? version, out string? file)
    {
        string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int index = Array.LastIndexOf(segments, "dotnetup");
        if (index >= 0 && index + 2 == segments.Length - 1)
        {
            version = segments[index + 1];
            file = segments[index + 2];
            return true;
        }

        version = null;
        file = null;
        return false;
    }
}
