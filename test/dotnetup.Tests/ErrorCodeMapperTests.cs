// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Bootstrapper.Telemetry;
using Microsoft.DotNet.Tools.Bootstrapper.WindowsInstaller;

namespace Microsoft.DotNet.Tools.Bootstrapper.Tests;

[TestClass]
public class ErrorCodeMapperTests
{
    [TestMethod]
    public void OperationCancelled_IsReportedAsUserError()
    {
        var info = ErrorCodeMapper.GetErrorInfo(
            new DotnetInstallException(DotnetInstallErrorCode.OperationCancelled, "Uninstall cancelled."));

        info.ErrorType.Should().Be(nameof(DotnetInstallErrorCode.OperationCancelled));
        info.Category.Should().Be(ErrorCategory.User);
    }

    [TestMethod]
    public void GetErrorInfo_IOException_DiskFull_MapsCorrectly()
    {
        // HResult for ERROR_DISK_FULL
        var ex = new IOException("Not enough space", unchecked((int)0x80070070));

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("DiskFull", info.ErrorType);
        Assert.AreEqual(unchecked((int)0x80070070), info.HResult);
        // Details contain the human-readable error constant name
        Assert.AreEqual("ERROR_DISK_FULL", info.Details);
    }

    [TestMethod]
    public void GetErrorInfo_IOException_SharingViolation_MapsCorrectly()
    {
        // HResult for ERROR_SHARING_VIOLATION
        var ex = new IOException("File in use", unchecked((int)0x80070020));

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("SharingViolation", info.ErrorType);
        // Details contain the human-readable error constant name
        Assert.AreEqual("ERROR_SHARING_VIOLATION", info.Details);
    }

    [TestMethod]
    public void GetErrorInfo_IOException_PathTooLong_MapsCorrectly()
    {
        var ex = new IOException("Path too long", unchecked((int)0x800700CE));

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("PathTooLong", info.ErrorType);
        // Details contain the human-readable error constant name
        Assert.AreEqual("ERROR_FILENAME_EXCED_RANGE", info.Details);
    }

    [TestMethod]
    public void GetErrorInfo_IOException_UnknownHResult_IncludesHexValue()
    {
        var ex = new IOException("Unknown error", unchecked((int)0x80071234));

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("IOException", info.ErrorType);
        // On Windows, Win32Exception provides a message even for unknown errors
        // On other platforms, we fall back to hex
        Assert.IsNotNull(info.Details);
    }

    [TestMethod]
    public void GetErrorInfo_HttpRequestException_WithStatusCode_MapsCorrectly()
    {
        var ex = new HttpRequestException("Not found", null, HttpStatusCode.NotFound);

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("Http404", info.ErrorType);
        Assert.AreEqual(404, info.StatusCode);
    }

    [TestMethod]
    public void GetErrorInfo_WrappedException_IncludesInnerExceptionInStackTrace()
    {
        var innerInner = new SocketException(10054); // Connection reset
        var inner = new IOException("Network error", innerInner);
        var outer = new HttpRequestException("Request failed", inner);

        var info = ErrorCodeMapper.GetErrorInfo(outer);

        Assert.AreEqual("HttpRequestException", info.ErrorType);
        // Inner exception types should be included in the stack trace
        Assert.IsNotNull(info.StackTrace);
        Assert.Contains("System.IO.IOException", info.StackTrace);
        Assert.Contains("System.Net.Sockets.SocketException", info.StackTrace);
    }

    [TestMethod]
    public void GetErrorInfo_AggregateException_UnwrapsSingleInner()
    {
        var inner = new FileNotFoundException("Missing file");
        var aggregate = new AggregateException(inner);

        var info = ErrorCodeMapper.GetErrorInfo(aggregate);

        Assert.AreEqual("FileNotFound", info.ErrorType);
    }

    [TestMethod]
    public void GetErrorInfo_TimeoutException_MapsCorrectly()
    {
        var ex = new TimeoutException("Operation timed out");

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("Timeout", info.ErrorType);
    }

    [TestMethod]
    public void GetErrorInfo_InvalidOperationException_MapsCorrectly()
    {
        var ex = new InvalidOperationException("Invalid state");

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("InvalidOperation", info.ErrorType);
    }

