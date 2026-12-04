// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Dotnet.Installation;
using Spectre.Console;

namespace Microsoft.DotNet.Tools.Bootstrapper;

internal interface IProgressTaskDisplay
{
    void SetDisplayDescription(string? description, string? detail, bool isMarkup);
}

internal sealed class ShimmerProgressTask : IProgressTask, IDisposable
{
    private readonly IProgressTask _inner;
    private readonly IProgressTaskDisplay? _display;
    private readonly string? _shimmerWord;
    private readonly string? _restEscaped;
    private readonly Timer? _shimmerTimer;
    private readonly object _shimmerLock = new();
    private string? _detail;
    private double _maxValue = 100;
    private int _shimmerTick;
    private bool _shimmerStopped;

    public ShimmerProgressTask(IProgressTask inner, string description)
    {
        _inner = inner;
        _display = inner as IProgressTaskDisplay;

        string installing = ProgressFormatting.ActionInstalling;
        int spaceIndex = description.IndexOf(' ', StringComparison.Ordinal);
        if (_display is not null && spaceIndex > 0 && description.StartsWith(installing, StringComparison.Ordinal))
        {
            _shimmerWord = description[..spaceIndex];
            _restEscaped = description[spaceIndex..].EscapeMarkup();
            _shimmerTimer = new Timer(OnShimmerTick, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(80));
        }
    }

    private void OnShimmerTick(object? state)
    {
        lock (_shimmerLock)
        {
            if (_shimmerStopped)
            {
                return;
            }

            int tick = ++_shimmerTick;
            int wordLen = _shimmerWord!.Length;
            int center = (tick % (wordLen + 6)) - 3;
            var sb = new StringBuilder();
            for (int i = 0; i < wordLen; i++)
            {
                int distance = Math.Abs(i - center);
                string ch = _shimmerWord[i].ToString().EscapeMarkup();
                sb.Append(distance switch
                {
                    0 => $"[white bold]{ch}[/]",
                    1 => $"[grey85]{ch}[/]",
                    _ => $"[grey]{ch}[/]",
                });
            }

            sb.Append(_restEscaped);
            _display!.SetDisplayDescription(sb.ToString(), _detail, isMarkup: true);
        }
    }

    private void StopShimmer()
    {
        lock (_shimmerLock)
        {
            if (_shimmerStopped)
            {
                return;
            }

            _shimmerStopped = true;
            _shimmerTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _shimmerTimer?.Dispose();
            _display?.SetDisplayDescription(null, _detail, isMarkup: false);
        }
    }

    public bool WantsIntermediateProgress => _inner.WantsIntermediateProgress;

    public void Report(double value, double? maxValue = null, string? detail = null)
    {
        _maxValue = maxValue ?? _maxValue;
        lock (_shimmerLock)
        {
            _detail = detail;
        }
        _inner.Report(value, maxValue, detail);
        if (value >= _maxValue)
        {
            StopShimmer();
        }
    }

    public void Complete(string description, string? detail = null)
    {
        StopShimmer();
        _inner.Complete(description, detail);
    }

    public void Dispose() => StopShimmer();
}
