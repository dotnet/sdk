// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.TestApp;

public static class Program
{
    public static Task<int> Main(string[] args)
        => args is [ProgramStatusTestApp.Command, .. string[] programStatusArgs]
            ? Task.FromResult(ProgramStatusTestApp.Run(programStatusArgs))
            : RunApiTestApp.RunAsync();
}