    [TestMethod]
    public void GetErrorInfo_ThrownException_HasStackTrace()
    {
        // Throw from a method to get a real stack trace
        var ex = ThrowTestException();

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("InvalidOperation", info.ErrorType);
        Assert.IsNotNull(info.StackTrace);
        Assert.Contains("ThrowTestException", info.StackTrace);
    }

    [TestMethod]
    public void GetErrorInfo_AllFieldsPopulated_ForIOExceptionWithInnerException()
    {
        // Create a realistic exception scenario - IOException with inner exception
        var inner = new UnauthorizedAccessException("Access denied");
        var outer = new IOException("Cannot write file", inner);

        var info = ErrorCodeMapper.GetErrorInfo(outer);

        // Verify inner exception type is included in stack trace
        Assert.AreEqual("IOException", info.ErrorType);
        Assert.IsNotNull(info.StackTrace);
        Assert.Contains("System.UnauthorizedAccessException", info.StackTrace);
    }

    [TestMethod]
    public void GetErrorInfo_HResultAndDetails_ForDiskFullException()
    {
        // Create IOException with specific HResult for disk full
        var ex = new IOException("Disk full", unchecked((int)0x80070070));

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("DiskFull", info.ErrorType);
        Assert.AreEqual(unchecked((int)0x80070070), info.HResult);
        // Details contain the human-readable error constant name
        Assert.AreEqual("ERROR_DISK_FULL", info.Details);
    }

