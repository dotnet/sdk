// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Bootstrapper;

namespace Microsoft.DotNet.Tools.Dotnetup.Tests;

[TestClass]
public class ProgressDescriptionTests
{
    private sealed class PlainProgressTask(string description) : IProgressTask, IProgressTaskDisplay
    {
        private readonly string _baseDescription = description;
        public string Description { get; private set; } = description;
        public string? Detail { get; private set; }
        public bool WantsIntermediateProgress => true;

        public void Report(double value, double? maxValue = null, string? detail = null) => Detail = detail;

        public void Complete(string description, string? detail = null)
        {
            Description = description;
            Detail = detail;
        }

        public void SetDisplayDescription(string? description, string? detail, bool isMarkup)
        {
            Description = description ?? _baseDescription;
            Detail = detail;
        }
    }

    [TestMethod]
    public void ShimmerProgressTask_StopShimmerPreservesCompletedDescription()
    {
        string description = $"{ProgressFormatting.ActionInstalling} SDK 11.0.100";
        var inner = new PlainProgressTask(description);
        using var shimmer = new ShimmerProgressTask(inner, description);
        Thread.Sleep(150);

        shimmer.Report(100);
        shimmer.Complete("Installed SDK 11.0.100");

        inner.Description.Should().Be("Installed SDK 11.0.100");
    }

    [TestMethod]
    public void ShimmerProgressTask_DoesNotShimmerDownloads()
    {
        const string description = "Downloading SDK 11.0.100";
        var inner = new PlainProgressTask(description);
        using var shimmer = new ShimmerProgressTask(inner, description);
        Thread.Sleep(150);
        inner.Description.Should().Be(description);
    }

    [TestMethod]
    public void ExtractorProgressTracker_CompletesWithInstalledDescription()
    {
        var recorder = new RecordingProgressReporter();
        var tracker = new ExtractorProgressTracker(recorder, InstallComponent.SDK, "11.0.100-preview.3.26170.106");
        var task = tracker.BeginExtraction();

        task.Report(50);
        tracker.CompleteExtraction(task);

        recorder.Task!.CompletedDescription.Should().Contain(ProgressFormatting.ActionInstalled)
            .And.Contain("11.0.100-preview.3");
    }

    private sealed class RecordingProgressReporter : IProgressReporter
    {
        public RecordingTask? Task { get; private set; }
        public void Dispose() { }
        public IProgressTask AddTask(string description, double maxValue) => Task = new RecordingTask();
    }

    private sealed class RecordingTask : IProgressTask
    {
        public string CompletedDescription { get; private set; } = string.Empty;
        public bool WantsIntermediateProgress => true;
        public void Report(double value, double? maxValue = null, string? detail = null) { }
        public void Complete(string description, string? detail = null) => CompletedDescription = description;
    }
}
