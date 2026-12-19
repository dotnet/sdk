// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Utils.TestApp;

/// <summary>
/// Selects the behavior of a <see cref="ProcessLifecycleTestApp"/> process. Passed by name as the first command-line argument.
/// </summary>
public enum ProcessLifecycleTestMode
{
    Cooperative,
    Uncooperative,
    ForcefulCooperative,
    ExtendedGrace,
    Repeated,
    ReaperParent,
    UncooperativeReaperParent,
    LifecycleReaperParent,
    LifecycleCommandParent,
    SignalChild,
    DelayedSignalChild,
    IgnoringSignalChild,
    CooperativeApp,
    SignalOwningChild,
    BlockedBeforeAppStart,
    IgnoringCancellationChild,
    MtpLifecycle,
    MtpSigTermLifecycle,
    MSBuildExternal,
    ForcefullyKilledCommandParent,
    ReturnsDuringSignalExit,
    ReturnsAfterForcefulTimeout,
}