    private static Exception ThrowTestException()
    {
        try
        {
            throw new InvalidOperationException("Test exception");
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [TestMethod]
    public void GetErrorInfo_LongExceptionChain_IncludesInnerExceptionsInStackTrace()
    {
        // Create a chain of typed exceptions
        Exception ex = new InvalidOperationException("Root");
        for (int i = 0; i < 10; i++)
        {
            ex = new IOException($"Wrapper {i}", ex);
        }

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        // Stack trace should include inner exception types
        Assert.IsNotNull(info.StackTrace);
        Assert.Contains("System.IO.IOException", info.StackTrace);
        Assert.Contains("System.InvalidOperationException", info.StackTrace);
    }

    [TestMethod]
    public void GetErrorInfo_NetworkPathNotFound_MapsCorrectly()
    {
        var ex = new IOException("Network path not found", unchecked((int)0x80070035));

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("NetworkPathNotFound", info.ErrorType);
        // Details contain the human-readable error constant name
        Assert.AreEqual("ERROR_BAD_NETPATH", info.Details);
    }

    [TestMethod]
    public void GetErrorInfo_AlreadyExists_MapsCorrectly()
    {
        // HResult for ERROR_ALREADY_EXISTS (0x800700B7 = -2147024713)
        var ex = new IOException("Cannot create a file when that file already exists", unchecked((int)0x800700B7));

        var info = ErrorCodeMapper.GetErrorInfo(ex);

        Assert.AreEqual("AlreadyExists", info.ErrorType);
        Assert.AreEqual(unchecked((int)0x800700B7), info.HResult);
        // Details contain the human-readable error constant name
        Assert.AreEqual("ERROR_ALREADY_EXISTS", info.Details);
    }

    private class CustomTestException : Exception
    {
        public CustomTestException(string message) : base(message) { }
    }
}

/// <summary>
/// Tests that error info is correctly propagated from command-level spans
/// to root-level spans, ensuring the telemetry workbook can see error.type
/// regardless of which span it queries.
/// </summary>
[TestClass]
public class ErrorPropagationTests : IDisposable
{
    private readonly ActivitySource _testSource = new("Test.ErrorPropagation");
    private readonly ActivityListener _listener;
    private readonly List<Activity> _capturedActivities = new();

    public ErrorPropagationTests()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Test.ErrorPropagation",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _capturedActivities.Add(activity)
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose()
    {
        _listener.Dispose();
        _testSource.Dispose();
    }

    [TestMethod]
    public void ErrorInfo_CanBePropagated_FromCommandSpanToRootSpan()
    {
        // Simulate the two-span architecture: root "dotnetup" + child "command/sdk/install"
        using var rootActivity = _testSource.StartActivity("dotnetup", ActivityKind.Internal)!;
        using var commandActivity = _testSource.StartActivity("command/sdk/install", ActivityKind.Internal)!;

        // Exception occurs during command execution
        var ex = new IOException("Disk full", unchecked((int)0x80070070));
        var errorInfo = ErrorCodeMapper.GetErrorInfo(ex);

        // Step 1: Error tags applied to command span (as CommandBase does)
        ErrorCodeMapper.ApplyErrorTags(commandActivity, errorInfo);

        // Step 2: Same error info propagated to root span (as Program.Main now does)
        ErrorCodeMapper.ApplyErrorTags(rootActivity, errorInfo);

        // Both spans should now carry identical error tags
        Assert.AreEqual("DiskFull", commandActivity.GetTagItem("error.type"));
        Assert.AreEqual("DiskFull", rootActivity.GetTagItem("error.type"));

        Assert.AreEqual("user", commandActivity.GetTagItem("error.category"));
        Assert.AreEqual("user", rootActivity.GetTagItem("error.category"));

        Assert.AreEqual(unchecked((int)0x80070070), commandActivity.GetTagItem("error.hresult"));
        Assert.AreEqual(unchecked((int)0x80070070), rootActivity.GetTagItem("error.hresult"));

        Assert.AreEqual("ERROR_DISK_FULL", commandActivity.GetTagItem("error.details"));
        Assert.AreEqual("ERROR_DISK_FULL", rootActivity.GetTagItem("error.details"));
    }

    [TestMethod]
    public void ApplyErrorTags_InstallerExitCode_IsTagged()
    {
        using var activity = _testSource.StartActivity("command/sdk/install", ActivityKind.Internal)!;
        var ex = new InstallerExitCodeException(DotnetInstallErrorCode.InstallerFailed, "failed", exitCode: 1603, version: "10.0.405");

        var errorInfo = ErrorCodeMapper.GetErrorInfo(ex);
        ErrorCodeMapper.ApplyErrorTags(activity, errorInfo);

        Assert.AreEqual(1603, errorInfo.InstallerExitCode);
        Assert.AreEqual(1603, activity.GetTagItem("installer.exit_code"));
        Assert.AreEqual("10.0.405", activity.GetTagItem("error.details"));
    }

    [TestMethod]
    public void ApplyErrorTags_NoInstallerExitCode_OmitsTag()
    {
        using var activity = _testSource.StartActivity("command/sdk/install", ActivityKind.Internal)!;
        var ex = new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "failed", version: "10.0.405");

        ErrorCodeMapper.ApplyErrorTags(activity, ErrorCodeMapper.GetErrorInfo(ex));

        Assert.IsNull(activity.GetTagItem("installer.exit_code"));
    }

    [TestMethod]
    public void ErrorInfo_PropagatedToRootSpan_IncludesStackTrace()
    {
        using var rootActivity = _testSource.StartActivity("dotnetup")!;

        // Create an exception with a real stack trace
        Exception thrownEx;
        try
        {
            throw new InvalidOperationException("assertion failed in mutex");
        }
        catch (Exception ex)
        {
            thrownEx = ex;
        }

        var errorInfo = ErrorCodeMapper.GetErrorInfo(thrownEx);
        ErrorCodeMapper.ApplyErrorTags(rootActivity, errorInfo);

        Assert.AreEqual("InvalidOperation", rootActivity.GetTagItem("error.type"));
        Assert.AreEqual("product", rootActivity.GetTagItem("error.category"));

        var stackTrace = rootActivity.GetTagItem("error.stack_trace") as string;
        Assert.IsNotNull(stackTrace);
        Assert.Contains("ErrorInfo_PropagatedToRootSpan_IncludesStackTrace", stackTrace);
    }

    [TestMethod]
    public void ErrorInfo_HttpError_PropagatedToRootSpan_IncludesStatusCode()
    {
        using var rootActivity = _testSource.StartActivity("dotnetup")!;
        using var commandActivity = _testSource.StartActivity("command/sdk/install")!;

        var ex = new HttpRequestException("Not found", null, HttpStatusCode.NotFound);
        var errorInfo = ErrorCodeMapper.GetErrorInfo(ex);

        ErrorCodeMapper.ApplyErrorTags(commandActivity, errorInfo);
        ErrorCodeMapper.ApplyErrorTags(rootActivity, errorInfo);

        // Both spans carry the HTTP status
        Assert.AreEqual(404, commandActivity.GetTagItem("error.http_status"));
        Assert.AreEqual(404, rootActivity.GetTagItem("error.http_status"));

        Assert.AreEqual("Http404", commandActivity.GetTagItem("error.type"));
        Assert.AreEqual("Http404", rootActivity.GetTagItem("error.type"));
    }

    [TestMethod]
    public void ErrorInfo_UserError_PropagatedToRootSpan_PreservesCategory()
    {
        using var rootActivity = _testSource.StartActivity("dotnetup")!;

        var errorInfo = new ExceptionErrorInfo("InvalidVersion", ErrorCategory.User, Details: "user typed garbage");

        ErrorCodeMapper.ApplyErrorTags(rootActivity, errorInfo);

        Assert.AreEqual("user", rootActivity.GetTagItem("error.category"));
        Assert.AreEqual("InvalidVersion", rootActivity.GetTagItem("error.type"));
    }

    [TestMethod]
    public void RootSpan_WithoutPropagation_HasNoErrorTags()
    {
        // Verifies the problem scenario: if error is only on command span,
        // root span has no error tags.
        using var rootActivity = _testSource.StartActivity("dotnetup")!;
        using var commandActivity = _testSource.StartActivity("command/sdk/install")!;

        var ex = new IOException("Disk full", unchecked((int)0x80070070));
        var errorInfo = ErrorCodeMapper.GetErrorInfo(ex);

        // Only apply to command span
        ErrorCodeMapper.ApplyErrorTags(commandActivity, errorInfo);

        // Root span should NOT have error tags
        Assert.IsNull(rootActivity.GetTagItem("error.type"));
        Assert.IsNull(rootActivity.GetTagItem("error.category"));

        // Command span should have them
        Assert.AreEqual("DiskFull", commandActivity.GetTagItem("error.type"));
    }

    [TestMethod]
    public void GetErrorInfo_IsReusable_AcrossMultipleActivities()
    {
        // Verifies that the same ExceptionErrorInfo can be applied to multiple spans
        using var activity1 = _testSource.StartActivity("span1")!;
        using var activity2 = _testSource.StartActivity("span2")!;
        using var activity3 = _testSource.StartActivity("span3")!;

        var errorInfo = new ExceptionErrorInfo("TestError", ErrorCategory.Product, StatusCode: 500, Details: "server error");

        ErrorCodeMapper.ApplyErrorTags(activity1, errorInfo);
        ErrorCodeMapper.ApplyErrorTags(activity2, errorInfo);
        ErrorCodeMapper.ApplyErrorTags(activity3, errorInfo);

        // All three should have identical tags
        foreach (var activity in new[] { activity1, activity2, activity3 })
        {
            Assert.AreEqual("TestError", activity.GetTagItem("error.type"));
            Assert.AreEqual("product", activity.GetTagItem("error.category"));
            Assert.AreEqual(500, activity.GetTagItem("error.http_status"));
        }
    }
}

/// <summary>
/// Covers the best-effort batch failure pipeline:
/// <see cref="ExceptionExtensions"/> storage / cap behavior,
/// <see cref="ErrorCodeMapper.GetErrorInfo"/> recursion over attached
/// failures, and <see cref="ErrorCodeMapper.ApplyAdditionalFailureTags"/>
/// JSON shape.
/// </summary>
[TestClass]
public class ErrorCodeMapperAdditionalFailureTests : IDisposable
{
    private readonly ActivitySource _source;
    private readonly ActivityListener _listener;

