// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Tools.Bootstrapper;

/// <summary>
/// Tracks when each progress task starts, crosses a percentage step, and finishes, for outputs that can
/// only append (logs, pipes, event streams) rather than redraw.
/// </summary>
public abstract class AppendOnlyProgressTarget(int progressStepPercent, ProgressTaskIds? taskIds = null) : IProgressTarget
{
    private readonly object _outputLock = new();

    public IProgressReporter CreateProgressReporter() => new Reporter(this);

    private int ProgressStepPercent { get; } = progressStepPercent;

    private ProgressTaskIds TaskIds { get; } = taskIds ?? new ProgressTaskIds();

    /// <summary>Writes that a task started.</summary>
    protected abstract void WriteStarted(int taskId, string description);

    /// <summary>Writes that a task crossed a step, including optional details such as byte counts.</summary>
    protected abstract void WriteStep(int taskId, string description, string? detail, int percent);

    /// <summary>Writes that a task finished with its finished description.</summary>
    protected abstract void WriteFinished(int taskId, string description, string? detail);

    private sealed class Reporter(AppendOnlyProgressTarget target) : IProgressReporter
    {
        public IProgressTask AddTask(string description, double maxValue)
        {
            lock (target._outputLock)
            {
                var task = new ProgressTaskImpl(target, target.TaskIds.Next(), description, maxValue);
                target.WriteStarted(task.Id, description);
                return task;
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class ProgressTaskImpl(AppendOnlyProgressTarget target, int id, string description, double maxValue) : IProgressTask
    {
        private readonly object _outputLock = target._outputLock;
        private int _lastReportedPercent;
        private double _maxValue = maxValue;
        private double _value;
        private bool _completed;
        private string? _detail;

        public int Id => id;

        public bool WantsIntermediateProgress => target.ProgressStepPercent > 0;

        public void Report(double value, double? maxValue = null, string? detail = null)
        {
            lock (_outputLock)
            {
                if (_completed)
                {
                    return;
                }

                _value = value;
                _maxValue = maxValue ?? _maxValue;
                _detail = detail;
                ReportStepIfCrossed();
            }
        }

        public void Complete(string description, string? detail = null)
        {
            lock (_outputLock)
            {
                if (!_completed)
                {
                    _completed = true;
                    target.WriteFinished(id, description, detail);
                }
            }
        }

        private void ReportStepIfCrossed()
        {
            int step = target.ProgressStepPercent;
            if (step <= 0 || _maxValue <= 0)
            {
                return;
            }

            int rawPercent = (int)(_value / _maxValue * 100);
            if (rawPercent >= 100)
            {
                return;
            }

            int percent = rawPercent / step * step;
            if (percent <= _lastReportedPercent)
            {
                return;
            }

            _lastReportedPercent = percent;
            target.WriteStep(id, description, _detail, percent);
        }
    }
}
