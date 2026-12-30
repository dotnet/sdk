// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

// Keeps compiled projects. The SDK records the commit in every assembly, and an assembly's
// debug information identifies the exact reference assemblies it was compiled against, so a
// new commit changes every output even when no source changed. Those places are updated
// here instead of compiling again. Anything unfamiliar is compiled.
internal sealed class CompiledCache
{
    private static readonly HashSet<string> s_options = new(StringComparer.OrdinalIgnoreCase)
    {
        "unsafe", "checked", "nowarn", "fullpaths", "nostdlib", "errorreport", "warn", "define", "highentropyva", "features", "debug", "filealign",
        "optimize", "out", "refout", "target", "warnaserror", "utf8output", "deterministic", "langversion", "nullable", "platform", "main",
        "noconfig", "nologo", "pathmap", "codepage", "preferreduilang"
    };

    private readonly string _root, _tools, _dotnet, _commit;
    private readonly ConcurrentDictionary<string, Lazy<string>> _files = new();
    private readonly ConcurrentDictionary<string, (string Content, DebugRelink.Reference Identity)> _references = new();
    private int _reused;

    private CompiledCache(string root, string tools, string dotnet, string commit) => (_root, _tools, _dotnet, _commit) = (root, tools, dotnet, commit);

    public int Reused => _reused;

