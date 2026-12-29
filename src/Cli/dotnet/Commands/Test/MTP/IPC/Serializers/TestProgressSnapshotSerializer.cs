// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using Microsoft.DotNet.Cli.Commands.Test.IPC.Models;

namespace Microsoft.DotNet.Cli.Commands.Test.IPC.Serializers;

/*
    |---FieldCount---| 2 bytes

    |---ExecutionId Id---| (2 bytes)
    |---ExecutionId Size---| (4 bytes)
    |---ExecutionId Value---| (n bytes)

    |---InstanceId Id---| (2 bytes)
    |---InstanceId Size---| (4 bytes)
    |---InstanceId Value---| (n bytes)

    |---SessionUid Id---| (2 bytes)
    |---SessionUid Size---| (4 bytes)
    |---SessionUid Value---| (n bytes)

    |---CompletedUnits Id---| (2 bytes)
    |---CompletedUnits Size---| (4 bytes)
    |---CompletedUnits Value---| (8 bytes)

    |---TotalUnits Id---| (2 bytes)
    |---TotalUnits Size---| (4 bytes)
    |---TotalUnits Value---| (8 bytes)

    |---IsPlanSealed Id---| (2 bytes)
    |---IsPlanSealed Size---| (4 bytes)
    |---IsPlanSealed Value---| (1 byte)
*/

internal sealed class TestProgressSnapshotSerializer : BaseSerializer, INamedPipeSerializer
{
    public int Id => TestProgressSnapshotFieldsId.MessagesSerializerId;

    public object Deserialize(Stream stream)
    {
        string? executionId = null;
        string? instanceId = null;
        string? sessionUid = null;
        long? completedUnits = null;
        long? totalUnits = null;
        bool? isPlanSealed = null;

        ReadFields(stream, (fieldId, fieldSize) =>
        {
            if (TryReadExecutionScopedField(stream, fieldId, fieldSize, ref executionId, ref instanceId))
            {
                return true;
            }

            switch (fieldId)
            {
                case TestProgressSnapshotFieldsId.SessionUid:
                    sessionUid = ReadStringValue(stream, fieldSize);
                    return true;

                case TestProgressSnapshotFieldsId.CompletedUnits:
                    completedUnits = ReadFieldPayload(stream, fieldSize, ReadLong);
                    return true;

                case TestProgressSnapshotFieldsId.TotalUnits:
                    totalUnits = ReadFieldPayload(stream, fieldSize, ReadLong);
                    return true;

                case TestProgressSnapshotFieldsId.IsPlanSealed:
                    isPlanSealed = ReadFieldPayload(stream, fieldSize, ReadBool);
                    return true;

                default:
                    return false;
            }
        });

        return new TestProgressSnapshot(executionId, instanceId, sessionUid, completedUnits, totalUnits, isPlanSealed);
    }

    public void Serialize(object objectToSerialize, Stream stream)
    {
        Debug.Assert(stream.CanSeek, "We expect a seekable stream.");

        var snapshot = (TestProgressSnapshot)objectToSerialize;

        WriteExecutionScopedHeader(stream, snapshot.ExecutionId, snapshot.InstanceId, GetPayloadFieldCount(snapshot));
        WriteField(stream, TestProgressSnapshotFieldsId.SessionUid, snapshot.SessionUid);
        WriteField(stream, TestProgressSnapshotFieldsId.CompletedUnits, snapshot.CompletedUnits);
        WriteField(stream, TestProgressSnapshotFieldsId.TotalUnits, snapshot.TotalUnits);
        WriteField(stream, TestProgressSnapshotFieldsId.IsPlanSealed, snapshot.IsPlanSealed);
    }

    private static ushort GetPayloadFieldCount(TestProgressSnapshot snapshot) =>
        (ushort)((snapshot.SessionUid is null ? 0 : 1) +
        (snapshot.CompletedUnits is null ? 0 : 1) +
        (snapshot.TotalUnits is null ? 0 : 1) +
        (snapshot.IsPlanSealed is null ? 0 : 1));
}
