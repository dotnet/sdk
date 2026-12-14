// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FluentAssertions.Execution;

namespace Microsoft.DotNet.Cli.Run.Tests;

/// <summary>
/// These tests cover the behavior of <c>dotnet run</c> when invoking the new <c>ComputeRunArguments</c> target.
/// </summary>
[TestClass]
public class GivenDotnetRunUsesTargetExtension : SdkTest
{

    public GivenDotnetRunUsesTargetExtension()
    {
    }

    [TestMethod]
    public void ItInvokesTheTargetAndRunsCustomLogic()
    {
        var testAppName = "DotnetRunTargetExtension";
        var testInstance = TestAssetsManager.CopyTestAsset(testAppName)
            .WithSource();
        var testProjectDirectory = testInstance.Path;

        var runResult = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testProjectDirectory)
            .Execute();

        using var scope = new AssertionScope("run outputs");

        // the run command should run the app in the test project directory,
        // so we should both check args and working directory
        runResult.Should()
            .Pass();

        runResult.Should()
            .HaveStdOutContaining("Args: extended");

        runResult.Should()
            .HaveStdOutContaining($"CWD: {testProjectDirectory}");
    }

    [TestMethod]
    public void ItIncludesDefaultCompileItemsWhenComputingRunArguments()
    {
        var testInstance = TestAssetsManager.CopyTestAsset(
                "DotnetRunTargetExtension",
                nameof(ItIncludesDefaultCompileItemsWhenComputingRunArguments))
            .WithSource();
        File.WriteAllText(Path.Combine(testInstance.Path, "Directory.Build.targets"), """
            <Project>
              <Target Name="VerifyDefaultCompileItems" BeforeTargets="ComputeRunArguments">
                <Error Condition="'@(Compile->WithMetadataValue('Identity', 'Program.cs'))' == ''"
                       Text="ComputeRunArguments must include SDK default Compile items." />
              </Target>
            </Project>
            """);

        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should()
            .Pass();
    }

    [TestMethod]
    public void ItShowsErrorsDuringCustomLogicExecution()
    {
        var testAppName = "DotnetRunTargetExtensionWithError";
        var testInstance = TestAssetsManager.CopyTestAsset(testAppName)
            .WithSource();
        var testProjectDirectory = testInstance.Path;

        var runResult = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testProjectDirectory)
            .Execute();

        using var scope = new AssertionScope("run outputs");

        // the run command should run the app in the test project directory,
        // so we should both check args and working directory
        runResult.Should()
            .Fail();

        runResult.Should()
            .HaveStdOutContaining("MYAPP001");

        runResult.Should()
            .HaveStdOutContaining($"MYAPP002");

    }
}