    // Without a commit, results are only reused when every input is identical.
    public static CompiledCache? Open(string? root, string sdk, string commit)
    {
        if (string.IsNullOrEmpty(root) || System.Environment.GetEnvironmentVariable("SHAPES_RECOMPILE") == "1")
        {
            return null;
        }
        string tools = string.Join('\n', Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(CompiledCache).Assembly.Location))),
            sdk, File.ReadAllText(Path.Combine(sdk, ".version")), System.Environment.Version, CultureInfo.CurrentUICulture.Name);
        return new(Path.Combine(Path.GetFullPath(root), "compiled"), tools, Path.GetFullPath(Path.Combine(sdk, "..", "..")) + "/", commit);
    }

    // What decides a project's outputs, apart from the commit and the identities of its references.
    public sealed record Inputs(string Key, string Assembly, string Reference, string? Info, string[] Projects)
    {
        public string Symbols => Path.ChangeExtension(Assembly, ".pdb");
    }

    private sealed record Entry(string Commit, byte[] Pe, byte[] Pdb, byte[] Reference, string Output, string Content, DebugRelink.Reference[] References);

    public Inputs? Read(Unit unit)
    {
        var key = new StringBuilder($"{_tools}\n{unit.Directory}\n");
        string assembly = "", reference = "";
        string? info = null;
        bool exact = _commit == "", deterministic = false;
        List<string> projects = [], embedded = [], sources = [];
        foreach (string argument in unit.Arguments)
        {
            string file = Path.GetFullPath(argument.Trim('"'), unit.Directory);
            if (!argument.StartsWith('/') || File.Exists(file))
            {
                if (!File.Exists(file))
                {
                    return null;
                }
                sources.Add(file);
                continue;
            }
            int colon = argument.IndexOf(':');
            string option = colon < 0 ? argument[1..].TrimEnd('+', '-') : argument[1..colon].TrimEnd('+', '-');
            string value = colon < 0 ? "" : argument[(colon + 1)..].Trim('"');
            file = value == "" ? "" : Path.GetFullPath(value, unit.Directory);
            switch (option)
            {
                case "reference" when _references.TryGetValue(file, out var project):
                    key.Append($"project {file} {project.Content}\n");
                    projects.Add(file);
                    break;
                case "reference" or "analyzer" or "analyzerconfig" or "additionalfile" or "sourcelink" or "embed" when !File.Exists(file):
                    return null;
                case "reference" or "analyzer":
                    key.Append($"{option} {file} {_files.GetOrAdd(file, f => new(() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))))).Value}\n");
                    // An unknown analyzer or generator could look at the commit.
                    exact |= option == "analyzer" && !file.StartsWith(_dotnet);
                    break;
                case "analyzerconfig" or "additionalfile":
                    AddFile(option, file, replace: false);
                    break;
                case "sourcelink":
                    AddFile(option, file, replace: true);
                    break;
                case "embed":
                    embedded.Add(file);
                    break;
                default:
                    if (!s_options.Contains(option))
                    {
                        return null;
                    }
                    deterministic |= argument is "/deterministic+" or "/deterministic";
                    (assembly, reference) = (option == "out" ? file : assembly, option == "refout" ? file : reference);
                    exact |= _commit != "" && argument.Contains(_commit);
                    key.Append(argument).Append('\n');
                    break;
            }
        }
        foreach (string file in sources)
        {
            bool generated = info == null && embedded.Contains(file) && file.EndsWith(".AssemblyInfo.cs");
            if (AddFile("source", file, replace: generated) && generated)
            {
                info = file;
            }
        }
        foreach (string file in embedded)
        {
            key.Append($"embed {file}\n");
            if (!sources.Contains(file))
            {
                AddFile("embed", file, replace: false);
            }
        }
        if (exact)
        {
            key.Append($"commit {_commit}\n");
        }
        return deterministic && assembly != "" && reference != ""
            ? new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString()))), assembly, reference, info, [.. projects]) : null;

        bool AddFile(string kind, string file, bool replace)
        {
            byte[] bytes = File.ReadAllBytes(file);
            int at = _commit == "" ? -1 : bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(_commit));
            if (at >= 0 && replace)
            {
                bytes.AsSpan(at, _commit.Length).Clear();
            }
            exact |= at >= 0 && !replace;
            key.Append($"{kind} {file} {Convert.ToHexString(SHA256.HashData(bytes))}\n");
            return at >= 0;
        }
    }

    // Returns the compiler's messages, or null when the project has to be compiled.
    public string? Restore(Inputs inputs)
    {
        if (Load(inputs.Key) is not { } entry || entry.References.Length != inputs.Projects.Length ||
            Update(entry, inputs, _commit, [.. inputs.Projects.Select(p => _references[p].Identity)]) is not { } updated)
        {
            return null;
        }
        File.WriteAllBytes(inputs.Assembly, updated.Pe);
        File.WriteAllBytes(inputs.Symbols, updated.Pdb);
        File.WriteAllBytes(inputs.Reference, updated.Reference);
        _references[Consumed(inputs)] = (entry.Content, DebugRelink.Reference.Read(updated.Reference));
        Interlocked.Increment(ref _reused);
        return entry.Output;
    }

    // Always records the reference, so projects that use it can still be reused.
    public void Save(Unit unit, Inputs inputs, string output)
    {
        byte[] reference = File.ReadAllBytes(inputs.Reference);
        var entry = new Entry(_commit, File.ReadAllBytes(inputs.Assembly), File.ReadAllBytes(inputs.Symbols), reference, output, Content(reference),
            [.. inputs.Projects.Select(p => _references[p].Identity)]);
        _references[Consumed(inputs)] = (entry.Content, DebugRelink.Reference.Read(reference));

        // Changing everything and changing it back must give the same files. Otherwise the layout is unfamiliar.
        string other = new([.. _commit.Select(c => c == 'f' ? '0' : c == '9' ? 'a' : (char)(c + 1))]);
        DebugRelink.Reference[] others = [.. entry.References.Select(r => new DebugRelink.Reference(~r.Stamp, ~r.Size, new Guid([.. r.Mvid.ToByteArray().Select(b => (byte)~b)])))];
        if (Update(entry, inputs, other, others) is not { } there || Update(there, inputs, _commit, entry.References) is not { } back ||
            !back.Pe.AsSpan().SequenceEqual(entry.Pe) || !back.Pdb.AsSpan().SequenceEqual(entry.Pdb) || !back.Reference.AsSpan().SequenceEqual(entry.Reference) ||
            // A source may have changed while it was compiling.
            Read(unit)?.Key != inputs.Key)
        {
            return;
        }
        Store(inputs.Key, entry);
    }

    // Consumers use the copy in "ref".
    private static string Consumed(Inputs inputs) => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(inputs.Reference))!, "ref", Path.GetFileName(inputs.Reference));

    // The reference assembly without its commit and identity: changes only when consumers must be compiled again.
    private string Content(byte[] reference)
    {
        byte[] image = [.. reference];
        foreach (byte[] commit in new[] { Encoding.UTF8.GetBytes(_commit), Encoding.Unicode.GetBytes(_commit) })
        {
            if (commit.Length > 0 && image.AsSpan().IndexOf(commit) is >= 0 and int at)
            {
                image.AsSpan(at, commit.Length).Clear();
            }
        }
        DebugRelink.ClearIdentity(image);
        return Convert.ToHexString(SHA256.HashData(image));
    }

    private Entry? Update(Entry entry, Inputs inputs, string commit, DebugRelink.Reference[] references)
    {
        if (entry.Commit == commit && entry.References.AsSpan().SequenceEqual(references))
        {
            return entry;
        }
        try
        {
            byte[] pe = [.. entry.Pe], pdb = [.. entry.Pdb], reference = [.. entry.Reference];
            if (entry.Commit != commit)
            {
                byte[] from = Encoding.UTF8.GetBytes(entry.Commit), to = Encoding.UTF8.GetBytes(commit);
                // The version resource has a UTF-16 copy.
                if (from.Length != to.Length || !Replace(pe, Encoding.Unicode.GetBytes(entry.Commit), Encoding.Unicode.GetBytes(commit), 0, 1) ||
                    !Replace(reference, Encoding.Unicode.GetBytes(entry.Commit), Encoding.Unicode.GetBytes(commit), 0, 1) || !Replace(pe, from, to, 0, 1) || !Replace(reference, from, to, 0, 1) || !Replace(pdb, from, to, 0, 1))
                {
                    return null;
                }
                if (inputs.Info != null)
                {
                    // The key matched, so only the commit can differ. The file on disk has the current one.
                    string text = File.ReadAllText(inputs.Info, Encoding.Latin1);
                    byte[] before = Encoding.Latin1.GetBytes(text.Replace(_commit, entry.Commit)), after = Encoding.Latin1.GetBytes(text.Replace(_commit, commit));
                    if (!Replace(pdb, SHA256.HashData(before), SHA256.HashData(after), 1, 1) ||
                        ReplaceBlob(pdb, Embedded(inputs.Info, before), Embedded(inputs.Info, after)) is not { } moved)
                    {
                        return null;
                    }
                    pdb = moved;
                }
                DebugRelink.Sign(reference, null);
            }
            Dictionary<DebugRelink.Reference, DebugRelink.Reference> changed = [];
            for (int i = 0; i < references.Length; i++)
            {
                changed.Add(entry.References[i], references[i]);
            }
            if (DebugRelink.ReplaceReferences(pdb, changed) != changed.Count)
            {
                return null;
            }
            DebugRelink.Sign(pe, pdb);
            return entry with { Commit = commit, Pe = pe, Pdb = pdb, Reference = reference, References = references };
        }
        catch (Exception e) when (e is InvalidDataException or BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static byte[] Embedded(string file, byte[] bytes) => [.. EmbeddedText.FromBytes(file, new ArraySegment<byte>(bytes), SourceHashAlgorithm.Sha256).Blob];

    private static bool Replace(byte[] bytes, byte[] from, byte[] to, int least, int most)
    {
        int count = 0;
        for (int at = 0; bytes.AsSpan(at).IndexOf(from) is >= 0 and int next; at += next + from.Length)
        {
            to.CopyTo(bytes, at + next);
            count++;
        }
        return count >= least && count <= most;
    }

    // Replaces one blob in a portable PDB. Later blobs move, so every offset that points to them changes too.
    private static byte[]? ReplaceBlob(byte[] pdb, byte[] from, byte[] to)
    {
        using var provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(pdb));
        var reader = provider.GetMetadataReader();
        int heap = reader.GetHeapMetadataOffset(HeapIndex.Blob), size = reader.GetHeapSize(HeapIndex.Blob), wide = size >= 0x10000 ? 4 : 2;
        int found = pdb.AsSpan(heap).IndexOf(from), end = 1;
        while (end < size && Length(pdb.AsSpan(heap + end), out int prefix) is > 0 and int length)
        {
            end += prefix + length;
        }
        byte[] oldPrefix = Compress(from.Length), newPrefix = Compress(to.Length);
        int start = found - oldPrefix.Length;
        if (heap + size != pdb.Length || size - end is < 0 or > 3 || start < 1 || !pdb.AsSpan(heap + start, oldPrefix.Length).SequenceEqual(oldPrefix) ||
            pdb.AsSpan(heap + found + 1).IndexOf(from) >= 0)
        {
            return null;
        }
        int shift = newPrefix.Length + to.Length - oldPrefix.Length - from.Length, newSize = (end + shift + 3) & ~3;
        if (newSize >= 0x10000 != size >= 0x10000)
        {
            return null;
        }
        byte[] result = new byte[heap + newSize];
        pdb.AsSpan(0, heap + start).CopyTo(result);
        newPrefix.CopyTo(result, heap + start);
        to.CopyTo(result, heap + start + newPrefix.Length);
        pdb.AsSpan(heap + found + from.Length, end - found - from.Length).CopyTo(result.AsSpan(heap + start + newPrefix.Length + to.Length));

        // Stream headers follow the version string.
        int header = 16 + BinaryPrimitives.ReadInt32LittleEndian(pdb.AsSpan(12)), streams = BinaryPrimitives.ReadUInt16LittleEndian(pdb.AsSpan(header + 2));
        header += 4;
        bool resized = false;
        for (int i = 0; i < streams; i++)
        {
            int name = pdb.AsSpan(header + 8).IndexOf((byte)0);
            if (pdb.AsSpan(header + 8, name).SequenceEqual("#Blob"u8))
            {
                BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(header + 4), newSize);
                resized = true;
            }
            header += 8 + ((name + 4) & ~3);
        }
        if (!resized || reader.GetTableRowSize(TableIndex.Document) != 2 * (wide + 2))
        {
            return null;
        }

        HashSet<int> visited = [];
        return Column(TableIndex.Document, 0, Name) && Column(TableIndex.Document, wide + 2) && Column(TableIndex.MethodDebugInformation) &&
            Column(TableIndex.LocalConstant) && Column(TableIndex.ImportScope, -1, Imports) && Column(TableIndex.CustomDebugInformation) ? result : null;

        // The blob column is last unless its position is given.
        bool Column(TableIndex table, int position = -1, Func<byte[], int, int, bool>? contents = null)
        {
            int row = reader.GetTableMetadataOffset(table), width = reader.GetTableRowSize(table);
            for (int i = 0; i < reader.GetTableRowCount(table); i++, row += width)
            {
                var cell = result.AsSpan(row + (position < 0 ? width - wide : position), wide);
                int offset = wide == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(cell) : BinaryPrimitives.ReadInt32LittleEndian(cell);
                offset = Moved(offset);
                if (wide == 2)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(cell, (ushort)offset);
                }
                else
                {
                    BinaryPrimitives.WriteInt32LittleEndian(cell, offset);
                }
                if (contents != null && offset != 0 && visited.Add(offset))
                {
                    int length = Length(result.AsSpan(heap + offset), out int prefix), at = heap + offset + prefix;
                    if (!contents(result, at, at + length))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        int Moved(int offset) => offset > start ? offset + shift : offset;

        // Updates an offset stored inside a blob. It must keep its width.
        bool Offset(byte[] bytes, ref int at)
        {
            byte[] value = Compress(Moved(Length(bytes.AsSpan(at), out int width)));
            value.CopyTo(bytes, at);
            at += width;
            return value.Length == width;
        }

        // A separator, then one offset for each part of the path.
        bool Name(byte[] bytes, int at, int limit)
        {
            if (bytes[at++] >= 0x80)
            {
                return false;
            }
            while (at < limit)
            {
                if (!Offset(bytes, ref at))
                {
                    return false;
                }
            }
            return true;
        }

        // Each import is a kind followed by offsets (b) and row numbers (r).
        bool Imports(byte[] bytes, int at, int limit)
        {
            while (at < limit)
            {
                string? parts = bytes[at++] switch { 1 or 5 => "b", 2 => "rb", 3 => "r", 4 or 7 => "bb", 6 or 9 => "br", 8 => "brb", _ => null };
                if (parts == null)
                {
                    return false;
                }
                foreach (char part in parts)
                {
                    if (part == 'r')
                    {
                        Length(bytes.AsSpan(at), out int width);
                        at += width;
                    }
                    else if (!Offset(bytes, ref at))
                    {
                        return false;
                    }
                }
            }
            return true;
        }
    }

    // ECMA-335 II.23.2 compressed unsigned integers.
    private static int Length(ReadOnlySpan<byte> bytes, out int width)
    {
        width = bytes[0] < 0x80 ? 1 : bytes[0] < 0xC0 ? 2 : 4;
        return width switch
        {
            1 => bytes[0],
            2 => (bytes[0] & 0x3F) << 8 | bytes[1],
            _ => (bytes[0] & 0x1F) << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]
        };
    }

    private static byte[] Compress(int value)
    {
        var builder = new BlobBuilder();
        builder.WriteCompressedInteger(value);
        return builder.ToArray();
    }

    private string EntryFile(string key) => Path.Combine(_root, key[..2], key);

    private void Store(string key, Entry entry)
    {
        using var body = new MemoryStream();
        using (var writer = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(entry.Commit);
            writer.Write(entry.Output);
            writer.Write(entry.Content);
            foreach (byte[] file in new[] { entry.Pe, entry.Pdb, entry.Reference })
            {
                writer.Write(file.Length);
                writer.Write(file);
            }
            writer.Write(entry.References.Length);
            foreach (var reference in entry.References)
            {
                writer.Write(reference.Stamp);
                writer.Write(reference.Size);
                writer.Write(reference.Mvid.ToByteArray());
            }
        }
        string target = EntryFile(key), partial = $"{target}.{Path.GetRandomFileName()}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            byte[] bytes = body.ToArray();
            File.WriteAllBytes(partial, [.. SHA256.HashData(bytes), .. bytes]);
            File.Move(partial, target, overwrite: true);
        }
        catch (IOException)
        {
            // The disk is full. That doesn't affect this build.
            File.Delete(partial);
        }
    }

    private Entry? Load(string key)
    {
        string file = EntryFile(key);
        if (!File.Exists(file))
        {
            return null;
        }
        byte[] bytes = File.ReadAllBytes(file);
        if (bytes.Length < 32 || !SHA256.HashData(bytes.AsSpan(32)).AsSpan().SequenceEqual(bytes.AsSpan(0, 32)))
        {
            return null;
        }
        using var reader = new BinaryReader(new MemoryStream(bytes, 32, bytes.Length - 32), Encoding.UTF8);
        string commit = reader.ReadString(), output = reader.ReadString(), content = reader.ReadString();
        byte[] pe = reader.ReadBytes(reader.ReadInt32()), pdb = reader.ReadBytes(reader.ReadInt32()), reference = reader.ReadBytes(reader.ReadInt32());
        var references = new DebugRelink.Reference[reader.ReadInt32()];
        for (int i = 0; i < references.Length; i++)
        {
            references[i] = new(reader.ReadInt32(), reader.ReadInt32(), new Guid(reader.ReadBytes(16)));
        }
        return new(commit, pe, pdb, reference, output, content, references);
    }
}
