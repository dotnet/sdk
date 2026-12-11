// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Microsoft.DotNet.Cli.Commands;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.FileBasedPrograms;
using Microsoft.DotNet.ProjectTools;
using DirectiveArgumentKind = Microsoft.DotNet.FileBasedPrograms.CSharpDirective.DirectiveArgumentKind;

namespace Microsoft.DotNet.Cli.Run.Tests;

[TestClass]
public sealed class RunFileTests_Directives : RunFileTestBase
{
    private static IgnoredDirectiveTriviaSyntax GetDirectiveSyntax(SourceFile source)
        => (IgnoredDirectiveTriviaSyntax)CSharpSyntaxTree.ParseText(
            source.Text,
            CSharpParseOptions.Default.WithFeatures([new("FileBasedProgram", "true")]))
            .GetRoot().GetLeadingTrivia().Single(trivia => trivia.IsKind(SyntaxKind.IgnoredDirectiveTrivia)).GetStructure()!;

    [TestMethod]
    [DataRow("package", "Newtonsoft.Json@13.0.3 PrivateAssets=all", "Newtonsoft.Json|@|13.0.3|PrivateAssets|=|all", DirectiveArgumentKind.Name)]
    [DataRow("package", "Pkg PrivateAssets=all IncludeAssets=runtime", "Pkg|||PrivateAssets|=|all|IncludeAssets|=|runtime", DirectiveArgumentKind.Name)]
    [DataRow("sdk", "\"Microsoft.NET.Sdk\" @ \"1.0\"", "\"Microsoft.NET.Sdk\"|@|\"1.0\"", DirectiveArgumentKind.Name)]
    [DataRow("property", "Name = \"a b\"", "Name|=|\"a b\"", DirectiveArgumentKind.Name)]
    [DataRow("project", "\"../my project.csproj\" ReferenceOutputAssembly=false", "\"../my project.csproj\"|||ReferenceOutputAssembly|=|false", DirectiveArgumentKind.Value)]
    [DataRow("ref", "../lib.dll Aliases=Lib", "../lib.dll|||Aliases|=|Lib", DirectiveArgumentKind.Value)]
    [DataRow("include", "\"my files/*.cs\" Link=\"src/%(Filename)\"", "\"my files/*.cs\"|||Link|=|\"src/%(Filename)\"", DirectiveArgumentKind.Value)]
    [DataRow("exclude", "my files/*.cs", "my files/*.cs||", DirectiveArgumentKind.Value)]
    [DataRow("property", "Name = legacy value", "Name|=|legacy value", DirectiveArgumentKind.Name)]
    [DataRow("package", "Pkg@1.0 NotMetadata", "Pkg|@|1.0 NotMetadata", DirectiveArgumentKind.Name)]
    [DataRow("package", "Pkg@ Metadata=", "Pkg|@||Metadata|=|", DirectiveArgumentKind.Name)]
    [DataRow("package", "@1.0", "|@|1.0", DirectiveArgumentKind.Name)]
    [DataRow("property", "Name", "Name||", DirectiveArgumentKind.Name)]
    [DataRow("unknown", "some text", "some text||", DirectiveArgumentKind.Unknown)]
    [DataRow("Package", "Pkg@1.0 PrivateAssets=all", "Pkg@1.0 PrivateAssets=all||", DirectiveArgumentKind.Unknown)]
    public void TokenizeDirective_Spans(string kind, string content, string expectedParts, object expectedArgumentKind)
    {
        var source = new SourceFile("test.cs", SourceText.From($"// prefix\n  #:  {kind}\t{content} \t\n"));
        var syntax = GetDirectiveSyntax(source);
        var (kindSpan, argumentKind, tokens) = FileLevelDirectiveHelpers.TokenizeDirective(source, syntax, VirtualProjectBuildingCommand.ThrowingReporter);

        source.Text.ToString(kindSpan).Should().Be(kind);
        kindSpan.Start.Should().Be(16);
        argumentKind.Should().Be((DirectiveArgumentKind)expectedArgumentKind);
        tokens.Should().NotBeNull();
        tokens!.Value
            .SelectMany(token => new[] { token.NameSpan, token.SeparatorSpan, token.ValueSpan })
            .Select(source.Text.ToString)
            .Should().Equal(expectedParts.Split('|'));
    }

    [TestMethod]
    public void TokenizeDirective_RepeatedText()
    {
        var source = new SourceFile("test.cs", SourceText.From("// prefix\n  #:  package A@A A=A\n"));
        var (kindSpan, _, tokens) = FileLevelDirectiveHelpers.TokenizeDirective(source, GetDirectiveSyntax(source), VirtualProjectBuildingCommand.ThrowingReporter);

        kindSpan.Should().Be(new TextSpan(16, 7));
        tokens.Should().NotBeNull();
        tokens!.Value.Select(token => (token.NameSpan, token.SeparatorSpan, token.ValueSpan)).Should().Equal(
            (new TextSpan(24, 1), new TextSpan(25, 1), new TextSpan(26, 1)),
            (new TextSpan(28, 1), new TextSpan(29, 1), new TextSpan(30, 1)));
    }

    [TestMethod]
    public void TokenizeDirective_QuotedEscapes()
    {
        var source = new SourceFile("test.cs", SourceText.From("""
            #:package "P\u006bg" @ "1.0" Note = "a\tb c"
            """));
        var (_, _, tokens) = FileLevelDirectiveHelpers.TokenizeDirective(source, GetDirectiveSyntax(source), VirtualProjectBuildingCommand.ThrowingReporter);

        tokens.Should().NotBeNull();
        tokens!.Value.Select(token => (token.Text, token.SeparatorIndex)).Should().Equal(("Pkg@1.0", 3), ("Note=a\tb c", 4));
        tokens.Value.Select(token => source.Text.ToString(token.NameSpan)).Should().Equal("\"P\\u006bg\"", "Note");
        tokens.Value.Select(token => source.Text.ToString(token.ValueSpan)).Should().Equal("\"1.0\"", "\"a\\tb c\"");
    }

    [TestMethod]
    public void TokenizeDirective_NoValue()
    {
        var source = new SourceFile("test.cs", SourceText.From("#:package"));
        var (kindSpan, argumentKind, tokens) = FileLevelDirectiveHelpers.TokenizeDirective(source, GetDirectiveSyntax(source), VirtualProjectBuildingCommand.ThrowingReporter);

        kindSpan.Should().Be(new TextSpan(2, 7));
        argumentKind.Should().Be(DirectiveArgumentKind.Name);
        tokens.Should().NotBeNull();
        tokens!.Value.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("", DisplayName = nameof(TokenizeDirective_NoContent) + "_Bare")]
    [DataRow(" ", DisplayName = nameof(TokenizeDirective_NoContent) + "_Space")]
    [DataRow("\t", DisplayName = nameof(TokenizeDirective_NoContent) + "_Tab")]
    public void TokenizeDirective_NoContent(string whitespace)
    {
        const string prefix = "// header\n  #:";
        var source = new SourceFile("test.cs", SourceText.From(prefix + whitespace));

        var (kindSpan, argumentKind, tokens) = FileLevelDirectiveHelpers.TokenizeDirective(
            source, GetDirectiveSyntax(source), VirtualProjectBuildingCommand.ThrowingReporter);

        kindSpan.Should().Be(new TextSpan(prefix.Length, 0));
        argumentKind.Should().Be(DirectiveArgumentKind.Unknown);
        tokens.Should().NotBeNull();
        tokens!.Value.Should().BeEmpty();
    }

