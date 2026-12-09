// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// This file is compiled into each MSTest test application by test/Directory.Build.targets (it is not part of the
// Microsoft.NET.TestFramework.MSTest assembly): MSTest discovers [GlobalTestInitialize] only in the test assembly.
// Opt out with <SdkTestStateDiagnosticsHooks>false</SdkTestStateDiagnosticsHooks>.

using Microsoft.NET.TestFramework.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.NET.TestFramework.Generated;

/// <summary>
/// Opens a <see cref="TestAttempt"/> around every test when <c>DOTNET_SDK_TEST_STATE_DIAGNOSTICS=1</c>; does nothing otherwise.
/// </summary>
[TestClass]
#if WINDOWS
[OSCondition(OperatingSystems.Windows)]
#endif
public static class TestStateDiagnosticsHooks
{
    // The attempt is set in a synchronous method so its AsyncLocal flows into TestInitialize, the test, and TestCleanup.
    [GlobalTestInitialize]
    public static void BeginTestAttempt(TestContext testContext)
    {
        TestStateDiagnostics.Default?.Begin(
            testContext.TestDisplayName ?? testContext.TestName ?? "<unknown>",
            testContext.FullyQualifiedTestClassName + "." + testContext.TestName,
            testContext.CancellationToken);
    }

    [GlobalTestCleanup]
    public static void EndTestAttempt(TestContext testContext)
    {
        if (TestStateDiagnostics.Default is { CurrentAttempt: { } attempt } diagnostics)
        {
            diagnostics.End(attempt, testContext.CurrentTestOutcome.ToString());
        }
    }
}
