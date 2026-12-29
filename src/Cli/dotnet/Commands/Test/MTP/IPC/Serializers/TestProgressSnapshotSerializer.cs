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

        ushort fieldCount = ReadUShort(stream);
        for (int i = 0; i < fieldCount; i++)
        {
            ushort fieldId = ReadUShort(stream);
            int fieldSize = ReadInt(stream);
            if (fieldSize < 0)
            {
                throw new InvalidDataException($"Field {fieldId} has a negative size.");
            }
            if (fieldSize > stream.Length - stream.Position)
            {
                throw new EndOfStreamException();
            }
            long fieldEnd = stream.Position + fieldSize;
            switch (fieldId)
            {
                case TestProgressSnapshotFieldsId.ExecutionId:
                    executionId = ReadStringValue(stream, fieldSize);
                    break;
                case TestProgressSnapshotFieldsId.InstanceId:
                    instanceId = ReadStringValue(stream, fieldSize);
                    break;
                case TestProgressSnapshotFieldsId.SessionUid:
                    sessionUid = ReadStringValue(stream, fieldSize);
                    break;

                case TestProgressSnapshotFieldsId.CompletedUnits:
                    completedUnits = fieldSize >= sizeof(long) ? ReadLong(stream) : throw new EndOfStreamException();
                    break;

                case TestProgressSnapshotFieldsId.TotalUnits:
                    totalUnits = fieldSize >= sizeof(long) ? ReadLong(stream) : throw new EndOfStreamException();
                    break;

                case TestProgressSnapshotFieldsId.IsPlanSealed:
                    isPlanSealed = fieldSize >= sizeof(bool) ? ReadBool(stream) : throw new EndOfStreamException();
                    break;
            }
            SetPosition(stream, fieldEnd);
        }

        return new TestProgressSnapshot(executionId, instanceId, sessionUid, completedUnits, totalUnits, isPlanSealed);
    }

    public void Serialize(object objectToSerialize, Stream stream)
    {
        Debug.Assert(stream.CanSeek, "We expect a seekable stream.");

        var snapshot = (TestProgressSnapshot)objectToSerialize;

        WriteUShort(stream, GetFieldCount(snapshot));
        WriteField(stream, TestProgressSnapshotFieldsId.ExecutionId, snapshot.ExecutionId);
        WriteField(stream, TestProgressSnapshotFieldsId.InstanceId, snapshot.InstanceId);
        WriteField(stream, TestProgressSnapshotFieldsId.SessionUid, snapshot.SessionUid);
        WriteField(stream, TestProgressSnapshotFieldsId.CompletedUnits, snapshot.CompletedUnits);
        WriteField(stream, TestProgressSnapshotFieldsId.TotalUnits, snapshot.TotalUnits);
        WriteField(stream, TestProgressSnapshotFieldsId.IsPlanSealed, snapshot.IsPlanSealed);
    }

    private static ushort GetFieldCount(TestProgressSnapshot snapshot) =>
        (ushort)((snapshot.ExecutionId is null ? 0 : 1) +
        (snapshot.InstanceId is null ? 0 : 1) +
        (snapshot.SessionUid is null ? 0 : 1) +
        (snapshot.CompletedUnits is null ? 0 : 1) +
        (snapshot.TotalUnits is null ? 0 : 1) +
        (snapshot.IsPlanSealed is null ? 0 : 1));
}
