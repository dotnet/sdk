// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Bootstrapper;
using Spectre.Console;

namespace Microsoft.DotNet.Tools.Dotnetup.Tests;

[TestClass]
public class ProgressDescriptionTests
{
    public TestContext TestContext { get; set; } = null!;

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

        public void SetDisplayAction(string? action, string? detail, bool isMarkup)
        {
            Description = action ?? _baseDescription;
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
    public void SpectreProgressTaskDescription_ReportPreservesShimmerAndCompleteEscapesLabel()
    {
        var description = new SpectreProgressTaskDescription("Installing SDK [preview]");
        description.SetDisplayAction("[white bold]Installing[/]", null, isMarkup: true);

        description.Report("10 MB / 20 MB");
        description.Render(new(24, 0, 0, 13))
            .Should().Be("[white bold]Installing[/] SDK [[preview]] 10 MB / 20 MB");

        description.SetDisplayAction(null, null, isMarkup: false);
        description.Complete("Installed SDK [preview]", null);
        description.Render(new(23, 0, 0, 0)).Should().Be("Installed SDK [[preview]]");
    }

    [TestMethod]
    public void SpectreProgressTaskDescription_AlignsFieldsAndChangingDetails()
    {
        var sdk = new SpectreProgressTaskDescription(
            new ProgressDescription("Downloaded", ".NET SDK", "11.0.100-preview.3.26170.106"));
        var runtime = new SpectreProgressTaskDescription(
            new ProgressDescription("Downloading", "windowsdesktop (runtime)", "9.0.1"));

        sdk.Report("275.0 MB / 275.0 MB");
        runtime.Report("9.0 MB / 100.0 MB");
        SpectreProgressTaskWidths widths = MaxWidths(sdk, runtime);

        string sdkRendered = sdk.Render(widths);
        string runtimeRendered = runtime.Render(widths);
        sdkRendered.IndexOf(".NET SDK", StringComparison.Ordinal)
            .Should().Be(runtimeRendered.IndexOf("windowsdesktop (runtime)", StringComparison.Ordinal));
        sdkRendered.IndexOf("11.0.100-preview", StringComparison.Ordinal)
            .Should().Be(runtimeRendered.IndexOf("9.0.1", StringComparison.Ordinal));
        sdkRendered.IndexOf("275.0 MB", StringComparison.Ordinal)
            .Should().Be(runtimeRendered.IndexOf("9.0 MB", StringComparison.Ordinal));
        runtimeRendered.Should().EndWith("9.0 MB / 100.0 MB  ");

        runtime.Report("100.0 MB / 100.0 MB");
        widths = MaxWidths(sdk, runtime);
        runtime.Render(widths).Should().EndWith("100.0 MB / 100.0 MB");
    }

    [TestMethod]
    public void SpectreProgressTaskDescription_AlignsCompletedRows()
    {
        var downloaded = new SpectreProgressTaskDescription(
            new ProgressDescription("Downloaded", ".NET SDK", "11.0.100"));
        var installed = new SpectreProgressTaskDescription(
            new ProgressDescription("Installing", "dotnet (runtime)", "9.0.1"));

        downloaded.Report("275.0 MB / 275.0 MB");
        installed.Complete(new ProgressDescription("Installed", "dotnet (runtime)", "9.0.1"), detail: null);
        SpectreProgressTaskWidths widths = MaxWidths(downloaded, installed);

        string downloadedRendered = downloaded.Render(widths);
        string installedRendered = installed.Render(widths);
        downloadedRendered.IndexOf("11.0.100", StringComparison.Ordinal)
            .Should().Be(installedRendered.IndexOf("9.0.1", StringComparison.Ordinal));
        installedRendered.Length.Should().Be(downloadedRendered.Length);
        installedRendered.Should().EndWith(new string(' ', 20));
    }

    [TestMethod]
    public void SpectreProgressTaskDescription_SingleTaskDoesNotAddPadding()
    {
        var description = new SpectreProgressTaskDescription(
            new ProgressDescription("Downloading", ".NET SDK", "11.0.100-preview.3"));
        description.Report("1.0 MB / 1.0 MB");

        description.Render(description.Widths)
            .Should().Be("Downloading .NET SDK 11.0.100-preview.3 1.0 MB / 1.0 MB");
    }

    [TestMethod]
    public void ShimmerProgressTask_PreservesMultiWordStructuredAction()
    {
        const string action = "Wird installiert";
        var fields = new ProgressDescription(action, ".NET SDK", "11.0.100");
        var inner = new PlainProgressTask(fields.ToString());
        using var shimmer = new ShimmerProgressTask(inner, fields.ToString(), action);

        SpinWait.SpinUntil(
            () => inner.Description.Contains("[", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5)).Should().BeTrue();

        Markup.Remove(inner.Description).Should().Be(action);
    }

    [TestMethod]
    public async Task ShimmerProgressTask_CompleteWaitsForActiveTick()
    {
        const string description = "Installing SDK 11.0.100";
        using var inner = new BlockingProgressTask(description);
        using var shimmer = new ShimmerProgressTask(inner, description);

        inner.TickStarted.Wait(TimeSpan.FromSeconds(5), TestContext.CancellationToken).Should().BeTrue();

        Task releaseTick = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.CancellationToken).ConfigureAwait(false);
            inner.AllowTickToFinish.Set();
        }, TestContext.CancellationToken);

        try
        {
            shimmer.Complete("Installed SDK 11.0.100");
            inner.TickFinished.Wait(TimeSpan.FromSeconds(5), TestContext.CancellationToken).Should().BeTrue();
            await releaseTick.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken).ConfigureAwait(false);
        }
        finally
        {
            inner.AllowTickToFinish.Set();
        }

        inner.Description.Should().Be("Installed SDK 11.0.100");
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

    private static SpectreProgressTaskWidths MaxWidths(params SpectreProgressTaskDescription[] descriptions) =>
        new(
            descriptions.Max(description => description.Widths.Action),
            descriptions.Max(description => description.Widths.Component),
            descriptions.Max(description => description.Widths.Version),
            descriptions.Max(description => description.Widths.Detail));

    private sealed class BlockingProgressTask(string description) : IProgressTask, IProgressTaskDisplay, IDisposable
    {
        public ManualResetEventSlim TickStarted { get; } = new();
        public ManualResetEventSlim TickFinished { get; } = new();
        public ManualResetEventSlim AllowTickToFinish { get; } = new();
        public string Description { get; private set; } = description;
        public bool WantsIntermediateProgress => true;

        public void Report(double value, double? maxValue = null, string? detail = null) { }

        public void Complete(string description, string? detail = null) => Description = description;

        public void SetDisplayAction(string? action, string? detail, bool isMarkup)
        {
            if (action is not null)
            {
                TickStarted.Set();
                AllowTickToFinish.Wait();
                Description = action;
                TickFinished.Set();
            }
        }

        public void Dispose()
        {
            TickStarted.Dispose();
            TickFinished.Dispose();
            AllowTickToFinish.Dispose();
        }

    }
}
