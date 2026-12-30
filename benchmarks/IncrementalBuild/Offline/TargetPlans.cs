// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Build.Construction;
using Microsoft.Build.Evaluation;

if (args.Length != 1 || !int.TryParse(args[0], out int projects) || projects < 1)
{
    throw new ArgumentException("Expected a positive project count.");
}

string root = Directory.CreateTempSubdirectory("target-plans-").FullName;
try
{
    using var collection = new ProjectCollection();
    string session = Guid.NewGuid().ToString("D");
    var restore = new Dictionary<string, string> { ["MSBuildIsRestoring"] = "True", ["MSBuildRestoreSessionId"] = session };
    var inner = new Dictionary<string, string>(restore) { ["ExcludeRestorePackageImports"] = "true" };
    TargetRegistrationPlan? plan = null;
    int evaluations = 0, hits = 0, declarations = 0, overrides = 0, hooks = 0;
    for (int i = 0; i < projects; i++)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, $"P{i}")).FullName, $"P{i}.csproj");
        File.WriteAllText(path, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        if (i == 0)
        {
            Evaluate(path, restore);
        }

        Evaluate(path, inner);
        Evaluate(path, new());
    }

    Console.WriteLine("evaluations,plan_hits,declarations,overrides,active,with_hooks");
    Console.WriteLine($"{evaluations},{hits},{declarations},{overrides},{declarations - overrides},{hooks}");

    // Model an import appearing between evaluations. This does not execute NuGet.
    string entry = Path.Combine(root, "P0", "P0.csproj");
    string obj = Directory.CreateDirectory(Path.Combine(root, "P0", "obj")).FullName;
    File.WriteAllText(Path.Combine(obj, "P0.csproj.nuget.g.targets"), """
        <Project>
          <Target Name="GeneratedByProbe" BeforeTargets="Build" />
        </Project>
        """);
    int previousHits = hits;
    collection.UnloadAllProjects();
    var changed = Evaluate(entry, new());
    if (hits != previousHits || !changed.Targets.ContainsKey("GeneratedByProbe"))
    {
        throw new InvalidDataException("New target did not invalidate the declaration plan.");
    }

    Console.Error.WriteLine("New generated target: plan miss; target visible.");

    Project Evaluate(string file, Dictionary<string, string> globals)
    {
        var project = new Project(file, globals, null, collection);
        var elements = project.GetLogicalProject().OfType<ProjectTargetElement>().ToList();
        if (plan != null && plan.Matches(elements))
        {
            hits++;
        }
        else
        {
            plan = new TargetRegistrationPlan(elements);
        }

        // Compare with last-declaration ordering, not target dictionary enumeration.
        var last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < elements.Count; i++)
        {
            string name = elements[i].Name;
            if (plan.Overrides(i) != last.ContainsKey(name))
            {
                throw new InvalidDataException("Override decision differs.");
            }
            last[name] = i;
        }

        if (!Enumerable.Range(0, elements.Count).Where(plan.IsActive).SequenceEqual(last.Values.Order()) ||
            !project.Targets.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(last.Keys))
        {
            throw new InvalidDataException("Active targets differ.");
        }

        evaluations++;
        declarations += elements.Count;
        overrides += elements.Count - last.Count;
        hooks += project.Targets.Values.Count(t => t.BeforeTargets.Length + t.AfterTargets.Length != 0);
        return project;
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}
