// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Microsoft.NET.Sdk.Razor.ApplicationPartsGenerator;

/// <summary>
/// Finds the referenced assemblies that reference MVC, directly or transitively.
/// </summary>
/// <remarks>
/// Mirrors <c>Microsoft.AspNetCore.Razor.Tasks.ReferenceResolver</c>, which the MSBuild target still uses for F#.
/// Assembly references are read from the metadata the compiler was given, which for project references
/// in a command-line build is the reference assembly rather than the implementation assembly.
/// </remarks>
internal static class MvcApplicationPartsResolver
{
    // Keep in sync with the _MvcAssemblyName items in Microsoft.NET.Sdk.Razor.MvcApplicationPartsDiscovery.targets.
    internal static readonly ImmutableHashSet<string> MvcAssemblyNames = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "Microsoft.AspNetCore.Mvc",
        "Microsoft.AspNetCore.Mvc.Abstractions",
        "Microsoft.AspNetCore.Mvc.ApiExplorer",
        "Microsoft.AspNetCore.Mvc.Core",
        "Microsoft.AspNetCore.Mvc.Cors",
        "Microsoft.AspNetCore.Mvc.DataAnnotations",
        "Microsoft.AspNetCore.Mvc.Formatters.Json",
        "Microsoft.AspNetCore.Mvc.Formatters.Xml",
        "Microsoft.AspNetCore.Mvc.Localization",
        "Microsoft.AspNetCore.Mvc.NewtonsoftJson",
        "Microsoft.AspNetCore.Mvc.Razor",
        "Microsoft.AspNetCore.Mvc.RazorPages",
        "Microsoft.AspNetCore.Mvc.TagHelpers",
        "Microsoft.AspNetCore.Mvc.ViewFeatures");

    /// <summary>
    /// Returns the names of the referenced assemblies that reference MVC, in reference order.
    /// </summary>
    public static ImmutableArray<string> Resolve(ImmutableArray<ReferenceInfo> references, CancellationToken cancellationToken)
    {
        var lookup = new Dictionary<string, ReferenceInfo>(StringComparer.Ordinal);
        foreach (ReferenceInfo reference in references)
        {
            lookup[reference.Name] = reference;
        }

        var classifications = new Dictionary<string, Classification>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ImmutableArray<string>.Builder applicationParts = ImmutableArray.CreateBuilder<string>();

        foreach (ReferenceInfo reference in references)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Classify(reference.Name) == Classification.ReferencesMvc && seen.Add(reference.Name))
            {
                applicationParts.Add(reference.Name);
            }
        }

        return applicationParts.ToImmutable();

        Classification Classify(string name)
        {
            if (classifications.TryGetValue(name, out Classification classification))
            {
                return classification;
            }

            // Record a value first to short-circuit cycles.
            classifications[name] = Classification.Unknown;

            if (MvcAssemblyNames.Contains(name))
            {
                classification = Classification.IsMvc;
            }
            else if (!lookup.TryGetValue(name, out ReferenceInfo? reference))
            {
                // Not referenced by this project, so the name is all we can go on.
                classification = Classification.DoesNotReferenceMvc;
            }
            else
            {
                classification = Classification.DoesNotReferenceMvc;
                foreach (string referenceName in reference.ReferencedAssemblyNames)
                {
                    Classification referenceClassification = Classify(referenceName);
                    if (referenceClassification is Classification.IsMvc or Classification.ReferencesMvc)
                    {
                        classification = Classification.ReferencesMvc;
                        break;
                    }
                }
            }

            Debug.Assert(classification != Classification.Unknown);
            classifications[name] = classification;
            return classification;
        }
    }

    private enum Classification
    {
        Unknown,
        DoesNotReferenceMvc,
        ReferencesMvc,
        IsMvc,
    }
}

/// <summary>
/// The name of a referenced assembly and the names of the assemblies it references.
/// </summary>
/// <remarks>
/// Compares by value, so the generator pipeline treats a reference as unchanged when it is replaced by
/// an equivalent one.
/// </remarks>
internal sealed class ReferenceInfo(string name, ImmutableArray<string> referencedAssemblyNames) : IEquatable<ReferenceInfo>
{
    public string Name { get; } = name;

    public ImmutableArray<string> ReferencedAssemblyNames { get; } = referencedAssemblyNames;

    public static ReferenceInfo? TryCreate(MetadataReference reference, CancellationToken cancellationToken)
    {
        switch (reference)
        {
            case PortableExecutableReference peReference when peReference.Properties.Kind == MetadataImageKind.Assembly:
                try
                {
                    if (peReference.GetMetadata() is AssemblyMetadata assemblyMetadata
                        && assemblyMetadata.GetModules() is { IsDefaultOrEmpty: false } modules)
                    {
                        MetadataReader reader = modules[0].GetMetadataReader();
                        if (reader.IsAssembly)
                        {
                            ImmutableArray<string>.Builder names = ImmutableArray.CreateBuilder<string>(reader.AssemblyReferences.Count);
                            foreach (AssemblyReferenceHandle handle in reader.AssemblyReferences)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                names.Add(reader.GetString(reader.GetAssemblyReference(handle).Name));
                            }

                            return new ReferenceInfo(reader.GetString(reader.GetAssemblyDefinition().Name), names.MoveToImmutable());
                        }
                    }
                }
                catch (Exception ex) when (ex is BadImageFormatException or IOException)
                {
                    // The compiler reports unreadable references.
                }

                return null;

            case CompilationReference compilationReference when compilationReference.Compilation.AssemblyName is { } assemblyName:
                // In the IDE, project references are in-memory compilations. They expose every assembly they
                // reference, rather than just the ones their emitted metadata would use.
                return new ReferenceInfo(
                    assemblyName,
                    compilationReference.Compilation.ReferencedAssemblyNames.Select(identity => identity.Name).ToImmutableArray());

            default:
                return null;
        }
    }

    public bool Equals(ReferenceInfo? other)
        => other is not null
            && StringComparer.Ordinal.Equals(Name, other.Name)
            && ReferencedAssemblyNames.SequenceEqual(other.ReferencedAssemblyNames, StringComparer.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as ReferenceInfo);

    // The name alone is a valid hash code, because equal values have equal names.
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Name);
}
