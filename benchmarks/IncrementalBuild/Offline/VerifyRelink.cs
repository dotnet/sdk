// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;

if (args is not [string oldReference, string newReference, string oldConsumer, string newConsumer])
{
    Console.Error.WriteLine("Expected old and new producer reference DLLs, then old and new consumer DLLs with adjacent PDBs.");
    return 2;
}

try
{
    var before = DebugRelink.Reference.Read(File.ReadAllBytes(oldReference));
    var after = DebugRelink.Reference.Read(File.ReadAllBytes(newReference));
    if (before == after)
    {
        Console.Error.WriteLine("No producer reference identity change to measure.");
        return 2;
    }

    var candidate = DebugRelink.Apply(File.ReadAllBytes(oldConsumer),
        File.ReadAllBytes(Path.ChangeExtension(oldConsumer, ".pdb")), before, after);
    bool dll = candidate.Pe.AsSpan().SequenceEqual(File.ReadAllBytes(newConsumer));
    bool pdb = candidate.Pdb.AsSpan().SequenceEqual(File.ReadAllBytes(Path.ChangeExtension(newConsumer, ".pdb")));
    Console.WriteLine($"Exact match with compiler output: DLL={dll}, PDB={pdb}");
    return dll && pdb ? 0 : 1;
}
catch (Exception e) when (e is IOException or BadImageFormatException or InvalidOperationException or InvalidDataException)
{
    Console.Error.WriteLine($"Cannot compare these artifacts: {e.Message}");
    return 2;
}
