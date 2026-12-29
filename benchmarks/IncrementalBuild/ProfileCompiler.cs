// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace IncrementalBuild;

// Never attach to a compiler server shared with other users or builds.
internal sealed class ProfileCompiler(string directory) : IDisposable
{
    private Process? _server;
    private readonly string _log = Path.Combine(directory, "server.log");
    public string Pipe { get; } = "build-lab-" + Guid.NewGuid().ToString("N");
    public int Id => (_server ?? throw new InvalidOperationException("Compiler has not started.")).Id;

    public void Start()
    {
        _server = Process.Start(new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            ArgumentList = { CompilerHost.ServerPath, $"-pipename:{Pipe}", "-timeout:120", $"-log:{_log}" }
        })!;
        var wait = Stopwatch.StartNew();
        while (!File.Exists(_log) || !File.ReadLines(_log).Any(l => l.Contains($"waiting for connections '{Pipe}'")))
        {
            if (_server.WaitForExit(25) || wait.Elapsed.TotalSeconds > 15)
            {
                throw new InvalidOperationException("The private compiler did not become ready. Check SDK and server.log.");
            }
        }
    }

    public void Shutdown(int expected)
    {
        using var stop = Process.Start(new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            ArgumentList = { CompilerHost.ServerPath, $"-pipename:{Pipe}", "-shutdown" }
        })!;
        if (!stop.WaitForExit(15000))
        {
            stop.Kill();
            throw new TimeoutException("Private compiler shutdown timed out.");
        }
        if (stop.ExitCode != 0 || !_server!.WaitForExit(15000) || _server.ExitCode != 0)
        {
            throw new InvalidOperationException("Private compiler shutdown failed.");
        }
        int completed = File.ReadLines(_log).Count(l => l.Contains(": Writing Completed response for "));
        if (completed != expected)
        {
            throw new InvalidDataException($"Private compiler completed {completed} requests; expected {expected}.");
        }
    }

    public void Dispose()
    {
        if (_server != null)
        {
            if (!_server.HasExited)
            {
                _server.Kill();
                _server.WaitForExit();
            }
            _server.Dispose();
        }
    }
}
