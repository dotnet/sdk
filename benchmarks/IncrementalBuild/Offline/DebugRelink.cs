// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

// Only for unsigned deterministic images. Always operate on a private in-memory copy.
// This is not a test for semantic equivalence. The caller must always run the compiler oracle.
internal static class DebugRelink
{
    private static readonly Guid s_references = new("7E4D4708-096E-4C5C-AEDA-CB10BA6A740D");

    internal readonly record struct Reference(int Stamp, int Size, Guid Mvid)
    {
        public static Reference Read(byte[] image)
        {
            using var pe = new PEReader(new MemoryStream(image));
            var reader = pe.GetMetadataReader();
            return new(pe.PEHeaders.CoffHeader.TimeDateStamp, pe.PEHeaders.PEHeader!.SizeOfImage,
                reader.GetGuid(reader.GetModuleDefinition().Mvid));
        }
    }

    public static (byte[] Pe, byte[] Pdb) Apply(byte[] originalPe, byte[] originalPdb, Reference before, Reference after)
    {
        byte[] image = (byte[])originalPe.Clone(), pdb = (byte[])originalPdb.Clone();
        int matches = ReplaceReferences(pdb, new() { [before] = after });
        if (matches != 1)
        {
            throw new InvalidDataException($"Expected one PDB reference record, found {matches}.");
        }
        Sign(image, pdb);
        return (image, pdb);
    }

    // Returns the number of records replaced.
    public static int ReplaceReferences(byte[] pdb, Dictionary<Reference, Reference> changes)
    {
        using var provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(pdb));
        var debug = provider.GetMetadataReader();
        var record = debug.GetCustomDebugInformation(MetadataTokens.EntityHandle(TableIndex.Module, 1))
            .Select(debug.GetCustomDebugInformation).Single(c => debug.GetGuid(c.Kind) == s_references);
        var reader = debug.GetBlobReader(record.Value);
        int prefix = debug.GetHeapMetadataOffset(HeapIndex.Blob) + MetadataTokens.GetHeapOffset(record.Value);
        int start = prefix + (reader.Length < 128 ? 1 : reader.Length < 16384 ? 2 : 4);
        int matches = 0;
        while (reader.RemainingBytes > 0)
        {
            // File name and aliases are both null terminated.
            for (int terminators = 0; terminators < 2;)
            {
                if (reader.ReadByte() == 0)
                {
                    terminators++;
                }
            }
            reader.ReadByte(); // kind and EmbedInteropTypes
            int offset = start + reader.Offset;
            var current = new Reference(reader.ReadInt32(), reader.ReadInt32(), reader.ReadGuid());
            if (changes.TryGetValue(current, out var after))
            {
                BinaryPrimitives.WriteInt32LittleEndian(pdb.AsSpan(offset), after.Stamp);
                BinaryPrimitives.WriteInt32LittleEndian(pdb.AsSpan(offset + 4), after.Size);
                after.Mvid.TryWriteBytes(pdb.AsSpan(offset + 8));
                matches++;
            }
        }

        return matches;
    }

    // Recomputes the identities that deterministic compilation derives from the contents.
    // A reference assembly has no PDB.
    public static void Sign(byte[] image, byte[]? pdb)
    {
        using var pe = new PEReader(new MemoryStream((byte[])image.Clone()));
        var headers = pe.PEHeaders;
        var entries = pe.ReadDebugDirectory();
        if (headers.CorHeader!.StrongNameSignatureDirectory.Size != 0 || headers.PEHeader!.CheckSum != 0 ||
            !entries.Any(e => e.Type == DebugDirectoryEntryType.Reproducible))
        {
            throw new InvalidDataException("Expected deterministic unsigned PE.");
        }
        if (pdb != null)
        {
            using var provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream((byte[])pdb.Clone()));
            var id = pdb.AsSpan(provider.GetMetadataReader().DebugMetadataHeader!.IdStartOffset, 20);
            id.Clear();
            byte[] digest = SHA256.HashData(pdb);
            var pdbId = BlobContentId.FromHash(digest);
            pdbId.Guid.TryWriteBytes(id);
            BinaryPrimitives.WriteUInt32LittleEndian(id[16..], pdbId.Stamp);

            var codeView = entries.Single(e => e.Type == DebugDirectoryEntryType.CodeView);
            var checksum = entries.Single(e => e.Type == DebugDirectoryEntryType.PdbChecksum);
            if (pe.ReadPdbChecksumDebugDirectoryData(checksum).AlgorithmName != "SHA256" ||
                !headers.TryGetDirectoryOffset(headers.PEHeader.DebugTableDirectory, out int table))
            {
                throw new InvalidDataException("Expected external SHA256 portable PDB.");
            }
            // IMAGE_DEBUG_DIRECTORY has 28-byte entries. CodeView's GUID follows its RSDS signature.
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(table + 28 * entries.IndexOf(codeView) + 4), pdbId.Stamp);
            pdbId.Guid.TryWriteBytes(image.AsSpan(codeView.DataPointer + 4));
            digest.CopyTo(image.AsSpan(checksum.DataPointer + checksum.DataSize - digest.Length));
        }
        else if (entries.Any(e => e.Type is DebugDirectoryEntryType.CodeView or DebugDirectoryEntryType.PdbChecksum))
        {
            throw new InvalidDataException("Expected an image without a PDB.");
        }

        var (ids, stamp) = ClearIdentity(image);
        var peId = BlobContentId.FromHash(SHA256.HashData(image));
        foreach (int id in ids)
        {
            peId.Guid.TryWriteBytes(image.AsSpan(id));
        }
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(stamp), peId.Stamp);
    }

    // Clears the module ID and the timestamp, and returns where they are. Reference
    // assemblies have a second copy of the ID in their own section.
    public static (int[] Ids, int Stamp) ClearIdentity(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream((byte[])image.Clone()));
        var metadata = pe.GetMetadataReader();
        int index = MetadataTokens.GetHeapOffset(metadata.GetModuleDefinition().Mvid);
        int mvid = pe.PEHeaders.MetadataStartOffset + metadata.GetHeapMetadataOffset(HeapIndex.Guid) + 16 * (index - 1);
        int stamp = pe.PEHeaders.CoffHeaderStartOffset + 4;
        int[] ids = [mvid, .. pe.PEHeaders.SectionHeaders.Where(h => h.Name == ".mvid").Select(h => h.PointerToRawData)];
        foreach (int id in ids)
        {
            image.AsSpan(id, 16).Clear();
        }
        image.AsSpan(stamp, 4).Clear();
        return (ids, stamp);
    }
}
