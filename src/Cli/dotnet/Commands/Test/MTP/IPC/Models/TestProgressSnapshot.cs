// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Commands.Test.IPC.Models;

/// <summary>
/// A cumulative, framework-owned snapshot of the logical work units a test host instance has settled.
/// </summary>
/// <remarks>
/// A unit is one selected scheduled test; a folded or runtime-expanded data-driven test is one unit that
/// settles after its last result. Units are not test results and must never be added to result counts.
/// An empty plan is an explicit sealed (0, 0) snapshot: no snapshot means unknown progress, never an empty selection.
/// Every property is optional on the wire; a snapshot with a missing property is ignored.
/// </remarks>
internal sealed record TestProgressSnapshot(
    string? ExecutionId,
    string? InstanceId,
    string? SessionUid,
    long? CompletedUnits,
    long? TotalUnits,
    bool? IsPlanSealed) : IRequest;
