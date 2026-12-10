// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Dotnet.Installation.Internal;

public class DownloadProgressReporter : IProgress<DownloadProgress>
{
    private readonly IProgressTask _task;
    private long? _totalBytes;

    public DownloadProgressReporter(IProgressTask task) => _task = task;

    public void Report(DownloadProgress value)
    {
        if (value.TotalBytes.HasValue)
        {
            _totalBytes = value.TotalBytes;
        }
        long total = _totalBytes ?? 0;
        string detail = $"{ProgressFormatting.FormatMB(value.BytesDownloaded)} / {ProgressFormatting.FormatMB(total)}";
        if (total > 0)
        {
            _task.Report(value.BytesDownloaded, total, detail);
        }
        else
        {
            _task.Report(0, detail: detail);
        }
    }
}
