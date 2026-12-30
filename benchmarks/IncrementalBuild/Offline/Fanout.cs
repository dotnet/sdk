// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 2 || !int.TryParse(args[1], out int rounds) || rounds < 1)
{
    throw new ArgumentException("Expected a reference pack and positive round count.");
}

var framework = Directory.GetFiles(args[0], "*.dll").Order(StringComparer.Ordinal)
    .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true);
var emit = new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, includePrivateMembers: false);
var original = Producer("");
var baseline = Emit(original);
var previous = DebugRelink.Reference.Read(baseline.Reference);
long indexTicks = 0;
var libraries = Enumerable.Range(0, 16).Select(i =>
{
    var trees = Enumerable.Range(0, 50).Select(j => Parse($"C{i}_{j}.cs", $$"""
        public static class C{{i}}_{{j}}
        {
            public static int Run() => Api.Read(1) + Api.Shared + Api.K{{i}};
            {{(i == 1 && j == 0 ? "public static Bucket Make() => new Bucket { 1 };" : "")}}
        }
        {{(i == 1 && j == 0 ? "public class Bucket : System.Collections.IEnumerable { public System.Collections.IEnumerator GetEnumerator() => null; }" : "")}}
        """)).ToArray();
    var compilation = Library($"Library{i}", trees, baseline);
    var initial = Emit(compilation);
    long start = Stopwatch.GetTimestamp();
    var index = new LookupIndex(compilation);
    indexTicks += Stopwatch.GetTimestamp() - start;
    return (trees, index, initial);
}).ToArray();

Console.Error.WriteLine($"One-time lookup indexing after initial emit: {indexTicks * 1000.0 / Stopwatch.Frequency:F3} ms");
CheckDiagnostics();
CheckGenerator();
Console.WriteLine("round,case,first,consumers,token_hits,recompiled,relinked,changed_il_methods,changed_dll,changed_pdb,changed_ref,full_ms,shadow_ms");
for (int round = 0; round <= rounds; round++)
{
    Run("unused", Producer($"public static int Extra{round}() => 1;"));
    Run("sparse", Producer("", local: 100 + round));
    Run("implicit", Producer("public static void Add(this System.Collections.IEnumerable items, int value) { }"));
    Run("overload", Producer($"public static int Read(int x) => x + {round + 1};"));
    Run("shared", Producer("", shared: 100 + round));

    void Run(string scenario, CSharpCompilation next)
    {
        var producer = Emit(next);
        Product[] full = new Product[libraries.Length], shadow = new Product[libraries.Length];
        int rebuilt = 0;
        HashSet<string> changes = [];
        bool fullFirst = round % 2 == 1;
        double all = 0, predicted = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            bool compileAll = (pass == 0) == fullFirst;
            long start = Stopwatch.GetTimestamp();
            if (!compileAll)
            {
                changes = LookupIndex.Changes(original, next);
            }
            var current = DebugRelink.Reference.Read(producer.Reference);
            var updated = MetadataReference.CreateFromImage(producer.Reference, filePath: "Producer.dll");
            for (int i = 0; i < libraries.Length; i++)
            {
                var (trees, index, initial) = libraries[i];
                if (compileAll || index.Predict(changes))
                {
                    var result = Emit(CSharpCompilation.Create($"Library{i}", trees, [.. framework, updated], options));
                    (compileAll ? full : shadow)[i] = result;
                    if (!compileAll)
                    {
                        rebuilt++;
                    }
                }
                else
                {
                    var linked = DebugRelink.Apply(initial.Pe, initial.Pdb, previous, current);
                    shadow[i] = initial with { Pe = linked.Pe, Pdb = linked.Pdb };
                }
            }
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (compileAll)
            {
                all = elapsed;
            }
            else
            {
                predicted = elapsed;
            }
        }

        int dll = 0, pdb = 0, reference = 0, methods = 0;
        for (int i = 0; i < full.Length; i++)
        {
            var initial = libraries[i].initial;
            var expected = full[i];
            var proposed = shadow[i];
            if (!expected.Pdb.AsSpan().SequenceEqual(proposed.Pdb) || !expected.Pe.AsSpan().SequenceEqual(proposed.Pe) ||
                !expected.Reference.AsSpan().SequenceEqual(proposed.Reference) || !expected.Diagnostics.SequenceEqual(proposed.Diagnostics))
            {
                throw new InvalidDataException($"{scenario}: shadow disagrees with compiler in library {i}.");
            }
            dll += expected.Pe.AsSpan().SequenceEqual(initial.Pe) ? 0 : 1;
            pdb += expected.Pdb.AsSpan().SequenceEqual(initial.Pdb) ? 0 : 1;
            reference += expected.Reference.AsSpan().SequenceEqual(initial.Reference) ? 0 : 1;
            methods += ChangedMethods(initial.Pe, expected.Pe);
        }
        int tokens = libraries.Count(l => l.index.Mentions(changes));
        CheckRuntime(producer, shadow, scenario, round);
        Console.WriteLine($"{round},{scenario},{(fullFirst ? "full" : "shadow")},{full.Length},{tokens},{rebuilt},{full.Length - rebuilt}," +
            $"{methods},{dll},{pdb},{reference},{all:F3},{predicted:F3}");
    }
}

