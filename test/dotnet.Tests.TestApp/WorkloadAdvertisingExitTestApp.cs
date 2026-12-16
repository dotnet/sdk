// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.Commands.Workload.Install;

namespace Microsoft.DotNet.Cli.TestApp;

internal static class WorkloadAdvertisingExitTestApp
{
    internal static int Run(string downloadClosedMarker)
    {
        _ = WorkloadManifestUpdater.UpdateAdvertisingManifestsInTemporaryDirectoryAsync(
            async (scratchDirectory, cancellationToken) =>
            {
                using (File.Create(Path.Combine(scratchDirectory, "download.nupkg")))
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }

                File.WriteAllText(downloadClosedMarker, scratchDirectory);
                cancellationToken.ThrowIfCancellationRequested();
            },
            CancellationToken.None);

        // The update delegate has opened the file synchronously; normal process exit is
        // the only thing that can cancel its pending download.
        return 0;
    }
}
