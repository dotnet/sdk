// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Dotnet.Installation;

public interface IProgressTarget
{
    IProgressReporter CreateProgressReporter();
}

public interface IProgressReporter : IDisposable
{
    /// <summary>Starts a task with a description that remains unchanged until completion.</summary>
    /// <param name="description">A plain-text label such as "Downloading .NET SDK 11.0.100". Do not include alignment padding or markup.</param>
    /// <param name="maxValue">The initial maximum progress value.</param>
    IProgressTask AddTask(string description, double maxValue);

    IProgressTask AddTask(ProgressDescription description, double maxValue) =>
        AddTask(description.ToString(), maxValue);
}

/// <summary>Reports progress independently of how a target renders it.</summary>
/// <remarks>
/// The description identifies the operation; detail supplies changing information such as
/// "25.0 MB / 100.0 MB" without changing that description. Targets own alignment and styling
/// and may combine the description and detail when displaying them.
/// </remarks>
public interface IProgressTask
{
    /// <summary>Whether the producer should report intermediate progress updates.</summary>
    bool WantsIntermediateProgress { get; }

    /// <summary>Reports the current in-progress value and optional user-facing detail.</summary>
    /// <param name="value">The current progress value. Reaching the maximum does not signal successful completion.</param>
    /// <param name="maxValue">A new maximum, or null to retain the current maximum.</param>
    /// <param name="detail">Plain-text detail for this update, without alignment padding or markup. Null clears any previous detail.</param>
    void Report(double value, double? maxValue = null, string? detail = null);

    /// <summary>Marks successful completion and supplies the final description and optional detail.</summary>
    /// <param name="description">The final plain-text label, such as "Downloaded .NET SDK 11.0.100", without alignment padding or markup.</param>
    /// <param name="detail">The final plain-text detail, or null for none. Previous progress detail is not retained.</param>
    void Complete(string description, string? detail = null);

    void Complete(ProgressDescription description, string? detail = null) =>
        Complete(description.ToString(), detail);
}

public class NullProgressTarget : IProgressTarget
{
    public IProgressReporter CreateProgressReporter() => new NullProgressReporter();

    private sealed class NullProgressReporter : IProgressReporter
    {
        public void Dispose() { }

        public IProgressTask AddTask(string description, double maxValue)
            => new NullProgressTask();
    }

    private sealed class NullProgressTask : IProgressTask
    {
        public bool WantsIntermediateProgress => false;
        public void Report(double value, double? maxValue = null, string? detail = null) { }
        public void Complete(string description, string? detail = null) { }
    }
}
