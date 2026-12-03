// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Dotnet.Installation.Internal;
using Spectre.Console;

namespace Microsoft.DotNet.Tools.Bootstrapper.Commands.Self;

/// <summary>Reports a self-update download using the shared installation progress targets.</summary>
internal static class SelfUpdateDownloadProgress
{
    public static void Run(IProgressTarget target, Action<IProgress<DownloadProgress>> download)
    {
        using var reporter = new LazyProgressReporter(target);
        var description = Strings.SelfUpdateDownloading;
        var task = reporter.AddTask(description, 100);
        download(new DownloadProgressReporter(task));
        task.Complete(Strings.SelfUpdateDownloaded);
    }
}