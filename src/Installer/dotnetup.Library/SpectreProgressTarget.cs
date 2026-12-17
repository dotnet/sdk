// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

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
            => AddTask(description, new SpectreProgressTaskDescription(description), maxValue, action: null);

        public IProgressTask AddTask(ProgressDescription description, double maxValue)
            => AddTask(
                description.ToString(),
                new SpectreProgressTaskDescription(description),
                maxValue,
                description.Action == ProgressFormatting.ActionInstalling ? description.Action : null);

        private ShimmerProgressTask AddTask(
            string description,
            SpectreProgressTaskDescription taskDescription,
            double maxValue,
            string? action)
        {
            var progressTask = _progressContext.AddTask(description, maxValue: maxValue);
            var adapter = new SpectreProgressTaskAdapter(progressTask, this, taskDescription);
            var shimmer = new ShimmerProgressTask(adapter, description, action);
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

        private void UpdateTask(Action update)
        {
            lock (_lock)
            {
                update();
                RenderDescriptions();
            }
        }

        private void RenderDescriptions()
        {
            var width = new SpectreProgressTaskWidths(
                _tasks.Max(task => task.Widths.Action),
                _tasks.Max(task => task.Widths.Component),
                _tasks.Max(task => task.Widths.Version),
                _tasks.Max(task => task.Widths.Detail));
            foreach (var task in _tasks)
            {
                task.Render(width);
            }
        }

        private sealed class SpectreProgressTaskAdapter(
            Spectre.Console.ProgressTask task,
            Reporter reporter,
            SpectreProgressTaskDescription description) : IProgressTask, IProgressTaskDisplay
        {
            private readonly SpectreProgressTaskDescription _description = description;

            public string Description => _description.Description;
            public SpectreProgressTaskWidths Widths => _description.Widths;
            public bool WantsIntermediateProgress => true;

            public void Report(double value, double? maxValue = null, string? detail = null)
            {
                if (maxValue is double maximum)
                {
                    task.MaxValue = maximum;
                }
                task.Value = value;
                reporter.UpdateTask(() => _description.Report(detail));
            }

            public void Complete(string description, string? detail = null)
            {
                task.Value = task.MaxValue;
                reporter.UpdateTask(() => _description.Complete(description, detail));
            }

            public void Complete(ProgressDescription description, string? detail = null)
            {
                task.Value = task.MaxValue;
                reporter.UpdateTask(() => _description.Complete(description, detail));
            }

            // This controls the temporary shimmer override. Report only changes detail; Complete changes
            // the underlying Description, after ShimmerProgressTask clears the override.
            public void SetDisplayAction(string? action, string? detail, bool isMarkup) =>
                reporter.UpdateTask(() => _description.SetDisplayAction(action, detail, isMarkup));

            public void Render(SpectreProgressTaskWidths widths) => task.Description = _description.Render(widths);
        }
    }
}
