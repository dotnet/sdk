// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.DotNet.Dotnetup.Release;
using Microsoft.Identity.Client;

try
{
    // Prepare validates a selected official build and stages its existing signed bytes without publishing.
    if (args is ["prepare", var source, var channel, var buildId, var commit, var buildPath, var staging, var metadata, var rollback] &&
        int.TryParse(buildId, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0 &&
        bool.TryParse(rollback, out bool rollbackAllowed))
    {
        // The channel names the aka.ms links; the candidate variant selects which signed binaries are released.
        string variant = AkaLinkPlanning.GetCandidateVariant(channel);
        JsonElement build = await ReleaseFiles.ReadJsonAsync<JsonElement>(buildPath);
        ReleaseRecord release = await ReleasePreparation.CreateAsync(source, variant, id, commit, build);
        await ReleasePreparation.StageAsync(release, source, staging);

        // Retain the selected build's inventory and per-RID manifests as evidence for later steps.
        Directory.CreateDirectory(metadata);
        await ReleaseFiles.WriteJsonAsync(Path.Combine(metadata, "release.json"), release);

        foreach (SourceCandidate candidate in release.Candidates)
        {
            string directory = Path.Combine(metadata, "candidates", candidate.Rid);
            Directory.CreateDirectory(directory);
            File.Copy(Path.Combine(source, candidate.SourceManifest), Path.Combine(directory, "release.json"));
        }

        // Observe current aliases without following redirects or modifying them; proposed targets stay unresolved.
        using HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        AkaChangePlan plan = await AkaLinkPlanning.CreateAsync(release, channel, client);
        await ReleaseFiles.WriteJsonAsync(Path.Combine(metadata, "aka-ms-plan.json"), plan);

        // Fail before publishing when the selection would move users back to an older release without explicit intent.
        AkaLinkPlanning.EnsureIntentionalRollback(plan, rollbackAllowed);

        Console.WriteLine($"Selected {variant} dotnetup {release.Version} for the {channel} channel, build {id}, commit {release.Commit}.");
        Console.WriteLine($"Source: https://dev.azure.com/dnceng/internal/_build/results?buildId={id}");
        Console.WriteLine("Eligibility: successful, non-test, PME-signed build of pipeline 1544 on release/dnup.");

        long bytes = release.Files.Sum(file => new FileInfo(Path.Combine(staging, file.RelativePath)).Length);
        Console.WriteLine($"Staged {release.Files.Length} verified files, {bytes} bytes under {staging}. Aka.ms updates occur only in the separately opted-in update phase.");
    }
    else if (args is ["publish", var stagingDirectory, var publishMetadata])
    {
        // AzureCLI supplies a storage-scoped token for this process; the token is never written to metadata.
        string token = Environment.GetEnvironmentVariable("BLOB_ACCESS_TOKEN")
            ?? throw new InvalidOperationException("BLOB_ACCESS_TOKEN must contain an Azure Storage access token.");
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("BLOB_ACCESS_TOKEN must not be empty.");
        }

        ReleaseRecord release = await ReleaseFiles.ReadJsonAsync<ReleaseRecord>(Path.Combine(publishMetadata, "release.json"));
        using HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(300) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Persist publication progress so failures can be investigated and the same build safely retried.
        await BlobPublishing.PublishAsync(release, stagingDirectory, client,
            publication => ReleaseFiles.WriteJsonAsync(Path.Combine(publishMetadata, "blob-publication.json"), publication));

        Console.WriteLine("All blob uploads verified against the signed build. Public download verification is still required.");
    }
    else if (args is ["verify", var metadataDirectory, var detailsPath, var downloads])
    {
        ReleaseRecord release = await ReleaseFiles.ReadJsonAsync<ReleaseRecord>(Path.Combine(metadataDirectory, "release.json"));
        BlobPublication details = await ReleaseFiles.ReadJsonAsync<BlobPublication>(detailsPath);

        // A separate unauthenticated client proves the exact CDN URLs work for public acquisition.
        using HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(300) };
        CdnRelease cdn = await CdnVerification.VerifyAsync(release, details, downloads, client);
        await ReleaseFiles.WriteJsonAsync(Path.Combine(metadataDirectory, "cdn-release.json"), cdn);

        // Bind alias plans only after every public download matches; recording targets does not enable writes.
        AkaChangePlan plan = await ReleaseFiles.ReadJsonAsync<AkaChangePlan>(Path.Combine(metadataDirectory, "aka-ms-plan.json"));
        await ReleaseFiles.WriteJsonAsync(Path.Combine(metadataDirectory, "aka-ms-plan.json"), AkaLinkPlanning.WithVerifiedTargets(plan, cdn));

        Console.WriteLine("All CDN downloads verified. Aka.ms proposed targets recorded; no links were changed.");
    }
    else if (args is ["update-aka-ms", var akaMetadataDirectory, var rollbackText] &&
        bool.TryParse(rollbackText, out bool updateRollbackAllowed))
    {
        string clientId = Environment.GetEnvironmentVariable("AKAMS_APP_ID")
            ?? throw new InvalidOperationException("AKAMS_APP_ID must contain the aka.ms application ID.");
        string certificatePath = Environment.GetEnvironmentVariable("AKAMS_CERTIFICATE_PATH")
            ?? throw new InvalidOperationException("AKAMS_CERTIFICATE_PATH must contain the base64 PFX path.");
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(certificatePath))
        {
            throw new InvalidOperationException("The aka.ms application ID and certificate path must not be empty.");
        }

        try
        {
            byte[] certificateBytes = Convert.FromBase64String(await File.ReadAllTextAsync(certificatePath));
            using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(
                certificateBytes, password: null, keyStorageFlags: X509KeyStorageFlags.EphemeralKeySet);
            IConfidentialClientApplication application = ConfidentialClientApplicationBuilder
                .Create(clientId)
                .WithCertificate(certificate, sendX5C: true)
                .WithAuthority("https://login.microsoftonline.com/72f988bf-86f1-41af-91ab-2d7cd011db47")
                .Build();
            AuthenticationResult token = await application.AcquireTokenForClient(
                ["https://msazurecloud.onmicrosoft.com/RedirectionMgmtApi-Prod/.default"]).ExecuteAsync();

            AkaChangePlan plan = await ReleaseFiles.ReadJsonAsync<AkaChangePlan>(Path.Combine(akaMetadataDirectory, "aka-ms-plan.json"));
            CdnRelease cdn = await ReleaseFiles.ReadJsonAsync<CdnRelease>(Path.Combine(akaMetadataDirectory, "cdn-release.json"));
            using HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            AkaMsUpdateJournal journal = await AkaMsLinkUpdater.UpdateAsync(plan, cdn, client, updateRollbackAllowed,
                update => ReleaseFiles.WriteJsonAsync(Path.Combine(akaMetadataDirectory, "aka-ms-update.json"), update));
            Console.WriteLine($"Updated {journal.Channel} aka.ms links for {journal.Variant} {journal.Version}; rollback allowed: {journal.RollbackAllowed}.");
            foreach (AkaMsUpdateFile file in journal.Files)
            {
                Console.WriteLine($"{file.ShortUrl} -> {file.ProposedTarget} ({file.OperationStatus}; previous: {file.PreviousTarget ?? "none"})");
            }
        }
        finally
        {
            if (File.Exists(certificatePath))
            {
                File.Delete(certificatePath);
            }
        }
    }
    else
    {
        Console.Error.WriteLine("Usage: dotnetup-release prepare <candidates> <preview|daily|testing> <build-id> <commit> <source-build.json> <staging> <metadata> <rollback:true|false>");
        Console.Error.WriteLine("       dotnetup-release publish <staging> <metadata> (requires BLOB_ACCESS_TOKEN)");
        Console.Error.WriteLine("       dotnetup-release verify <metadata> <blob-publication.json> <downloads>");
        Console.Error.WriteLine("       dotnetup-release update-aka-ms <metadata> <rollback:true|false> (requires AKAMS_APP_ID and AKAMS_CERTIFICATE_PATH)");
        return 1;
    }

    return 0;
}
catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or KeyNotFoundException or
    JsonException or InvalidOperationException or HttpRequestException or OperationCanceledException or
    System.Security.Cryptography.CryptographicException or FormatException or MsalException)
{
    Console.Error.WriteLine($"Release failed: {exception.Message}");
    return 1;
}
