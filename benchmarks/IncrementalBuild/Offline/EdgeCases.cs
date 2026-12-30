// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// Unusual but legal projects. Each must build exactly like dotnet build or be
// handed to it. Being refused is slow; being different is a bug.
internal sealed partial class ShapeCheck
{
    private int EdgeCases(string only)
    {
        const string library = "Library0/Library0.csproj";
        List<(string Name, Action Change)> cases =
        [
            ("upper-case source extension", () => Write("Library0/Extra.CS", "class Extra { }")),
            ("source order", () =>
            {
                foreach (string name in new[] { "b", "A", "_x", "a-b", "a.b", "Z", "a/b", "a/A", "B/a", "a-b/c", "a.b/c", "Ab/c", "a/z/q", "a b" })
                {
                    Write($"Library0/{name}.cs", $"class T{string.Concat(name.Select(c => char.IsLetter(c) ? $"{c}" : $"_{(int)c}"))} {{ }}");
                }
            }),
            ("sources that differ by case", () => { Write("Library0/a.cs", "class A1 { }"); Write("Library0/A.cs", "class A2 { }"); }),
            ("upper-case Obj folder", () => Write("Library0/Obj/X.cs", "broken")),
            ("configuration set in the environment", () => _extra["Configuration"] = "Release"),
            ("excludes set in the environment", () => { _extra["DefaultItemExcludes"] = "skip/**"; Write("Library0/skip/S.cs", "class S { }"); }),
            ("solution folder in a shared setting", () => Write("Directory.Build.props", "<Project><PropertyGroup><Description>$(SolutionDir)</Description></PropertyGroup></Project>")),
            ("configuration in a shared setting", () => Write("Directory.Build.props", "<Project><PropertyGroup><configuration>Release</configuration></PropertyGroup></Project>")),
            ("condition on the configuration", () => Write("Directory.Build.props", "<Project><PropertyGroup Condition=\"'$(Configuration)' == ''\"><Description>none</Description></PropertyGroup></Project>")),
            ("hidden folder and file", () => { Write("Library0/.hidden/X.cs", "broken"); Write("Library0/.x.cs", "class Hidden { }"); }),
            ("bin and obj below a folder", () => { Write("Library0/sub/obj/X.cs", "class X1 { }"); Write("Library0/sub/bin/Y.cs", "class Y1 { }"); }),
            ("linked folder", () => { Write("elsewhere/L.cs", "class L { }"); Directory.CreateSymbolicLink(Path.Combine(_root, "Library0/linked"), "../elsewhere"); }),
            ("linked file", () => { Write("elsewhere/L.cs", "class L { }"); File.CreateSymbolicLink(Path.Combine(_root, "Library0/L.cs"), "../elsewhere/L.cs"); }),
            ("folder link that loops", () => Directory.CreateSymbolicLink(Path.Combine(_root, "Library0/loop"), ".")),
            ("semicolon in a file name", () => Write("Library0/a;b.cs", "class Semi { }")),
            ("percent in a file name", () => Write("Library0/a%20b.cs", "class Percent { }")),
            ("property syntax in a file name", () => Write("Library0/$(Name).cs", "class Dollar { }")),
            ("hash in a file name", () => Write("Library0/#a.cs", "class Hash { }")),
            ("quote in a file name", () => Write("Library0/a\"b.cs", "class Quote { }")),
            ("comma in a file name", () => Write("Library0/a,b.cs", "class Comma { }")),
            ("accent in a file name", () => Write("Library0/é.cs", "class Accent { }")),
            ("project without sources", () => { Write("Library0/C0.cs", ""); File.Delete(Path.Combine(_root, "Library0/C0.cs")); Write("App/Program.cs", "System.Console.WriteLine(11);"); }),
            ("project named like a stand-in", () => Rename("Library0", "Shape000x")),
            ("folder named differently", () => { Directory.Move(Path.Combine(_root, "Library0"), Path.Combine(_root, "elsewhere")); Edit("App/App.csproj", "../Library0/", "../elsewhere/"); }),
            ("long project name", () => Rename("Library0", "A.Rather.Long.Project.Name.That.Keeps.Going.For.Quite.A.While.Longer")),
            ("reference listed twice", () => Edit("App/App.csproj", "<ItemGroup>", "<ItemGroup><ProjectReference Include=\"../Library0/Library0.csproj\" />")),
            ("backslashes in a reference", () => Edit("App/App.csproj", "../Library0/", "..\\Library0\\")),
            ("byte order mark and CRLF", () => File.WriteAllText(Path.Combine(_root, library), File.ReadAllText(Path.Combine(_root, library)).Replace("><", ">\r\n<"), new System.Text.UTF8Encoding(true))),
            ("comment in a project", () => Edit(library, "<PropertyGroup>", "<!-- Library0 --><PropertyGroup><!-- note -->")),
            ("compiler warning", () => Write("Library0/W.cs", "class W { void F() { int unused; } }")),
            ("accent in a shared setting", () => Write("Directory.Build.props", "<Project><PropertyGroup><Company>Société</Company></PropertyGroup></Project>")),
            ("shared sources left out", () => { Write("Library0/skip/S.cs", "broken"); Write("Directory.Build.props", "<Project><PropertyGroup><DefaultItemExcludes>$(DefaultItemExcludes);skip/**</DefaultItemExcludes></PropertyGroup></Project>"); }),
            ("project named by a shared source rule", () => { Write("Library0/C0.Generated.cs", "broken"); Write("Directory.Build.props", "<Project><PropertyGroup><DefaultItemExcludes>$(DefaultItemExcludes);**/*.Generated.cs</DefaultItemExcludes></PropertyGroup></Project>"); }),
            ("leftover stand-in folder", () => Write(".shapes/note.txt", "")),
        ];
        foreach (string property in new[]
        {
            "DefaultItemExcludes>skip/**", "EnableDefaultCompileItems>false", "EnableDefaultItems>false", "Version>2.3.4-beta", "OutputPath>out/", "BaseOutputPath>out/", "BaseIntermediateOutputPath>tmp/", "IntermediateOutputPath>tmp/",
            "AppendTargetFrameworkToOutputPath>false", "Deterministic>false", "DebugType>embedded", "DebugType>none", "DebugSymbols>false", "ProduceReferenceAssembly>false", "Configuration>Release", "Optimize>true", "PlatformTarget>x64",
            "RuntimeIdentifier>linux-x64", "InvariantGlobalization>true", "ImplicitUsings>enable", "Nullable>enable", "NoWarn>CS0168", "TreatWarningsAsErrors>true", "DocumentationFile>doc.xml", "DocumentationFile>bin/doc.xml", "DocumentationFile>../doc.xml", "Copyright>© Library", "Description>a;b", "Authors>A &amp; B",
            "EmitCompilerGeneratedFiles>true", "UseAppHost>false", "CopyLocalLockFileAssemblies>true", "IsPackable>false", "PackageId>Other", "DefineConstants>ONE;TWO", "EnforceCodeStyleInBuild>true", "AnalysisLevel>latest-all", "UseArtifactsOutput>true",
            "RollForward>Major", "SatelliteResourceLanguages>en", "DisableImplicitFrameworkReferences>true", "PathMap>/a=/b", "ErrorLog>log.sarif", "ErrorLog>obj/log.sarif", "PublishTrimmed>true", "RestorePackagesWithLockFile>true", "Features>strict"
        })
        {
            string name = property[..property.IndexOf('>')];
            cases.Add(($"<{property}", () =>
            {
                Write("Library0/skip/S.cs", "class Skip { }");
                Edit(library, "</PropertyGroup>", $"<{property}</{name}></PropertyGroup>");
            }));
        }

        HashSet<string> before = [];
        int wrong = 0, refused = 0, same = 0;
        foreach (var (name, change) in cases.Where(c => c.Name.Contains(only)))
        {
            var (entry, _) = Create("flat", 3);
            change();
            before = [.. Files()];
            var (expectedExit, expectedOutput) = Execute("stock", entry);
            var expected = Written();
            Clean();
            foreach (string file in Files().Except(before))
            {
                File.Delete(file);
            }
            var (exit, output) = Execute("shapes", entry);
            _extra.Clear();
            string result;
            if (output.Contains("internal error"))
            {
                wrong++;
                result = $"WRONG: {Regex.Match(output, "internal error.*").Value}";
            }
            else if (output.Contains("using dotnet build"))
            {
                refused++;
                result = $"refused: {Regex.Match(output, "because (.{0,900})").Groups[1].Value}";
            }
            else
            {
                var actual = Written();
                List<string> differences = [];
                if (exit != 0 != (expectedExit != 0))
                {
                    differences.Add($"exit {exit} instead of {expectedExit}");
                }
                if (expectedExit == 0)
                {
                    differences.AddRange(expected.Keys.Union(actual.Keys).Where(f => !f.EndsWith(".assets.cache") && !f.EndsWith(".AssemblyReference.cache"))
                        .Where(f => !expected.TryGetValue(f, out var a) || !actual.TryGetValue(f, out var b) || !a.AsSpan().SequenceEqual(b))
                        .Select(f => (expected.ContainsKey(f) ? actual.ContainsKey(f) ? "different " : "missing " : "extra ") + f));
                }
                string[] left = Diagnostics(expectedOutput), right = Diagnostics(output);
                differences.AddRange(left.Except(right).Select(d => $"not reported {d}").Concat(right.Except(left).Select(d => $"only here {d}")));
                (same, wrong) = differences.Count == 0 ? (same + 1, wrong) : (same, wrong + 1);
                result = differences.Count == 0 ? $"same, {expected.Count} files{(expectedExit == 0 ? "" : ", both fail")}" : $"WRONG: {differences.Count}: {string.Join("; ", differences.Order().Take(4))}";
            }
            Console.WriteLine($"{name}: {result}");
        }
        Console.WriteLine($"edge cases {same + refused + wrong}, same {same}, refused {refused}, wrong {wrong}");
        return wrong;

        IEnumerable<string> Files() => Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, MaxRecursionDepth = 12 });

        // Everything a build adds, including files outside bin and obj.
        Dictionary<string, byte[]> Written()
        {
            var files = Snapshot();
            foreach (string file in Files().Except(before))
            {
                files.TryAdd(Path.GetRelativePath(_root, file), File.ReadAllBytes(file));
            }
            return files;
        }

        static string[] Diagnostics(string output) => [.. Regex.Matches(output, @"([^/\s]+\(\d+,\d+\)): ((?:warning|error) \w+)").Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value}").Distinct()];

        void Write(string file, string text)
        {
            string path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        void Edit(string file, string from, string to)
        {
            string text = File.ReadAllText(Path.Combine(_root, file));
            Write(file, text.Contains(from) ? text.Replace(from, to) : throw new InvalidOperationException($"{file} doesn't contain {from}"));
        }

        void Rename(string from, string to)
        {
            Directory.Move(Path.Combine(_root, from), Path.Combine(_root, to));
            File.Move(Path.Combine(_root, to, from + ".csproj"), Path.Combine(_root, to, to + ".csproj"));
            Edit("App/App.csproj", $"../{from}/{from}.csproj", $"../{to}/{to}.csproj");
        }
    }
}
