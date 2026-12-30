// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

// Times ordinary `dotnet build` commands under different JIT settings. MSBuild
// and the compiler server get separate settings so the effect can be attributed.
if (args.Length != 6)
{
    throw new ArgumentException("Expected SDK, scratch directory, fresh or warm, project count, rounds and variants.");
}

string sdk = args[0], scratch = Directory.CreateDirectory(args[1]).FullName, scenario = args[2];
int projects = int.Parse(args[3]), rounds = int.Parse(args[4]);
string[] variants = args[5].Split(',');
string dotnet = Path.GetFullPath(Path.Combine(sdk, "..", "..", "dotnet"));
string server = Path.Combine(sdk, "Roslyn", "bincore", "VBCSCompiler.dll");
string root = Path.Combine(scratch, "work"), framework = $"net{Environment.Version.Major}.0";
int libraries = projects - 2;
if (libraries < 1 || scenario is not ("fresh" or "warm"))
{
    throw new ArgumentException("Expected at least three projects and a fresh or warm scenario.");
}

Create();
Console.WriteLine("scenario,projects,round,position,variant,step,iteration,ms");
for (int round = 1; round <= rounds; round++)
{
    for (int position = 0; position < variants.Length; position++)
    {
        string variant = variants[(position + round - 1) % variants.Length];
        var (build, compiler) = Settings(variant);
        string id = $"tiering-{Environment.ProcessId}-{round}-{position}";
        // The salt keeps reusable MSBuild nodes private to this run.
        build["MSBUILDNODEHANDSHAKESALT"] = id;
        Clean();
        using var host = Start(compiler, [server, $"-pipename:{id}"]);
        Thread.Sleep(1000);
        try
        {
            Edit(1);
            Step("fresh", 0, 11);
            if (scenario == "warm")
            {
                for (int i = 1; i <= 12; i++)
                {
                    Step("noop", i, 11);
                }
                for (int i = 1; i <= 6; i++)
                {
                    int value = i % 2 + 1;
                    Edit(value);
                    Step("edit", i, 10 + value);
                }
            }
        }
        finally
        {
            if (scenario == "warm")
            {
                Run(build, ["build-server", "shutdown", "--msbuild"]);
            }
            Run([], [server, "-shutdown", $"-pipename:{id}"]);
            host.WaitForExit();
        }

        void Step(string step, int iteration, int answer)
        {
            long start = Stopwatch.GetTimestamp();
            Run(build, ["build", Path.Combine(root, "App", "App.csproj"), "--tl:off", "-v:q",
                $"-nr:{(scenario == "warm" ? "true" : "false")}", $"-p:SharedCompilationId={id}"]);
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            string actual = Run([], [Path.Combine(root, "App", "bin", "Debug", framework, "App.dll")]).Trim();
            if (actual != (libraries * answer).ToString())
            {
                throw new InvalidDataException($"{variant} {step}: unexpected answer {actual}.");
            }
            Console.WriteLine($"{scenario},{projects},{round},{position},{variant},{step},{iteration},{elapsed:F0}");
        }
    }
}

static (Dictionary<string, string> Build, Dictionary<string, string> Compiler) Settings(string variant)
{
    return variant switch
    {
        "on" => (On(), On()),
        "off" => (Off(), Off()),
        "msbuild-off" => (Off(), On()),
        "compiler-off" => (On(), Off()),
        "optimized" => (Optimized(), Optimized()),
        _ => throw new ArgumentException($"Unknown variant {variant}.")
    };

    static Dictionary<string, string> On() => new() { ["DOTNET_TieredPGO"] = "1" };
    static Dictionary<string, string> Off() => new() { ["DOTNET_TieredPGO"] = "0" };
    // Keeps profiling, but in optimized rather than unoptimized code.
    static Dictionary<string, string> Optimized() => new()
    {
        ["DOTNET_TieredPGO"] = "1",
        ["DOTNET_TieredPGO_InstrumentedTierAlwaysOptimized"] = "1"
    };
}

Process Start(Dictionary<string, string> settings, string[] arguments)
{
    var start = new ProcessStartInfo(dotnet, arguments) { WorkingDirectory = scratch, RedirectStandardOutput = true };
    // probe.sh sets these to load MSBuild in process; an ordinary build doesn't have them.
    foreach (string name in new[] { "MSBUILD_EXE_PATH", "MSBuildSDKsPath", "MSBuildExtensionsPath" })
    {
        start.Environment.Remove(name);
    }
    start.Environment["DOTNET_CLI_HOME"] = Path.Combine(scratch, "home");
    foreach (var (name, value) in settings)
    {
        start.Environment[name] = value;
    }
    return Process.Start(start)!;
}

string Run(Dictionary<string, string> settings, string[] arguments)
{
    using var process = Start(settings, arguments);
    string output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output
        : throw new InvalidDataException($"dotnet {string.Join(' ', arguments)} exited {process.ExitCode}: {output}");
}

void Clean()
{
    foreach (string project in Directory.GetDirectories(root))
    {
        foreach (string output in new[] { "bin", "obj" }.Select(o => Path.Combine(project, o)).Where(Directory.Exists))
        {
            Directory.Delete(output, recursive: true);
        }
    }
}

void Edit(int value) => File.WriteAllText(Path.Combine(root, "Shared", "Value.cs"),
    $"public static class Value {{ public const int K = 10; public static int Read() => {value}; }}");

void Create()
{
    string[] names = [.. Enumerable.Range(0, libraries).Select(i => $"Library{i}")];
    Project("Shared", "", []);
    for (int i = 0; i < libraries; i++)
    {
        Project(names[i], "", ["Shared"]);
        File.WriteAllText(Path.Combine(root, names[i], $"C{i}.cs"),
            $"public static class C{i} {{ public static int F() => Value.Read() + Value.K; }}");
    }
    Project("App", "<OutputType>Exe</OutputType>", names);
    File.WriteAllText(Path.Combine(root, "App", "Program.cs"),
        $"System.Console.WriteLine({string.Join("+", Enumerable.Range(0, libraries).Select(i => $"C{i}.F()"))});");

    void Project(string name, string properties, string[] references)
    {
        string directory = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        string items = string.Concat(references.Select(r => $"<ProjectReference Include=\"../{r}/{r}.csproj\" />"));
        File.WriteAllText(Path.Combine(directory, name + ".csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{properties}<TargetFramework>{framework}</TargetFramework></PropertyGroup><ItemGroup>{items}</ItemGroup></Project>
            """);
    }
}
