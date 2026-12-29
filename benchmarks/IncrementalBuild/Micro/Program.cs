// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

namespace IncrementalBuild.Micro;

internal static class Program
{
    private static int Main(string[] args)
    {
        var summaries = BenchmarkSwitcher.FromTypes([typeof(DeploymentBenchmarks)]).Run(args);
        return summaries.Any(s => s.HasCriticalValidationErrors || s.Reports.Any(r => !r.Success)) ? 1 : 0;
    }
}

[MemoryDiagnoser]
public class DeploymentBenchmarks
{
    private readonly Dictionary<string, byte[]> _snapshot = [];
    private readonly string _dll = typeof(DeploymentBenchmarks).Assembly.Location;
    private readonly string _pdb = Path.ChangeExtension(typeof(DeploymentBenchmarks).Assembly.Location, ".pdb");
    private DirectoryInfo _root = null!;
    private (string Dll, string Pdb)[] _destinations = [];

    [Params(1, 18, 200, 1000)]
    public int Fanout { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _root = Directory.CreateDirectory(Path.GetFullPath($"deployment-{Guid.NewGuid():N}"));
        _destinations = new (string, string)[Fanout];
        for (int i = 0; i < Fanout; i++)
        {
            string bin = _root.CreateSubdirectory($"consumer{i}/bin").FullName;
            _destinations[i] = (Path.Combine(bin, "Shared.dll"), Path.Combine(bin, "Shared.pdb"));
        }

        Console.WriteLine($"DLL: {new FileInfo(_dll).Length} bytes, PDB: {new FileInfo(_pdb).Length} bytes");
        CopyAndHashEachFile();
    }

    [Benchmark]
    public void CopyOnly()
    {
        foreach ((string dll, string pdb) in _destinations)
        {
            Deployment.Replace(_dll, dll);
            Deployment.Replace(_pdb, pdb);
        }
    }

    [Benchmark]
    public void HashOnly()
    {
        _snapshot[_dll] = Deployment.Digest(_dll);
        _snapshot[_pdb] = Deployment.Digest(_pdb);
        foreach ((string dll, string pdb) in _destinations)
        {
            _snapshot[dll] = Deployment.Digest(dll);
            _snapshot[pdb] = Deployment.Digest(pdb);
        }
    }

    [Benchmark(Baseline = true)]
    public void CopyAndHashEachFile()
    {
        CopyOnly();
        HashOnly();
    }

    [Benchmark]
    public void CopyAndReuseSourceHashes()
    {
        CopyOnly();
        byte[] dllHash = _snapshot[_dll] = Deployment.Digest(_dll);
        byte[] pdbHash = _snapshot[_pdb] = Deployment.Digest(_pdb);
        foreach ((string dll, string pdb) in _destinations)
        {
            _snapshot[dll] = dllHash;
            _snapshot[pdb] = pdbHash;
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        try
        {
            foreach ((string path, byte[] digest) in _snapshot)
            {
                if (!Deployment.Digest(path).AsSpan().SequenceEqual(digest))
                {
                    throw new InvalidDataException($"Incorrect final digest for {path}");
                }
            }
        }
        finally
        {
            _root.Delete(recursive: true);
        }
    }
}
