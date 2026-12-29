// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Microsoft.CodeAnalysis.BuildTasks;

namespace IncrementalBuild;

// The SDK's own task handles compiler-server protocol negotiation, diagnostics
// and tool fallback. Each task resolves relative paths in its own project.
internal sealed class CompilerHost(string project) : IBuildEngine
{
    private static readonly string s_directory = Path.GetFullPath(Path.Combine(
        System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "sdk",
        typeof(CompilerHost).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "CompilerSdkVersion").Value!, "Roslyn"));

    internal static string ServerPath => Path.Combine(s_directory, "bincore", "VBCSCompiler.dll");

    public static bool TryLoad(string compiler)
    {
        string task = Path.Combine(s_directory, "Microsoft.Build.Tasks.CodeAnalysis.dll");
        if (Path.GetFullPath(compiler) != Path.GetFullPath(Path.Combine(s_directory, "bincore", "csc.dll")) ||
            !File.Exists(task))
        {
            return false;
        }

        AssemblyLoadContext.Default.LoadFromAssemblyPath(task);
        return true;
    }

    public int Compile(string response)
    {
        var task = new Csc
        {
            BuildEngine = this,
            TaskEnvironment = TaskEnvironment.CreateWithProjectDirectoryAndEnvironment(Path.GetDirectoryName(project)!),
            NoConfig = true,
            NoLogo = true,
            ResponseFiles = [new TaskItem(response)],
            SharedCompilationId = Environment.GetEnvironmentVariable("BUILD_LAB_COMPILER_PIPE"),
            UseSharedCompilation = true
        };
        return task.Execute() ? 0 : 1;
    }

    public bool ContinueOnError => false;
    public int LineNumberOfTaskNode => 0;
    public int ColumnNumberOfTaskNode => 0;
    public string ProjectFileOfTaskNode => project;
    public void LogCustomEvent(CustomBuildEventArgs e) => Console.Error.WriteLine(e.Message);
    public void LogErrorEvent(BuildErrorEventArgs e) =>
        Console.Error.WriteLine($"{e.File}({e.LineNumber},{e.ColumnNumber}): error {e.Code}: {e.Message}");
    public void LogWarningEvent(BuildWarningEventArgs e) =>
        Console.Error.WriteLine($"{e.File}({e.LineNumber},{e.ColumnNumber}): warning {e.Code}: {e.Message}");
    public void LogMessageEvent(BuildMessageEventArgs e)
    {
        if (e.Importance == MessageImportance.High && e is not TaskCommandLineEventArgs)
        {
            Console.Error.WriteLine(e.Message);
        }
    }

    public bool BuildProjectFile(string projectFileName, string[] targetNames,
        IDictionary globalProperties, IDictionary targetOutputs) => throw new NotSupportedException();
}
