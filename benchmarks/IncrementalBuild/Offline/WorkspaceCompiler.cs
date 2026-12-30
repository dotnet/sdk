// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CompilerServer;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal sealed record Unit(string Name, string Directory, string[] Arguments);

internal sealed class WorkspaceState(string roslyn, IAnalyzerAssemblyLoaderInternal loader)
{
    private readonly ConcurrentDictionary<string, Lazy<(ImmutableArray<DiagnosticAnalyzer>, ImmutableArray<ISourceGenerator>, DiagnosticInfo[])>> _extensions = new();
    public string Roslyn { get; } = roslyn;
    public IAnalyzerAssemblyLoaderInternal Loader { get; } = loader;

    public (ImmutableArray<DiagnosticAnalyzer>, ImmutableArray<ISourceGenerator>, DiagnosticInfo[]) Extensions(
        string key, Func<(ImmutableArray<DiagnosticAnalyzer>, ImmutableArray<ISourceGenerator>, DiagnosticInfo[])> create) =>
        _extensions.GetOrAdd(key, _ => new(create)).Value;
}

internal sealed class WorkspaceCompiler(WorkspaceState state, Unit unit, bool alone) : CSharpCompiler(
    CSharpCommandLineParser.Default, null, alone ? unit.Arguments : [.. unit.Arguments, "/parallel-"],
    new BuildPaths(state.Roslyn, unit.Directory, null, Path.GetTempPath()), null, state.Loader)
{
    internal override Func<string, MetadataReferenceProperties, PortableExecutableReference> GetMetadataProvider() =>
        CompilerServerHost.SharedAssemblyReferenceProvider;

    // The IDE already shares analyzer instances between projects.
    protected override void ResolveAnalyzersFromArguments(List<DiagnosticInfo> diagnostics, CommonMessageProvider messageProvider,
        CompilationOptions compilationOptions, bool skipAnalyzers, out ImmutableArray<DiagnosticAnalyzer> analyzers,
        out ImmutableArray<ISourceGenerator> generators)
    {
        string key = $"{skipAnalyzers}|{string.Join('|', Arguments.AnalyzerReferences.Select(r => Path.GetFullPath(r.FilePath, unit.Directory)))}";
        (analyzers, generators, var errors) = state.Extensions(key, () =>
        {
            List<DiagnosticInfo> found = [];
            base.ResolveAnalyzersFromArguments(found, messageProvider, compilationOptions, skipAnalyzers, out var a, out var g);
            return (a, g, [.. found]);
        });
        diagnostics.AddRange(errors);
    }
}
