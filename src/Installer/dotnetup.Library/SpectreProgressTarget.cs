// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Dotnet.Installation;
using Spectre.Console;

namespace Microsoft.DotNet.Tools.Bootstrapper;

public class SpectreProgressTarget : IProgressTarget
{
    public IProgressReporter CreateProgressReporter() => new Reporter();

    private sealed class Reporter : IProgressReporter
    {
        private readonly TaskCompletionSource _overallTask = new();
        private readonly ProgressContext _progressContext;
        private readonly List<SpectreProgressTaskAdapter> _tasks = [];
        private readonly List<ShimmerProgressTask> _shimmerTasks = [];
        private readonly object _lock = new();

        public Reporter()
        {
            TaskCompletionSource<ProgressContext> tcs = new();
            var progress = AnsiConsole.Progress();
            var successAltStyle = Style.Parse(DotnetupTheme.Current.SuccessAlt);
            progress.Columns(
                new SpinnerColumn(Spinner.Known.Line) { Style = Style.Parse(DotnetupTheme.Current.Brand) },
                new TaskDescriptionColumn { Alignment = Justify.Left },
                new ProgressBarColumn
                {
                    CompletedStyle = Style.Parse(DotnetupTheme.Current.Brand),
                    FinishedStyle = successAltStyle,
                    RemainingStyle = new Style(Color.Grey),
                },
                new PercentageColumn { CompletedStyle = successAltStyle });

            _ = progress.StartAsync(async ctx =>
            {
                tcs.SetResult(ctx);
                await _overallTask.Task.ConfigureAwait(false);
            });
            _progressContext = tcs.Task.GetAwaiter().GetResult();
        }

        public IProgressTask AddTask(string description, double maxValue)
        {
            var progressTask = _progressContext.AddTask(description, maxValue: maxValue);
            var adapter = new SpectreProgressTaskAdapter(progressTask, this, description);
            var shimmer = new ShimmerProgressTask(adapter, description);
            lock (_lock)
            {
                _tasks.Add(adapter);
                _shimmerTasks.Add(shimmer);
                RenderDescriptions();
            }
            return shimmer;
        }

        public void Dispose()
        {
            foreach (var task in _shimmerTasks)
            {
                task.Dispose();
            }
            _overallTask.TrySetResult();
        }

        private void UpdateTask(SpectreProgressTaskAdapter task, string? displayDescription = null, string? detail = null, bool isMarkup = false)
        {
            lock (_lock)
            {
                task.SetPresentation(displayDescription, detail, isMarkup);
                RenderDescriptions();
            }
        }

        private void RenderDescriptions()
        {
            int width = _tasks.Max(task => task.Description.Length);
            foreach (var task in _tasks)
            {
                task.Render(width);
            }
        }

        private sealed class SpectreProgressTaskAdapter(
            Spectre.Console.ProgressTask task,
            Reporter reporter,
            string description) : IProgressTask, IProgressTaskDisplay
        {
            private string? _displayDescription;
            private string? _detail;
            private bool _isMarkup;

            public string Description { get; private set; } = description;
            public bool WantsIntermediateProgress => true;

            public void Report(double value, double? maxValue = null, string? detail = null)
            {
                if (maxValue is double maximum)
                {
                    task.MaxValue = maximum;
                }
                task.Value = value;
                reporter.UpdateTask(this, detail: detail);
            }

            public void Complete(string description, string? detail = null)
            {
                task.Value = task.MaxValue;
                Description = description;
                reporter.UpdateTask(this, detail: detail);
            }

            public void SetDisplayDescription(string? description, string? detail, bool isMarkup) =>
                reporter.UpdateTask(this, description, detail, isMarkup);

            public void SetPresentation(string? displayDescription, string? detail, bool isMarkup)
            {
                if (displayDescription is not null)
                {
                    _displayDescription = displayDescription;
                    _isMarkup = isMarkup;
                }
                else
                {
                    _displayDescription = null;
                }
                _detail = detail;
            }

            public void Render(int width)
            {
                string label = _displayDescription ?? Description;
                if (!_isMarkup)
                {
                    label = label.EscapeMarkup();
                }
                string padded = label + new string(' ', Math.Max(0, width - Description.Length));
                task.Description = string.IsNullOrEmpty(_detail)
                    ? padded
                    : $"{padded} {_detail.EscapeMarkup()}";
            }
        }
    }
}