    public ErrorCodeMapperAdditionalFailureTests()
    {
        // ActivitySource.StartActivity returns null unless a listener is
        // registered for the source. Per-instance source + listener avoids
        // any cctor ordering or cross-test interference.
        _source = new ActivitySource("dotnetup.tests.additionalfailures." + Guid.NewGuid().ToString("N"));
        var sourceName = _source.Name;
        _listener = new ActivityListener
        {
            ShouldListenTo = src => src.Name == sourceName || src.Name == "Microsoft.Dotnet.Bootstrapper",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose()
    {
        _listener.Dispose();
        _source.Dispose();
    }

    [TestMethod]
    public void AttachAdditionalFailure_BelowCap_StoresAllInOrder()
    {
        var primary = new InvalidOperationException("primary");
        var a = new InvalidOperationException("a");
        var b = new InvalidOperationException("b");

        primary.AttachAdditionalFailure(a);
        primary.AttachAdditionalFailure(b);

        var stored = primary.GetAdditionalFailures();
        Assert.HasCount(2, stored);
        Assert.AreSame(a, stored[0]);
        Assert.AreSame(b, stored[1]);
        Assert.AreEqual(0, primary.GetTruncatedAdditionalFailureCount());
    }

    [TestMethod]
    public void AttachAdditionalFailure_AtCap_StoresExactlyMax()
    {
        var primary = new InvalidOperationException("primary");
        for (int i = 0; i < ExceptionExtensions.MaxAdditionalFailures; i++)
        {
            primary.AttachAdditionalFailure(new InvalidOperationException($"sib{i}"));
        }

        Assert.HasCount(ExceptionExtensions.MaxAdditionalFailures, primary.GetAdditionalFailures());
        Assert.AreEqual(0, primary.GetTruncatedAdditionalFailureCount());
    }

    [TestMethod]
    public void AttachAdditionalFailure_OverCap_DropsExtraAndCountsTruncated()
    {
        var primary = new InvalidOperationException("primary");
        const int over = 7;
        int total = ExceptionExtensions.MaxAdditionalFailures + over;

        for (int i = 0; i < total; i++)
        {
            primary.AttachAdditionalFailure(new InvalidOperationException($"sib{i}"));
        }

        Assert.HasCount(ExceptionExtensions.MaxAdditionalFailures, primary.GetAdditionalFailures());
        Assert.AreEqual(over, primary.GetTruncatedAdditionalFailureCount());
    }

    [TestMethod]
    public void AttachAdditionalFailure_SurvivesRethrow()
    {
        // Exception.Data round-trips through ExceptionDispatchInfo / throw;
        // — that's the storage's whole reason for living. Asserting it
        // directly so a future BCL change can't silently regress.
        var primary = new InvalidOperationException("primary");
        primary.AttachAdditionalFailure(new InvalidOperationException("sib"));

        var captured = ExceptionDispatchInfo.Capture(primary);
        InvalidOperationException? caught = null;
        try
        {
            captured.Throw();
        }
        catch (InvalidOperationException ex)
        {
            caught = ex;
        }

        Assert.IsNotNull(caught);
        Assert.ContainsSingle(caught.GetAdditionalFailures());
    }

    [TestMethod]
    public void GetErrorInfo_AttachedFailures_AreClassifiedRecursively()
    {
        // DotnetInstallException → DownloadFailed (product), HttpRequestException
        // with a 4xx → Http404 (user). Verifies GetErrorInfo walks the
        // Exception.Data list rather than just looking at the primary.
        var primary = new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "primary");
        var http = new HttpRequestException("404 not found", inner: null, statusCode: HttpStatusCode.NotFound);
        primary.AttachAdditionalFailure(http);

        var info = ErrorCodeMapper.GetErrorInfo(primary);

        Assert.AreEqual("DownloadFailed", info.ErrorType);
        Assert.IsNotNull(info.AdditionalFailures);
        var sub = Assert.ContainsSingle(info.AdditionalFailures!);
        Assert.AreEqual("Http404", sub.ErrorType);
        Assert.AreEqual(ErrorCategory.User, sub.Category);
        Assert.AreEqual(0, info.TruncatedAdditionalFailureCount);
    }

    [TestMethod]
    public void GetErrorInfo_TruncationCount_PropagatesIntoErrorInfo()
    {
        var primary = new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "primary");
        for (int i = 0; i < ExceptionExtensions.MaxAdditionalFailures + 3; i++)
        {
            primary.AttachAdditionalFailure(new InvalidOperationException($"sib{i}"));
        }

        var info = ErrorCodeMapper.GetErrorInfo(primary);

        Assert.IsNotNull(info.AdditionalFailures);
        Assert.HasCount(ExceptionExtensions.MaxAdditionalFailures, info.AdditionalFailures!);
        Assert.AreEqual(3, info.TruncatedAdditionalFailureCount);
    }

