// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;

internal static class QueryGraph
{
    public static string Create(string root, int width, bool content)
    {
        string Write(string name, string body)
        {
            string path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, name)).FullName, $"{name}.csproj");
            File.WriteAllText(path, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework></PropertyGroup>
                  {body}
                  <Target Name="CollectNativeReferences" DependsOnTargets="ResolveProjectReferences" Returns="@(NativeReference)" />
                </Project>
                """);
            return path;
        }
        Write("Shared", content ? """
            <ItemGroup>
              <Content Include="base.txt" TargetPath="assets/base.txt" CopyToOutputDirectory="PreserveNewest" />
            </ItemGroup>
            <Target Name="AddContent" BeforeTargets="AssignTargetPaths">
              <ItemGroup><Content Include="hook.txt" CopyToOutputDirectory="IfDifferent" /></ItemGroup>
            </Target>
            <Target Name="AddManifest" BeforeTargets="GetNativeManifest">
              <ItemGroup><ComputedApplicationManifest Include="native.manifest" /></ItemGroup>
            </Target>
            """ : "");
        var references = new List<string>();
        for (int i = 0; i < width; i++)
        {
            Write($"Lib{i}", $"""
                <ItemGroup>
                  <ProjectReference Include="../Shared/Shared.csproj" Edge="{i}" Private="{(!content || i != 0)}" />
                  <Content Include="local.txt" TargetPath="lib{i}.txt" CopyToOutputDirectory="Always" Condition="{content}" />
                </ItemGroup>
                """);
            references.Add($"<ProjectReference Include=\"../Lib{i}/Lib{i}.csproj\" />");
        }
        return Write("Root", $"<ItemGroup>{string.Join("", references)}</ItemGroup>");
    }
}
