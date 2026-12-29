// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace IncrementalBuild;

internal static class EligibilityChecks
{
    public static void CheckCentralVersions(Workload app)
    {
        string settings = Path.Combine(app.Root, "Directory.Packages.props");
        string probe = Path.Combine(Path.GetDirectoryName(app.Entry)!, "Central.csproj");
        File.WriteAllText(probe, """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><PackageReference Include="Example.Library" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(settings, """
            <Project>
              <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
              <ItemGroup><PackageVersion Include="Example.Library" Version="1.2.3" /></ItemGroup>
            </Project>
            """);
        if (ProjectGraph.Read(probe) != null || ProjectGraph.Read(probe, allowPackages: true) is not [{ HasPackages: true }])
        {
            throw new InvalidDataException("A central version must require package opt-in.");
        }
        string shadow = Path.Combine(Path.GetDirectoryName(app.Entry)!, "Directory.Packages.props");
        File.WriteAllText(shadow, "<Project><Import Project=\"Custom.props\" /></Project>");
        if (ProjectGraph.Read(probe, allowPackages: true) != null)
        {
            throw new InvalidDataException("Unsupported nearer settings must not resolve from a parent.");
        }
        File.Delete(shadow);
        File.Delete(settings);
        File.Delete(probe);
    }

    public static void Run(Workload app, Session session)
    {
        string folder = Path.GetDirectoryName(app.Entry)!;
        string probe = Path.Combine(folder, "Probe.csproj");
        foreach (string include in new[] { "App.csproj", "../Shared/$(Unknown)/../Shared.csproj",
            "../Shared/%(Identity)/../Shared.csproj", "../Shared/A;B/../Shared.csproj" })
        {
            File.WriteAllText(probe, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup><ProjectReference Include="{include}" /></ItemGroup>
                </Project>
                """);
            if (ProjectGraph.Read(probe) != null)
            {
                throw new InvalidDataException($"Accepted unsupported ProjectReference: {include}");
            }
        }
        File.Delete(probe);

        string source = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "Resources")).FullName, "Messages.cs");
        string resource = Path.ChangeExtension(source, ".resx");
        File.WriteAllText(resource, """<root><data name="Key"><value>Hello</value></data></root>""");
        foreach (string name in new[] { "Initial", "Renamed" })
        {
            File.WriteAllText(source, $"namespace Example; public class {name} {{ }}");
            session.Request("fallback");
            using var assembly = new PEReader(File.OpenRead(Path.Combine(app.Output, "App.dll")));
            MetadataReader metadata = assembly.GetMetadataReader();
            if (!metadata.ManifestResources.Any(handle =>
                metadata.GetString(metadata.GetManifestResource(handle).Name) == $"Example.{name}.resources"))
            {
                throw new InvalidDataException($"Missing resource for Example.{name}.");
            }
        }
        File.Delete(resource);
        File.Delete(source);
    }
}