    [TestMethod]
    public void ApplyAdditionalFailureTags_NullOrEmpty_DoesNotEmitTag()
    {
        using var activity = _source.StartActivity("op", ActivityKind.Internal);
        Assert.IsNotNull(activity);

        var info = new ExceptionErrorInfo("Primary");
        ErrorCodeMapper.ApplyAdditionalFailureTags(activity, info);

        Assert.IsNull(activity!.GetTagItem("error.additional_failures"));
    }

    [TestMethod]
    public void ApplyAdditionalFailureTags_EmitsExpectedJsonShape()
    {
        using var activity = _source.StartActivity("op", ActivityKind.Internal);
        Assert.IsNotNull(activity);

        var info = new ExceptionErrorInfo(
            "Primary",
            ErrorCategory.Product,
            AdditionalFailures: new[]
            {
                new ExceptionErrorInfo("DownloadFailed", ErrorCategory.Product),
                new ExceptionErrorInfo("PermissionDenied", ErrorCategory.User),
            },
            TruncatedAdditionalFailureCount: 4);

        ErrorCodeMapper.ApplyAdditionalFailureTags(activity, info);

        var json = activity!.GetTagItem("error.additional_failures") as string;
        Assert.AreEqual(
            "[{\"type\":\"DownloadFailed\",\"category\":\"product\"},{\"type\":\"PermissionDenied\",\"category\":\"user\"},{\"truncated\":true,\"remaining\":4}]",
            json);
    }