    [TestMethod]
    public void TokenizeDirective_InvalidQuote()
    {
        var source = new SourceFile("test.cs", SourceText.From("#:package Pkg@1.0 Note=\"unterminated"));
        var errorReporter = ErrorReporters.CreateCollectingReporter(out var diagnostics);
        var (kindSpan, argumentKind, tokens) = FileLevelDirectiveHelpers.TokenizeDirective(source, GetDirectiveSyntax(source), errorReporter);

        kindSpan.Should().Be(new TextSpan(2, 7));
        argumentKind.Should().Be(DirectiveArgumentKind.Name);
        tokens.Should().BeNull();
        diagnostics.Should().ContainSingle().Which.Message.Should().Be(FileBasedProgramsResources.UnterminatedQuoteInDirective);
    }

    [TestMethod]
    [DataRow(16)]
    [DataRow(27)]
    public void TokenizeDirective_TruncatedQuote(int length)
    {
        var source = new SourceFile("test.cs", SourceText.From("""
            #:package Pkg@"1.0" Note="x"
            """));
        var syntax = GetDirectiveSyntax(new SourceFile(source.Path, source.Text.GetSubText(new TextSpan(0, length))));
        var errorReporter = ErrorReporters.CreateCollectingReporter(out var diagnostics);

        var (kindSpan, argumentKind, tokens) = FileLevelDirectiveHelpers.TokenizeDirective(source, syntax, errorReporter);

        kindSpan.Should().Be(new TextSpan(2, 7));
        argumentKind.Should().Be(DirectiveArgumentKind.Name);
        tokens.Should().BeNull();
        diagnostics.Should().ContainSingle().Which.Message.Should().Be(FileBasedProgramsResources.UnterminatedQuoteInDirective);
    }

