// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Cryptography;

namespace IncrementalBuild;

internal static class Deployment
{
    internal static string SharedDirectory(string entry) =>
        Path.Combine(Path.GetDirectoryName(entry)!, "bin", "BuildLab");

    internal static string[] LayoutOptions(string entry, bool commonOutput) => commonOutput
        ? ["-p:UseCommonOutputDirectory=true", $"-p:OutDir={SharedDirectory(entry)}{Path.DirectorySeparatorChar}"]
        : [];

    internal static void Replace(string source, string destination)
    {
        string temp = destination + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(source, temp);
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal static byte[] Digest(string path)
    {
        using var file = File.OpenRead(path);
        return SHA256.HashData(file);
    }
}