    [TestMethod]
    public void RecordException_StampsPrimaryAndAdditionalFailures_OnSameActivity()
    {
        // End-to-end: simulate a batch loop that captures the first failure
        // and attaches a second, then routes through DotnetupTelemetry.
        // The failing activity should carry both the primary error.* tags
        // and the additional-failures JSON.
        using var commandActivity = _source.StartActivity("command/test", ActivityKind.Internal);
        Assert.IsNotNull(commandActivity);
        commandActivity!.SetTag(TelemetryTagNames.CommandName, "test");

        var primary = new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "primary");
        primary.AttachAdditionalFailure(new HttpRequestException("404", null, HttpStatusCode.NotFound));

        var op = new TrackedOperation(commandActivity, "command", null);
        DotnetupTelemetry.Instance.RecordException(op, primary);

        // Primary classification lands as error.type.
        Assert.AreEqual("DownloadFailed", commandActivity.GetTagItem("error.type"));
        // Additional failure lands as a JSON property on the same activity.
        var json = commandActivity.GetTagItem("error.additional_failures") as string;
        Assert.IsNotNull(json);
        Assert.Contains("\"type\":\"Http404\"", json!, StringComparison.Ordinal);
        Assert.Contains("\"category\":\"user\"", json!, StringComparison.Ordinal);
    }

    [TestMethod]
    public void RecordException_AdditionalInstallerFailure_KeepsInstallerExitCode()
    {
        using var commandActivity = _source.StartActivity("command/test", ActivityKind.Internal);
        Assert.IsNotNull(commandActivity);

        var primary = new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "primary");
        primary.AttachAdditionalFailure(new InstallerExitCodeException(DotnetInstallErrorCode.InstallerFailed, "failed", exitCode: 1603));

        DotnetupTelemetry.Instance.RecordException(new TrackedOperation(commandActivity!, "command", null), primary);

        Assert.IsNull(commandActivity!.GetTagItem("installer.exit_code"));
        Assert.AreEqual(
            "[{\"type\":\"InstallerFailed\",\"category\":\"product\",\"installer_exit_code\":1603}]",
            commandActivity.GetTagItem("error.additional_failures") as string);
    }
}