static void CheckRuntime(Product producer, Product[] consumers, string scenario, int round)
{
    var context = new AssemblyLoadContext(null, isCollectible: true);
    try
    {
        context.LoadFromStream(new MemoryStream(producer.Pe));
        for (int i = 0; i < consumers.Length; i++)
        {
            var assembly = context.LoadFromStream(new MemoryStream(consumers[i].Pe));
            int read = scenario == "overload" ? round + 2 : 1;
            int shared = scenario == "shared" ? 100 + round : 10;
            int local = i != 0 ? i : scenario == "sparse" ? 100 + round : 1;
            for (int j = 0; j < 50; j++)
            {
                var type = assembly.GetType($"C{i}_{j}", throwOnError: true)!;
                if ((int)type.GetMethod("Run")!.Invoke(null, null)! != read + shared + local)
                {
                    throw new InvalidDataException($"Stale runtime value: {scenario}, {type.Name}.");
                }
            }
        }
    }
    finally
    {
        context.Unload();
    }
}

void CheckGenerator()
{
    var next = Producer("public static int Extra() => 1;");
    var (trees, index, _) = libraries[0];
    var before = Generated(baseline);
    var after = Generated(Emit(next));
    if (index.Predict(LookupIndex.Changes(original, next)) || ChangedMethods(before.Pe, after.Pe) != 1)
    {
        throw new InvalidDataException("Expected a generated method change invisible to consumer lookups.");
    }
    Console.Error.WriteLine("Generator negative control: lookup-only prediction missed one changed method. Do not skip generators.");

    Product Generated(Product producer)
    {
        var input = Library("Generated", trees, producer);
        var driver = CSharpGeneratorDriver.Create(new CountMethodsGenerator());
        driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        if (!diagnostics.IsEmpty)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, diagnostics));
        }
        return Emit((CSharpCompilation)output);
    }
}

void CheckDiagnostics()
{
    var next = Producer("""[System.Obsolete("Not supported", true)] public static int Read(int x) => x;""");
    var product = Emit(next);
    var changes = LookupIndex.Changes(original, next);
    int errors = 0;
    foreach (var (trees, index, _) in libraries)
    {
        var diagnostics = Library("Oracle", trees, product).GetDiagnostics();
        if (!index.Predict(changes) || !diagnostics.Any(d => d.Id == "CS0619"))
        {
            throw new InvalidDataException("Missed an error from a newly preferred overload.");
        }
        errors += diagnostics.Count(d => d.Id == "CS0619");
    }
    Console.Error.WriteLine($"Predicted all consumers affected by the obsolete overload: {errors} CS0619 diagnostics.");
}

CSharpCompilation Producer(string extra, int shared = 10, int local = 1)
{
    var constants = string.Join("\n", Enumerable.Range(0, 16).Select(i => $"public const int K{i} = {(i == 0 ? local : i)};"));
    var tree = Parse("Producer.cs", $$"""
        public static class Api
        {
            public static int Read(long value) => (int)value;
            public static void Add(this System.Collections.IEnumerable items, long value) { }
            public const int Shared = {{shared}};
            {{constants}}
            {{extra}}
        }
        """);
    return CSharpCompilation.Create("Producer", [tree], framework, options);
}

CSharpCompilation Library(string name, SyntaxTree[] trees, Product producer) =>
    CSharpCompilation.Create(name, trees, [.. framework, MetadataReference.CreateFromImage(producer.Reference, filePath: "Producer.dll")], options);

static SyntaxTree Parse(string path, string text) => CSharpSyntaxTree.ParseText(text, path: path, encoding: Encoding.UTF8);

Product Emit(CSharpCompilation compilation)
{
    using var pe = new MemoryStream();
    using var pdb = new MemoryStream();
    using var reference = new MemoryStream();
    var result = compilation.Emit(pe, pdb, metadataPEStream: reference, options: emit);
    if (!result.Success)
    {
        throw new InvalidDataException(string.Join(Environment.NewLine, result.Diagnostics));
    }
    return new(pe.ToArray(), pdb.ToArray(), reference.ToArray(), result.Diagnostics.Select(d => d.ToString()).ToArray());
}

static int ChangedMethods(byte[] before, byte[] after)
{
    using var a = new PEReader(new MemoryStream(before));
    using var b = new PEReader(new MemoryStream(after));
    var oldReader = a.GetMetadataReader();
    var newReader = b.GetMetadataReader();
    int changed = 0;
    foreach (var handle in oldReader.MethodDefinitions)
    {
        var oldBody = a.GetMethodBody(oldReader.GetMethodDefinition(handle).RelativeVirtualAddress);
        var newBody = b.GetMethodBody(newReader.GetMethodDefinition(handle).RelativeVirtualAddress);
        if (!oldBody.GetILContent().AsSpan().SequenceEqual(newBody.GetILContent().AsSpan()))
        {
            changed++;
        }
    }
    return changed;
}

internal sealed record Product(byte[] Pe, byte[] Pdb, byte[] Reference, string[] Diagnostics);

internal sealed class CountMethodsGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterSourceOutput(context.CompilationProvider, (output, compilation) =>
        {
            int count = compilation.GetTypeByMetadataName("Api")!.GetMembers().OfType<IMethodSymbol>().Count();
            output.AddSource("Generated.cs", $"public static class Generated {{ public static int Count() => {count}; }}");
        });
    }
}