    /// <summary>
    /// <see href="https://github.com/dotnet/sdk/issues/57419"/>
    /// </summary>
    [TestMethod]
    public void PublishAot_Default_SupportedTargetFramework()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            Console.WriteLine();
            """);

        new DotnetCommand(Log, "build", "-getProperty:PublishAot", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("true");

        new DotnetCommand(Log, "project", "convert", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass();

        File.ReadAllText(Path.Join(testInstance.Path, "Program", "Program.csproj"))
            .Should().Contain("<PublishAot>true</PublishAot>");
    }

    /// <summary>
    /// <see href="https://github.com/dotnet/sdk/issues/57419"/>
    /// </summary>
    [TestMethod]
    public void PublishAot_Default_UnsupportedTargetFramework()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #:property TargetFramework=uap
            Console.WriteLine();
            """);

        new DotnetCommand(Log, "build", "-getProperty:PublishAot", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("");

        new DotnetCommand(Log, "project", "convert", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass();

        File.ReadAllText(Path.Join(testInstance.Path, "Program", "Program.csproj"))
            .Should().NotContain("PublishAot");
    }

    /// <summary>
    /// <see href="https://github.com/dotnet/sdk/issues/57419"/>
    /// </summary>
    [TestMethod]
    public void PublishAot_Default_MultiTargeting()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #:property TargetFramework=
            #:property TargetFrameworks=net12.0;net11.0
            Console.WriteLine();
            """);

        new DotnetCommand(Log, "build", "-getProperty:PublishAot", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("true");

        new DotnetCommand(Log, "build", "-getProperty:PublishAot", "-f", "net12.0", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("true");

        new DotnetCommand(Log, "project", "convert", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass();

        File.ReadAllText(Path.Join(testInstance.Path, "Program", "Program.csproj"))
            .Should().Contain("<PublishAot>true</PublishAot>");
    }

    [TestMethod]
    public void Define_01()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #if MY_DEFINE
            Console.WriteLine("Test output");
            #endif
            """);

        new DotnetCommand(Log, "run", "Program.cs", "-p:DefineConstants=MY_DEFINE")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Test output");
    }

    [TestMethod]
    public void Define_02()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #if !MY_DEFINE
            Console.WriteLine("Test output");
            #endif
            """);

        new DotnetCommand(Log, "run", "Program.cs", "-p:DefineConstants=MY_DEFINE")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdOutContaining("error CS5001:"); // Program does not contain a static 'Main' method suitable for an entry point
    }

    [TestMethod]
    public void PackageReference()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, """
            #:package System.CommandLine@2.0.0-beta4.22272.1
            using System.CommandLine;

            var rootCommand = new RootCommand("Sample app for System.CommandLine");
            return await rootCommand.InvokeAsync(args);
            """);

        new DotnetCommand(Log, "run", "Program.cs", "--", "--help")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOutContaining("""
                Description:
                  Sample app for System.CommandLine
                """);

        // Package should have been restored.
        var artifactsPath = VirtualProjectBuilder.GetArtifactsPath(programPath);
        new FileInfo(Path.Join(artifactsPath, "obj", "project.assets.json"))
            .Should().Contain("System.CommandLine/2.0.0-beta4.22272.1");
    }

    [TestMethod]
    public void PackageReference_InRegion_Active()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, """
            #if true
            #:package System.CommandLine@2.0.0-beta4.22272.1
            #endif
            using System.CommandLine;
            Console.WriteLine(typeof(RootCommand).Name);
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            // error CS9299: '#:' directives cannot be after '#if' directive
            .And.HaveStdOutContaining("error CS9299:")
            // The compiler stops after parsing when there are syntax errors, hence the following error is missing.
            // NO error CS0234: The type or namespace name 'CommandLine' does not exist in the namespace 'System'
            .And.NotHaveStdOutContaining("error CS0234:");

        // Package should not have been restored.
        var artifactsPath = VirtualProjectBuilder.GetArtifactsPath(programPath);
        new FileInfo(Path.Join(artifactsPath, "obj", "project.assets.json"))
            .Should().NotContain("System.CommandLine");
    }

    [TestMethod]
    public void PackageReference_InRegion_Conditional()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, """
            #if X
            #:package System.CommandLine@2.0.0-beta4.22272.1
            #endif
            using System.CommandLine;
            Console.WriteLine(typeof(RootCommand).Name);
            """);

        new DotnetCommand(Log, "run", "Program.cs", "-p:DefineConstants=X")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            // error CS9299: '#:' directives cannot be after '#if' directive
            .And.HaveStdOutContaining("error CS9299:")
            // The compiler stops after parsing when there are syntax errors, hence the following error is missing.
            // NO error CS0234: The type or namespace name 'CommandLine' does not exist in the namespace 'System'
            .And.NotHaveStdOutContaining("error CS0234:");

        // Package should not have been restored.
        var artifactsPath = VirtualProjectBuilder.GetArtifactsPath(programPath);
        new FileInfo(Path.Join(artifactsPath, "obj", "project.assets.json"))
            .Should().NotContain("System.CommandLine");
    }

    [TestMethod]
    public void PackageReference_InRegion_Inactive()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, """
            #if false
            #:package System.CommandLine@2.0.0-beta4.22272.1
            #endif
            using System.CommandLine;
            Console.WriteLine(typeof(RootCommand).Name);
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            // NO error CS9299: '#:' directives cannot be after '#if' directive
            .And.NotHaveStdOutContaining("error CS9299:")
            // error CS0234: The type or namespace name 'CommandLine' does not exist in the namespace 'System'
            .And.HaveStdOutContaining("error CS0234:");

        // Package should not have been restored.
        var artifactsPath = VirtualProjectBuilder.GetArtifactsPath(programPath);
        new FileInfo(Path.Join(artifactsPath, "obj", "project.assets.json"))
            .Should().NotContain("System.CommandLine");
    }

    [TestMethod]
    public void PackageReference_CentralVersion()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Directory.Packages.props"), """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="System.CommandLine" Version="2.0.0-beta4.22272.1" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #:package System.CommandLine
            using System.CommandLine;

            var rootCommand = new RootCommand("Sample app for System.CommandLine");
            return await rootCommand.InvokeAsync(args);
            """);

        new DotnetCommand(Log, "run", "Program.cs", "--", "--help")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOutContaining("""
                Description:
                  Sample app for System.CommandLine
                """);
    }

    //  https://github.com/dotnet/sdk/issues/49665
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)] // https://github.com/dotnet/sdk/issues/48990
    public void SdkReference()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #:sdk Microsoft.NET.Sdk
            #:sdk Aspire.AppHost.Sdk@9.2.1
            #:package Aspire.Hosting.AppHost@9.2.1

            var builder = DistributedApplication.CreateBuilder(args);
            builder.Build().Run();
            """);

        new DotnetCommand(Log, "build", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass();
    }

    [TestMethod] // https://github.com/dotnet/sdk/issues/49797
    public void SdkReference_VersionedSdkFirst()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #:sdk Microsoft.NET.Sdk@9.0.0
            Console.WriteLine();
            """);

        new DotnetCommand(Log, "build", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass();
    }

    [TestMethod]
    [DataRow("../Lib/Lib.csproj")]
    [DataRow("../Lib")]
    [DataRow(@"..\Lib\Lib.csproj")]
    [DataRow(@"..\Lib")]
    [DataRow("$(MSBuildProjectDirectory)/../$(LibProjectName)")]
    [DataRow(@"$(MSBuildProjectDirectory)/../Lib\$(LibProjectName).csproj")]
    public void ProjectReference(string arg)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var libDir = Path.Join(testInstance.Path, "Lib");
        Directory.CreateDirectory(libDir);

        File.WriteAllText(Path.Join(libDir, "Lib.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Join(libDir, "Lib.cs"), """
            namespace Lib;
            public class LibClass
            {
                public static string GetMessage() => "Hello from Lib";
            }
            """);

        var appDir = Path.Join(testInstance.Path, "App");
        Directory.CreateDirectory(appDir);

        File.WriteAllText(Path.Join(appDir, "Program.cs"), $"""
            #:project {arg}
            #:property LibProjectName=Lib
            Console.WriteLine(Lib.LibClass.GetMessage());
            """);

        var expectedOutput = "Hello from Lib";

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(appDir)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);

        // Running from a different working directory shouldn't affect handling of the relative project paths.
        new DotnetCommand(Log, "run", "App/Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("app")]
    public void ProjectReference_Errors(string? subdir)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var relativeFilePath = Path.Join(subdir, "Program.cs");
        var filePath = Path.Join(testInstance.Path, relativeFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        File.WriteAllText(filePath, """
            #:project wrong.csproj
            """);

        // Project file does not exist.
        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.InvalidProjectDirective,
                string.Format(FileBasedProgramsResources.CouldNotFindProjectOrDirectory, Path.Join(testInstance.Path, subdir, "wrong.csproj"))));

        File.WriteAllText(filePath, """
            #:project dir/
            """);

        // Project directory does not exist.
        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.InvalidProjectDirective,
                string.Format(FileBasedProgramsResources.CouldNotFindProjectOrDirectory, Path.Join(testInstance.Path, subdir, "dir/"))));

        Directory.CreateDirectory(Path.Join(testInstance.Path, subdir, "dir"));

        // Directory exists but has no project file.
        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.InvalidProjectDirective,
                string.Format(FileBasedProgramsResources.CouldNotFindAnyProjectInDirectory, Path.Join(testInstance.Path, subdir, "dir/"))));

        File.WriteAllText(Path.Join(testInstance.Path, subdir, "dir", "proj1.csproj"), "<Project />");
        File.WriteAllText(Path.Join(testInstance.Path, subdir, "dir", "proj2.csproj"), "<Project />");

        // Directory exists but has multiple project files.
        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.InvalidProjectDirective,
                string.Format(FileBasedProgramsResources.MoreThanOneProjectInDirectory, Path.Join(testInstance.Path, subdir, "dir/"))));

        // Malformed MSBuild variable syntax.
        File.WriteAllText(filePath, """
            #:project $(Test
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.InvalidProjectDirective,
                string.Format(FileBasedProgramsResources.CouldNotFindProjectOrDirectory, Path.Join(testInstance.Path, subdir, "$(Test"))));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("app")]
    public void ProjectReference_Duplicate(string? subdir)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var relativeFilePath = Path.Join(subdir, "Program.cs");
        var filePath = Path.Join(testInstance.Path, relativeFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        Directory.CreateDirectory(Path.Join(testInstance.Path, subdir, "dir"));
        File.WriteAllText(Path.Join(testInstance.Path, subdir, "dir", "proj1.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        // Duplicate #:project directives are allowed (MSBuild can handle that).
        File.WriteAllText(filePath, """
            #:project dir/
            #:project dir/
            Console.WriteLine("Hello");
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello");

        File.WriteAllText(filePath, """
            #:project dir/
            #:project dir/proj1.csproj
            Console.WriteLine("Hello");
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello");

        File.WriteAllText(filePath, """
            #:project dir/
            #:project $(MSBuildProjectDirectory)/dir/
            Console.WriteLine("Hello");
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello");
    }

    [TestMethod]
    public void RefDirective()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet(string name) => $"Hello, {name}!";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            Console.WriteLine(MyLib.Greeter.Greet("World"));
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello, World!");
    }

    [TestMethod]
    public void RefDirective_Subdirectory()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var libDir = Path.Join(testInstance.Path, "lib");
        Directory.CreateDirectory(libDir);

        File.WriteAllText(Path.Join(libDir, "mylib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet(string name) => $"Hello, {name}!";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:ref lib/mylib.cs
            Console.WriteLine(MyLib.Greeter.Greet("World"));
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello, World!");
    }

    /// <summary>
    /// Analogous to <see cref="ProjectReference_Errors"/> but for <c>#:ref</c>.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("app")]
    public void RefDirective_Errors(string? subdir)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var relativeFilePath = Path.Join(subdir, "Program.cs");
        var filePath = Path.Join(testInstance.Path, relativeFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);

        // Missing name.
        File.WriteAllText(filePath, """
            #:ref
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.MissingDirectiveName, "ref"));

        // File does not exist.
        File.WriteAllText(filePath, """
            #:ref nonexistent.cs
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.InvalidRefDirective,
                string.Format(FileBasedProgramsResources.CouldNotFindRefFile, Path.Join(testInstance.Path, subdir, "nonexistent.cs"))));
    }

    /// <summary>
    /// Verifies that <c>#:ref</c> produces a metadata (assembly) reference,
    /// meaning internal members are not accessible unless <c>InternalsVisibleTo</c> is used.
    /// </summary>
    [TestMethod]
    public void RefDirective_InternalsNotAccessible()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class PublicClass
            {
                public static string PublicMethod() => "public";
                internal static string InternalMethod() => "internal";
            }
            internal static class InternalClass
            {
                public static string Method() => "internal class";
            }
            """);

        // Accessing internal member should fail.
        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            Console.WriteLine(MyLib.PublicClass.InternalMethod());
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdOutContaining("error CS");

        // Accessing public member should succeed.
        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            Console.WriteLine(MyLib.PublicClass.PublicMethod());
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("public");
    }

    /// <summary>
    /// Verifies transitive <c>#:ref</c> references work: app.cs → lib1.cs → lib2.cs.
    /// </summary>
    [TestMethod]
    public void RefDirective_Transitive()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib2.cs"), """
            #:property OutputType=Library
            namespace Lib2;
            public static class Base
            {
                public static string Value() => "from lib2";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "lib1.cs"), """
            #!/usr/bin/env dotnet
            #:property OutputType=Library
            #:ref lib2.cs
            namespace Lib1;
            public static class Middle
            {
                public static string Value() => $"from lib1 and {Lib2.Base.Value()}";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:ref lib1.cs
            Console.WriteLine(Lib1.Middle.Value());
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("from lib1 and from lib2");
    }

    /// <summary>
    /// <c>#:ref</c> with various path formats (forward slashes, backslashes, MSBuild properties, parent dirs).
    /// Analogous to <see cref="ProjectReference"/>.
    /// </summary>
    [TestMethod]
    [DataRow("../Lib/lib.cs")]
    [DataRow(@"..\Lib\lib.cs")]
    [DataRow("$(MSBuildProjectDirectory)/../$(LibDirName)/lib.cs")]
    [DataRow(@"$(MSBuildProjectDirectory)\..\Lib\lib.cs")]
    public void RefDirective_PathFormats(string arg)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var libDir = Path.Join(testInstance.Path, "Lib");
        Directory.CreateDirectory(libDir);

        File.WriteAllText(Path.Join(libDir, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet(string name) => $"Hello, {name}!";
            }
            """);

        var appDir = Path.Join(testInstance.Path, "App");
        Directory.CreateDirectory(appDir);

        File.WriteAllText(Path.Join(appDir, "app.cs"), $"""
            #!/usr/bin/env dotnet
            #:ref {arg}
            #:property LibDirName=Lib
            Console.WriteLine(MyLib.Greeter.Greet("World"));
            """);

        var expectedOutput = "Hello, World!";

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(appDir)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);

        // Running from a different working directory shouldn't affect handling of the relative paths.
        new DotnetCommand(Log, "run", "App/app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);
    }

    /// <summary>
    /// <c>#:ref</c> duplicate detection.
    /// Analogous to <see cref="ProjectReference_Duplicate"/>.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("app")]
    public void RefDirective_Duplicate(string? subdir)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var relativeFilePath = Path.Join(subdir, "Program.cs");
        var filePath = Path.Join(testInstance.Path, relativeFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);

        File.WriteAllText(Path.Join(testInstance.Path, subdir, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet() => "Hello!";
            }
            """);

        // Duplicate #:ref directives are allowed (MSBuild can handle that).
        File.WriteAllText(filePath, """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            #:ref lib.cs
            Console.WriteLine(MyLib.Greeter.Greet());
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello!");

        File.WriteAllText(filePath, """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            #:ref ./lib.cs
            Console.WriteLine(MyLib.Greeter.Greet());
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello!");

        File.WriteAllText(filePath, """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            #:ref $(MSBuildProjectDirectory)/lib.cs
            Console.WriteLine(MyLib.Greeter.Greet());
            """);

        new DotnetCommand(Log, "run", relativeFilePath)
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello!");
    }

    /// <summary>
    /// Combining <c>#:ref</c> and <c>#:include</c> in the same file-based app.
    /// </summary>
    [TestMethod]
    public void RefDirective_WithInclude()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #!/usr/bin/env dotnet
            #:property OutputType=Library
            #:include LibHelper.cs
            #:include LibFormatter.cs
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet(string name) => LibFormatter.Format(LibHelper.Prefix, name);
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "LibHelper.cs"), """
            namespace MyLib;
            public static class LibHelper
            {
                public static string Prefix => "Hello";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "LibFormatter.cs"), """
            namespace MyLib;
            public static class LibFormatter
            {
                public static string Format(string prefix, string name) => $"{prefix}, {name}!";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "Util.cs"), """
            static class Util
            {
                public static string GetName() => "World";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            #:include Util.cs
            Console.WriteLine(MyLib.Greeter.Greet(Util.GetName()));
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello, World!");
    }

    /// <summary>
    /// A <c>#:ref</c> library can target a different framework (e.g., <c>netstandard2.0</c>)
    /// than the referencing app (<c>net10.0</c>).
    /// </summary>
    [TestMethod]
    public void RefDirective_DifferentTargetFramework()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #:property OutputType=Library
            #:property TargetFramework=netstandard2.0
            #:property LangVersion=latest
            #:property ImplicitUsings=disable
            #:property PublishAot=false
            namespace MyLib;
            public static class Greeter
            {
            #if NETSTANDARD2_0
                public static string Greet() => "Hello from netstandard2.0!";
            #else
                public static string Greet() => "Hello from other!";
            #endif
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:ref lib.cs
            #if NET10_0_OR_GREATER
            Console.WriteLine("App is net10.0+: " + MyLib.Greeter.Greet());
            #else
            Console.WriteLine("App is older: " + MyLib.Greeter.Greet());
            #endif
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("App is net10.0+: Hello from netstandard2.0!");
    }

    /// <summary>
    /// <c>#:ref *.cs</c> does not expand globs — it looks for a literal file named <c>*.cs</c>.
    /// </summary>
    [TestMethod]
    public void RefDirective_Glob()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet() => "Hello!";
            }
            """);

        var filePath = Path.Join(testInstance.Path, "app.cs");
        File.WriteAllText(filePath, """
            #:ref *.cs
            Console.WriteLine(MyLib.Greeter.Greet());
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(filePath, 1, FileBasedProgramsResources.InvalidRefDirective,
                string.Format(FileBasedProgramsResources.CouldNotFindRefFile, Path.Join(testInstance.Path, "*.cs"))));
    }

    /// <summary>
    /// Verifies that cyclic <c>#:ref</c> references (lib1 → lib2 → lib1) do not cause an infinite loop.
    /// </summary>
    [TestMethod]
    public void RefDirective_Cycle()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib1.cs"), """
            #:property OutputType=Library
            #:ref lib2.cs
            namespace Lib1;
            public static class C1 { public static string Get() => "lib1"; }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "lib2.cs"), """
            #:property OutputType=Library
            #:ref lib1.cs
            namespace Lib2;
            public static class C2 { public static string Get() => "lib2"; }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #:ref lib1.cs
            Console.WriteLine(Lib1.C1.Get());
            """);

        // Should not hang. The cycle is broken by processedFiles deduplication.
        // error NU1108: Cycle detected.
        // error NU1108:   lib1 -> lib2 -> lib1.
        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdOutContaining("error NU1108");
    }

    /// <summary>
    /// Two <c>#:include</c>'d files each have <c>#:ref</c> to the same library.
    /// The deduplication via <c>processedFiles</c> should ensure the library is only processed once.
    /// </summary>
    [TestMethod]
    public void RefDirective_DuplicateRefFromIncludedFiles()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet() => "Hello!";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "helper1.cs"), """
            #:ref lib.cs
            static class Helper1
            {
                public static string Get() => MyLib.Greeter.Greet();
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "helper2.cs"), """
            #:ref lib.cs
            static class Helper2
            {
                public static string Get() => MyLib.Greeter.Greet();
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:include helper1.cs
            #:include helper2.cs
            Console.WriteLine(Helper1.Get() + " " + Helper2.Get());
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello! Hello!");
    }

    /// <summary>
    /// Two <c>#:include</c>'d files in different directories each have <c>#:ref</c> to the same library
    /// using different relative paths. Deduplication via <c>processedFiles</c> uses the resolved (absolute) path,
    /// so the library is only processed once.
    /// </summary>
    [TestMethod]
    public void RefDirective_DuplicateRefFromIncludedFiles_Subdirectories()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        // lib.cs is in the root directory.
        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet() => "Hello!";
            }
            """);

        // helper1.cs is in sub1/, refers to lib.cs via ../lib.cs.
        var sub1 = Path.Join(testInstance.Path, "sub1");
        Directory.CreateDirectory(sub1);
        File.WriteAllText(Path.Join(sub1, "helper1.cs"), """
            #:ref ../lib.cs
            static class Helper1
            {
                public static string Get() => MyLib.Greeter.Greet();
            }
            """);

        // helper2.cs is in sub2/nested/, refers to lib.cs via ../../lib.cs (different relative path, same resolved path).
        var sub2 = Path.Join(testInstance.Path, "sub2", "nested");
        Directory.CreateDirectory(sub2);
        File.WriteAllText(Path.Join(sub2, "helper2.cs"), """
            #:ref ../../lib.cs
            static class Helper2
            {
                public static string Get() => MyLib.Greeter.Greet();
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #!/usr/bin/env dotnet
            #:include sub1/helper1.cs
            #:include sub2/nested/helper2.cs
            Console.WriteLine(Helper1.Get() + " " + Helper2.Get());
            """);

        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello! Hello!");
    }

    /// <summary>
    /// Both <c>#:include</c> and <c>#:ref</c> pointing at the same file.
    /// The file ends up both compiled into the current assembly and referenced as a separate assembly.
    /// This is expected to produce a compilation error (duplicate type definitions).
    /// </summary>
    [TestMethod]
    public void RefDirective_IncludeAndRefSameFile()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "lib.cs"), """
            #:property OutputType=Library
            namespace MyLib;
            public static class Greeter
            {
                public static string Greet() => "Hello!";
            }
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "app.cs"), """
            #:ref lib.cs
            #:include lib.cs
            Console.WriteLine(MyLib.Greeter.Greet());
            """);

        // The #:include brings in lib.cs's #:property OutputType=Library, making the app a library.
        // error CS8805: Program using top-level statements must be an executable.
        new DotnetCommand(Log, "run", "app.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdOutContaining("error CS8805");
    }

    [TestMethod, CombinatorialData]
    public void IncludeDirective(
        [CombinatorialValues("Util.cs", "**/*.cs", "**/*.$(MyProp1)")] string includePattern,
        [CombinatorialValues("", "#:exclude Program.$(MyProp1)")] string additionalDirectives)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), $"""
            #!/usr/bin/env dotnet
            #:include {includePattern}
            {additionalDirectives}
            #:property MyProp1=cs
            {s_programDependingOnUtil}
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "Util.cs"), s_util);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello, String from Util");
    }

    [TestMethod]
    public void IncludeDirective_WorkingDirectory()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var srcDir = Path.Join(testInstance.Path, "src");
        Directory.CreateDirectory(srcDir);

        var a = """
            Console.WriteLine(B.M());
            """;

        File.WriteAllText(Path.Join(srcDir, "A.cs"), $"""
            #!/usr/bin/env dotnet
            #:include B.cs
            {a}
            """);

        var b = """
            static class B { public static string M() => "Hello from B"; }
            """;

        File.WriteAllText(Path.Join(srcDir, "B.cs"), b);

        var expectedOutput = "Hello from B";

        new DotnetCommand(Log, "run", "src/A.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);

        // Convert to a project.
        new DotnetCommand(Log, "project", "convert", "src/A.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass();

        new DirectoryInfo(testInstance.Path)
            .Should().HaveSubtree("""
                src/
                src/A.cs
                src/A/
                src/A/A.cs
                src/A/A.csproj
                src/A/B.cs
                src/B.cs
                """)
            .And.HaveFileContent("src/A/A.cs", a)
            .And.HaveFileContent("src/A/B.cs", b)
            .And.HaveFileContentPattern("src/A/A.csproj", $"""
                <Project Sdk="Microsoft.NET.Sdk">

                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <PublishAot>true</PublishAot>
                    <PackAsTool>true</PackAsTool>
                    <UserSecretsId>A-*</UserSecretsId>
                  </PropertyGroup>

                </Project>

                """);

        // Run the converted project.
        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(Path.Join(testInstance.Path, "src/A"))
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);
    }

    [TestMethod]
    public void IncludeDirective_Transitive()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        Directory.CreateDirectory(Path.Join(testInstance.Path, "dir1/dir2"));
        Directory.CreateDirectory(Path.Join(testInstance.Path, "dir3"));

        var a = """
            B.M();
            """;

        File.WriteAllText(Path.Join(testInstance.Path, "dir1/A.cs"), $"""
            #!/usr/bin/env dotnet
            #:include dir2/B.cs
            {a}
            """);

        var b = """
            static class B { public static void M() { C.M(); } }
            """;

        File.WriteAllText(Path.Join(testInstance.Path, "dir1/dir2/B.cs"), $"""
            #:include ../../dir3/$(P1).cs
            #:property P1=C
            {b}
            """);

        var c = """
            static class C { public static void M() { D.M(); } }
            """;

        File.WriteAllText(Path.Join(testInstance.Path, "dir3/C.cs"), $"""
            #:include ../$(P1).cs
            {c}
            """);

        var d = """
            static class D
            {
                public static void M()
                {
                    var asm = System.Reflection.Assembly.GetExecutingAssembly();
                    using var stream = asm.GetManifestResourceStream($"{asm.GetName().Name}.Resources.resources")!;
                    using var reader = new System.Resources.ResourceReader(stream);
                    Console.WriteLine(reader.Cast<System.Collections.DictionaryEntry>().Single());
                }
            }
            """;

        File.WriteAllText(Path.Join(testInstance.Path, "C.cs"), $"""
            #:include Resources.resx
            {d}
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "Resources.resx"), s_resx);

        var expectedOutput = "[MyString, TestValue]";

        new DotnetCommand(Log, "run", "A.cs")
            .WithWorkingDirectory(Path.Join(testInstance.Path, "dir1"))
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);

        // Convert to a project.
        new DotnetCommand(Log, "project", "convert", "A.cs")
            .WithWorkingDirectory(Path.Join(testInstance.Path, "dir1"))
            .Execute()
            .Should().Pass();

        new DirectoryInfo(Path.Join(testInstance.Path, "dir1/A"))
            .Should().HaveSubtree("""
                A.cs
                A.csproj
                C.cs
                C_2.cs
                Resources.resx
                dir2/
                dir2/B.cs
                """)
            .And.HaveFileContent("A.cs", a)
            .And.HaveFileContent("dir2/B.cs", b)
            .And.HaveFileContent("C.cs", c)
            .And.HaveFileContent("C_2.cs", d)
            .And.HaveFileContent("Resources.resx", s_resx)
            .And.HaveFileContentPattern("A.csproj", $"""
                <Project Sdk="Microsoft.NET.Sdk">

                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <PublishAot>true</PublishAot>
                    <PackAsTool>true</PackAsTool>
                    <UserSecretsId>A-*</UserSecretsId>
                    <P1>C</P1>
                  </PropertyGroup>

                </Project>

                """);

        // Run the converted project.
        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(Path.Join(testInstance.Path, "dir1/A"))
            .Execute()
            .Should().Pass()
            .And.HaveStdOut(expectedOutput);
    }

    [TestMethod]
    public void IncludeDirective_FileNotFound()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "A.cs");

        File.WriteAllText(programPath, """
            #:include B.cs
            Console.WriteLine("Hello");
            """);

        new DotnetCommand(Log, "run", "A.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(programPath, 1, FileBasedProgramsResources.IncludedFileNotFound, Path.Join(testInstance.Path, "B.cs")));
    }

    /// <summary>
    /// Combination of <see cref="UpToDate"/> optimization and <c>#:include</c> directive.
    /// </summary>
    [TestMethod]
    [DataRow("*")]
    [DataRow("$(_Star)")]
    [DataRow("Util?")]
    public void IncludeDirective_UpToDate_Glob(string glob)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, $"""
            #!/usr/bin/env dotnet
            #:include {glob}.cs
            #:property _Star=*
            {s_programDependingOnUtil}
            """);

        var utilPath = Path.Join(testInstance.Path, "Util1.cs");
        var utilCode = s_util;
        File.WriteAllText(utilPath, utilCode);

        var artifactsDir = VirtualProjectBuilder.GetArtifactsPath(programPath);
        if (Directory.Exists(artifactsDir)) Directory.Delete(artifactsDir, recursive: true);

        var expectedOutput = "Hello, String from Util";

        Build(testInstance, BuildLevel.All, expectedOutput: expectedOutput);

        Build(testInstance, BuildLevel.All, expectedOutput: expectedOutput);

        utilCode = utilCode.Replace("String from Util", "v2");
        File.WriteAllText(utilPath, utilCode);

        Build(testInstance, BuildLevel.All, expectedOutput: "Hello, v2");

        utilCode = utilCode.Replace("v2", "v3");
        File.WriteAllText(utilPath, utilCode);

        Build(testInstance, BuildLevel.All, expectedOutput: "Hello, v3");

        var util2Path = Path.Join(testInstance.Path, "Util2.cs");
        File.WriteAllText(util2Path, """
            using System.Runtime.CompilerServices;

            file class C
            {
                [ModuleInitializer]
                internal static void Initialize()
                {
                    Console.WriteLine("Hello from Util2");
                }
            }
            """);

        Build(testInstance, BuildLevel.All, expectedOutput: """
            Hello from Util2
            Hello, v3
            """);
    }

    /// <summary>
    /// Combination of <see cref="UpToDate"/> optimization and <c>#:include</c> directive.
    /// </summary>
    [TestMethod]
    public void IncludeDirective_UpToDate_NoGlob()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, $"""
            #!/usr/bin/env dotnet
            #:include Util.cs
            {s_programDependingOnUtil}
            """);

        var utilPath = Path.Join(testInstance.Path, "Util.cs");
        var utilCode = s_util;
        File.WriteAllText(utilPath, utilCode);

        var artifactsDir = VirtualProjectBuilder.GetArtifactsPath(programPath);
        if (Directory.Exists(artifactsDir)) Directory.Delete(artifactsDir, recursive: true);

        var expectedOutput = "Hello, String from Util";

        Build(testInstance, BuildLevel.All, expectedOutput: expectedOutput);

        Build(testInstance, BuildLevel.None, expectedOutput: expectedOutput);

        utilCode = utilCode.Replace("String from Util", "v2");
        File.WriteAllText(utilPath, utilCode);

        Build(testInstance, BuildLevel.All, expectedOutput: "Hello, v2");

        utilCode = utilCode.Replace("v2", "v3");
        File.WriteAllText(utilPath, utilCode);

        Build(testInstance, BuildLevel.All, expectedOutput: "Hello, v3");

        var util2Path = Path.Join(testInstance.Path, "Util2.cs");
        File.WriteAllText(util2Path, """
            using System.Runtime.CompilerServices;

            file class C
            {
                [ModuleInitializer]
                internal static void Initialize()
                {
                    Console.WriteLine("Hello from Util2");
                }
            }
            """);

        Build(testInstance, BuildLevel.None, expectedOutput: "Hello, v3");

        Build(testInstance, BuildLevel.All, args: ["--no-cache"], expectedOutput: "Hello, v3");
    }

    /// <summary>
    /// Combination of <see cref="UpToDate_ProjectReferences"/> test and <c>#:include</c> directive.
    /// </summary>
    [TestMethod]
    public void IncludeDirective_UpToDate_ProjectReference()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var libDir = Path.Join(testInstance.Path, "Lib");
        Directory.CreateDirectory(libDir);

        File.WriteAllText(Path.Join(libDir, "Lib.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        var libPath = Path.Join(libDir, "Lib.cs");
        var libCode = """
            namespace Lib;
            public class LibClass
            {
                public static string GetMessage() => "Lib(v1)";
            }
            """;
        File.WriteAllText(libPath, libCode);

        var appDir = Path.Join(testInstance.Path, "App");
        Directory.CreateDirectory(appDir);

        var utilPath = Path.Join(appDir, "Util.cs");
        var utilCode = """
            #:project ../Lib
            class UtilClass
            {
                public static string GetMessage() => "Util(v1) " + Lib.LibClass.GetMessage();
            }
            """;
        File.WriteAllText(utilPath, utilCode);

        var programPath = Path.Join(appDir, "Program.cs");
        var programCode = """
            #!/usr/bin/env dotnet
            #:include Util.cs
            Console.WriteLine("Program(v1) " + UtilClass.GetMessage());
            """;
        File.WriteAllText(programPath, programCode);

        var artifactsDir = VirtualProjectBuilder.GetArtifactsPath(programPath);
        if (Directory.Exists(artifactsDir)) Directory.Delete(artifactsDir, recursive: true);

        var expectedOutput = "Program(v1) Util(v1) Lib(v1)";

        Build(testInstance, BuildLevel.All, expectedOutput: expectedOutput, workDir: appDir);

        Build(testInstance, BuildLevel.All, expectedOutput: expectedOutput, workDir: appDir);

        libCode = libCode.Replace("v1", "v2");
        File.WriteAllText(libPath, libCode);

        expectedOutput = "Program(v1) Util(v1) Lib(v2)";

        Build(testInstance, BuildLevel.All, expectedOutput: expectedOutput, workDir: appDir);
    }

    [TestMethod]
    public void IncludeDirective_CustomMapping()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, $"""
            #!/usr/bin/env dotnet
            #:property FileBasedProgramsItemMapping=.json=Content
            #:include *.cs
            {s_programDependingOnUtil}
            """);

        var utilPath = Path.Join(testInstance.Path, "Util.cs");
        File.WriteAllText(utilPath, s_util);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErr($"""
                {DirectiveError(programPath, 3, FileBasedProgramsResources.IncludeOrExcludeDirectiveUnknownFileType, "#:include", ".json")}

                {CliCommandStrings.RunCommandException}
                """);

        File.WriteAllText(programPath, $"""
            #!/usr/bin/env dotnet
            #:property FileBasedProgramsItemMapping=.cs=Content
            #:include *.cs
            {s_programDependingOnUtil}
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            // error CS0103: The name 'Util' does not exist in the current context
            .And.HaveStdOutContaining("error CS0103");

        File.WriteAllText(programPath, $"""
            #!/usr/bin/env dotnet
            #:property FileBasedProgramsItemMapping=.cs=Compile
            #:include *.cs
            {s_programDependingOnUtil}
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello, String from Util");
    }

    [TestMethod]
    [DataRow("data.json CopyToOutputDirectory=PreserveNewest TargetPath=output.json", "data.json", "output.json")]
    [DataRow("\"data file.json\" CopyToOutputDirectory = PreserveNewest TargetPath = \"output & file.json\"", "data file.json", "output & file.json")]
    public void IncludeDirective_Metadata(string value, string path, string targetPath)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Join(testInstance.Path, path), "included content");
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), $"""
            #!/usr/bin/env dotnet
            #:include {value}
            Console.WriteLine(File.ReadAllText(Path.Join(AppContext.BaseDirectory, "{targetPath}")));
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("included content");
    }

    [TestMethod]
    public void IncludeDirective_Metadata_Transitive()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var libDirectory = Path.Join(testInstance.Path, "lib");
        Directory.CreateDirectory(libDirectory);
        File.WriteAllText(Path.Join(libDirectory, "data.json"), "included content");
        File.WriteAllText(Path.Join(libDirectory, "Util.cs"), """
            #:include data.json CopyToOutputDirectory=PreserveNewest TargetPath=data.json
            """);
        File.WriteAllText(Path.Join(testInstance.Path, "Program.cs"), """
            #!/usr/bin/env dotnet
            #:include lib/Util.cs
            Console.WriteLine(File.ReadAllText(Path.Join(AppContext.BaseDirectory, "data.json")));
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("included content");
    }

    [TestMethod]
    public void IncludeDirective_CustomMapping_ParseErrors()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, """
            #:property FileBasedProgramsItemMapping=x
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            // error CS5001: Program does not contain a static 'Main' method suitable for an entry point
            .And.HaveStdOutContaining("error CS5001");

        File.WriteAllText(programPath, """
            #:property FileBasedProgramsItemMapping=x
            #:include *.*
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErr($"""
                {DirectiveError(programPath, 1, FileBasedProgramsResources.InvalidIncludeExcludeMappingEntry, "x")}

                {CliCommandStrings.RunCommandException}
                """);

        File.WriteAllText(programPath, """
            #:property FileBasedProgramsItemMapping=.=X;y
            #:include *.*
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErr($"""
                {DirectiveError(programPath, 1, FileBasedProgramsResources.InvalidIncludeExcludeMappingExtension, ".", ".=X")}

                {CliCommandStrings.RunCommandException}
                """);

        File.WriteAllText(programPath, """
            #:property FileBasedProgramsItemMapping=.cs=;y
            #:include *.*
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErr($"""
                {DirectiveError(programPath, 1, FileBasedProgramsResources.InvalidIncludeExcludeMappingItemType, "", ".cs=")}

                {CliCommandStrings.RunCommandException}
                """);

        File.WriteAllText(programPath, """
            #:property FileBasedProgramsItemMapping=.x=X;y
            #:include *.*
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErr($"""
                {DirectiveError(programPath, 1, FileBasedProgramsResources.InvalidIncludeExcludeMappingEntry, "y")}

                {CliCommandStrings.RunCommandException}
                """);
    }

    [TestMethod, CombinatorialData]
    public void IncludeDirective_CustomMapping_InvalidItemType(
        [CombinatorialValues("include", "exclude")] string kind,
        [CombinatorialValues("", " ", "1Compile", "Compile Items", "ns:Compile", "Compile<Items", "Compile>Items", "Compile/Items", "Compile&Items")] string itemType)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();
        var programPath = Path.Join(testInstance.Path, "Program.cs");
        var mapping = $".cs={itemType}";
        var errorMessage = itemType switch
        {
            "" or " " => "",
            "1Compile" => "Name cannot begin with the '1' character, hexadecimal value 0x31.",
            "Compile Items" => "The ' ' character, hexadecimal value 0x20, cannot be included in a name.",
            "ns:Compile" => "The ':' character, hexadecimal value 0x3A, cannot be included in a name.",
            "Compile<Items" => "The '<' character, hexadecimal value 0x3C, cannot be included in a name.",
            "Compile>Items" => "The '>' character, hexadecimal value 0x3E, cannot be included in a name.",
            "Compile/Items" => "The '/' character, hexadecimal value 0x2F, cannot be included in a name.",
            "Compile&Items" => "The '&' character, hexadecimal value 0x26, cannot be included in a name.",
            _ => throw new InvalidOperationException($"Unexpected item type '{itemType}'."),
        };
        var expectedMessage = string.Format(FileBasedProgramsResources.InvalidIncludeExcludeMappingItemType, itemType.Trim(), mapping);
        if (errorMessage.Length > 0)
        {
            expectedMessage += " " + errorMessage;
        }

        File.WriteAllText(programPath, $"""
            #:property FileBasedProgramsItemMapping="{mapping}"
            #:{kind} *.cs
            Console.WriteLine();
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErr($"""
                {DirectiveError(programPath, 1, "{0}", expectedMessage)}

                {CliCommandStrings.RunCommandException}
                """);
    }

    [TestMethod]
    [DataRow("Compile")]
    [DataRow("  Custom_Item2  ")]
    [DataRow("Custom.Item")]
    [DataRow("Custom-Item")]
    [DataRow("_Item")]
    [DataRow("\u00c9l\u00e9ment")]
    public void IncludeDirective_CustomMapping_ValidItemType(string itemType)
    {
        var mapping = CSharpDirective.IncludeOrExclude.ParseMapping($".cs={itemType}",
            sourceFile: default,
            VirtualProjectBuildingCommand.ThrowingReporter);

        mapping.Should().Equal((".cs", itemType.Trim()));
    }

    /// <summary>
    /// Demonstrates that consumers (e.g., IDE) can use the API to create an approximate virtual project without needing to know the full mapping.
    /// </summary>
    [TestMethod]
    public void IncludeDirective_CustomMapping_Api()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");

        var code = """
            #:include B.cs
            #:include C.proto
            Console.WriteLine();
            """;

        var builder = new VirtualProjectBuilder(
            BuildService.Instance,
            entryPointFileFullPath: programPath,
            targetFramework: VirtualProjectBuildingCommand.TargetFramework,
            sourceText: SourceText.From(code, Encoding.UTF8));

        var directives = FileLevelDirectiveHelpers.FindDirectives(
            builder.EntryPointSourceFile,
            reportAllErrors: true,
            VirtualProjectBuildingCommand.ThrowingReporter);

        ImmutableArray<(string Extension, string ItemType)> mapping = [(".cs", "Compile")];

        var evaluatedBuilder = ImmutableArray.CreateBuilder<CSharpDirective>(directives.Length);

        foreach (var directive in directives)
        {
            if (directive is CSharpDirective.IncludeOrExclude includeOrExcludeDirective)
            {
                var evaluated = includeOrExcludeDirective.WithDeterminedItemType(ErrorReporters.IgnoringReporter, mapping);
                evaluatedBuilder.Add(evaluated);
            }
            else
            {
                evaluatedBuilder.Add(directive);
            }
        }

        var evaluatedDirectives = evaluatedBuilder.DrainToImmutable();

        using var projectWriter = new StringWriter();
        VirtualProjectBuilder.WriteProjectFile(
            projectWriter,
            evaluatedDirectives,
            VirtualProjectBuilder.GetDefaultProperties(VirtualProjectBuildingCommand.TargetFrameworkVersion),
            isVirtualProject: true,
            entryPointFilePath: programPath,
            artifactsPath: builder.ArtifactsPath);

        var actualProject = projectWriter.ToString();

        Log.WriteLine(actualProject);

        actualProject.Should().Contain("""<Compile Include="B.cs" FileBasedProgramsFromIncludeDirective="true" />""");

        actualProject.Should().NotContain(".proto");
    }

    [TestMethod]
    public void IncludeDirective_DefaultMapping_InSync()
    {
        var parsed = CSharpDirective.IncludeOrExclude.ParseMapping(CSharpDirective.IncludeOrExclude.DefaultMappingString,
            sourceFile: default,
            VirtualProjectBuildingCommand.ThrowingReporter);
        parsed.Should().BeEquivalentTo(CSharpDirective.IncludeOrExclude.DefaultMapping);
    }

    [TestMethod] // https://github.com/dotnet/aspnetcore/issues/63440
    [DataRow(true, null)]
    [DataRow(false, null)]
    [DataRow(true, "test-id")]
    [DataRow(false, "test-id")]
    public void UserSecrets(bool useIdArg, string? userSecretsId)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        string code = $"""
            #:package Microsoft.Extensions.Configuration.UserSecrets@{CSharpCompilerCommand.RuntimeVersion}
            {(userSecretsId is null ? "" : $"#:property UserSecretsId={userSecretsId}")}

            using Microsoft.Extensions.Configuration;

            IConfigurationRoot config = new ConfigurationBuilder()
                .AddUserSecrets<Program>()
                .Build();

            Console.WriteLine("v1");
            Console.WriteLine(config.GetDebugView());
            """;

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        File.WriteAllText(programPath, code);

        // Remove artifacts from possible previous runs of this test.
        var artifactsDir = VirtualProjectBuilder.GetArtifactsPath(programPath);
        if (Directory.Exists(artifactsDir)) Directory.Delete(artifactsDir, recursive: true);

        if (useIdArg)
        {
            if (userSecretsId == null)
            {
                var result = new DotnetCommand(Log, "build", "-getProperty:UserSecretsId", "Program.cs")
                    .WithWorkingDirectory(testInstance.Path)
                    .Execute();
                result.Should().Pass();
                userSecretsId = result.StdOut!.Trim();
            }

            new DotnetCommand(Log, "user-secrets", "set", "MySecret", "MyValue", "--id", userSecretsId)
                .WithWorkingDirectory(testInstance.Path)
                .Execute()
                .Should().Pass();
        }
        else
        {
            new DotnetCommand(Log, "user-secrets", "set", "MySecret", "MyValue", "--file", "Program.cs")
                .WithWorkingDirectory(testInstance.Path)
                .Execute()
                .Should().Pass();
        }

        Build(testInstance, BuildLevel.All, expectedOutput: """
            v1
            MySecret=MyValue (JsonConfigurationProvider for 'secrets.json' (Optional))
            """);

        code = code.Replace("v1", "v2");
        File.WriteAllText(programPath, code);

        Build(testInstance, BuildLevel.Csc, expectedOutput: """
            v2
            MySecret=MyValue (JsonConfigurationProvider for 'secrets.json' (Optional))
            """);
    }

    /// <summary>
    /// Identical duplicate directives across <c>#:include</c>'d files should be allowed.
    /// </summary>
    [TestMethod]
    [DataRow("package")]
    [DataRow("property")]
    [DataRow("sdk")]
    [DataRow("exclude")]
    public void IncludeDirective_IdenticalDuplicateDirectives(string directiveKind)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        var utilPath = Path.Join(testInstance.Path, "Util.cs");

        string programDirective;
        string utilDirective;

        switch (directiveKind)
        {
            case "package":
                programDirective = "#:package System.CommandLine@2.0.0-beta4.22272.1";
                utilDirective = "#:package System.CommandLine@2.0.0-beta4.22272.1";
                break;
            case "property":
                programDirective = "#:property MyProp=Value";
                utilDirective = "#:property MyProp=Value";
                break;
            case "sdk":
                programDirective = "#:sdk Microsoft.NET.Sdk";
                utilDirective = "#:sdk Microsoft.NET.Sdk";
                break;
            case "exclude":
                programDirective = "#:exclude Helper.cs";
                utilDirective = "#:exclude Helper.cs";
                break;
            default:
                throw new ArgumentException($"Unsupported directive kind '{directiveKind}'.", nameof(directiveKind));
        }

        File.WriteAllText(programPath, $"""
            #!/usr/bin/env dotnet
            #:include Util.cs
            {programDirective}
            Console.WriteLine("Hello");
            """);

        File.WriteAllText(utilPath, $$"""
            {{utilDirective}}
            static class Util { }
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello");
    }

    [TestMethod]
    public void IncludeDirective_IdenticalDuplicateIncludeDirectivesAreAllowed()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        var utilPath = Path.Join(testInstance.Path, "Util.cs");

        File.WriteAllText(programPath, """
            #!/usr/bin/env dotnet
            #:include Util.cs
            #:include Helper.cs
            Console.WriteLine("Hello");
            """);

        File.WriteAllText(utilPath, """
            #:include Helper.cs
            static class Util { }
            """);

        var helperPath = Path.Join(testInstance.Path, "Helper.cs");
        File.WriteAllText(helperPath, """
            static class Helper { }
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            // warning CS2002: Source file 'Helper.cs' specified multiple times
            .And.HaveStdOutContaining("warning CS2002")
            .And.HaveStdOutContaining(helperPath)
            .And.HaveStdOutContaining("Hello");
    }

    /// <summary>
    /// Conflicting duplicate directives across <c>#:include</c>'d files should be reported as errors.
    /// Note: <c>#:project</c>, <c>#:ref</c>, <c>#:include</c>, and <c>#:exclude</c> duplicates are allowed.
    /// </summary>
    [TestMethod]
    [DataRow("package")]
    [DataRow("property")]
    [DataRow("sdk")]
    public void IncludeDirective_ConflictingDuplicateDirectives(string directiveKind)
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");
        var utilPath = Path.Join(testInstance.Path, "Util.cs");

        string programDirective;
        string utilDirective;
        string duplicateTypeAndName;

        switch (directiveKind)
        {
            case "package":
                programDirective = "#:package System.CommandLine@2.0.0-beta4.22272.1";
                utilDirective = "#:package System.CommandLine@2.0.0-beta4.22537.1";
                duplicateTypeAndName = "#:package System.CommandLine";
                break;
            case "property":
                programDirective = "#:property MyProp=Value1";
                utilDirective = "#:property MyProp=Value2";
                duplicateTypeAndName = "#:property MyProp";
                break;
            case "sdk":
                programDirective = "#:sdk Microsoft.NET.Sdk";
                utilDirective = "#:sdk Microsoft.NET.Sdk@9.0.0";
                duplicateTypeAndName = "#:sdk Microsoft.NET.Sdk";
                break;
            default:
                throw new ArgumentException($"Unsupported directive kind '{directiveKind}'.", nameof(directiveKind));
        }

        File.WriteAllText(programPath, $"""
            #!/usr/bin/env dotnet
            #:include Util.cs
            {programDirective}
            Console.WriteLine("Hello");
            """);

        File.WriteAllText(utilPath, $$"""
            {{utilDirective}}
            static class Util { }
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Fail()
            .And.HaveStdErrContaining(DirectiveError(utilPath, 1, FileBasedProgramsResources.DuplicateDirective, duplicateTypeAndName));
    }

    [TestMethod]
    public void IncludeDirective_IncludeAndExcludeSamePathAreAllowed()
    {
        var testInstance = TestAssetsManager.CreateTestDirectory();

        var programPath = Path.Join(testInstance.Path, "Program.cs");

        File.WriteAllText(programPath, """
            #!/usr/bin/env dotnet
            #:include Helper.cs
            #:exclude Helper.cs
            Console.WriteLine("Hello");
            """);

        File.WriteAllText(Path.Join(testInstance.Path, "Helper.cs"), """
            #error This file should not be compiled.
            """);

        new DotnetCommand(Log, "run", "Program.cs")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello");
    }
}
