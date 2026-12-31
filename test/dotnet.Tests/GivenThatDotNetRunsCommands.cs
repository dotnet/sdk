// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Text.Json;
using Microsoft.DotNet.Configurer;
using LocalizableStrings = Microsoft.DotNet.Cli.Utils.LocalizableStrings;

namespace Microsoft.DotNet.Tests
{
    [TestClass]
    public class GivenThatDotNetRunsCommands : SdkTest
    {
        public GivenThatDotNetRunsCommands()
        {
        }

        [TestMethod]
        public void UnresolvedPlatformReferencesFailAsExpected()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithUnresolvedPlatformDependency", testAssetSubdirectory: "NonRestoredTestProjects")
                            .WithSource();

            new RestoreCommand(testInstance)
                .Execute("/p:SkipInvalidConfigurations=true")
                .Should()
                .Fail();

            new DotnetCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("crash")
                .Should().Fail()
                    .And.HaveStdErrContaining(LocalizableStrings.NoExecutableFoundMatchingCommandErrorMessage)
                    .And.HaveStdOutContaining(string.Format(LocalizableStrings.NoExecutableFoundMatchingCommand, "dotnet-crash"));
        }

        [TestMethod]
        [DataRow("")]
        [DataRow(null)]
        public void GivenAMissingHomeVariableItExecutesHelpCommandSuccessfully(string value)
        {
            new DotnetCommand(Log)
                .WithEnvironmentVariable(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "USERPROFILE" : "HOME", value)
                .WithEnvironmentVariable(CliFolderPathCalculator.DotnetHomeVariableName, "")
                .Execute("--help")
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining(LocalizableStrings.DotNetSdkInfo);
        }

        [TestMethod]
        public void GivenASpecifiedDotnetCliHomeVariableItPrintsUsageMessage()
        {
            var home = TestAssetsManager.CreateTestDirectory(identifier: "DOTNET_HOME").Path;

            new DotnetCommand(Log)
                .WithEnvironmentVariable(CliFolderPathCalculator.DotnetHomeVariableName, home)
                .Execute("-d", "help")
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining(
                    string.Format(
                        LocalizableStrings.DotnetCliHomeUsed,
                        home,
                        CliFolderPathCalculator.DotnetHomeVariableName));
        }

        [TestMethod]
        [DataRow("sln list --format json")]
        [DataRow("tool list --format json")]
        [DataRow("tool list --global --format json")]
        public void GivenDiagnosticsWithMachineReadableOutputItWritesDiagnosticsToStdErr(string command)
        {
            string[] args = command.Split(' ');
            var testDirectory = TestAssetsManager.CreateTestDirectory(identifier: string.Join("_", args)).Path;
            File.WriteAllText(Path.Combine(testDirectory, "App.slnx"), "<Solution />");
            var home = Path.Combine(testDirectory, "DOTNET_HOME");
            Directory.CreateDirectory(home);
            string diagnosticMessage = string.Format(
                LocalizableStrings.DotnetCliHomeUsed,
                home,
                CliFolderPathCalculator.DotnetHomeVariableName);

            var result = new DotnetCommand(Log)
                .WithWorkingDirectory(testDirectory)
                .WithEnvironmentVariable(CliFolderPathCalculator.DotnetHomeVariableName, home)
                // The global -d option is handled by the managed CLI.
                .WithEnvironmentVariable("DOTNET_CLI_ENABLEAOT", "false")
                .Execute(["-d", .. args]);

            result.Should().Pass()
                .And.HaveStdErrContaining(diagnosticMessage)
                .And.NotHaveStdOutContaining(diagnosticMessage);

            // stdout must remain a single valid JSON document.
            using JsonDocument document = JsonDocument.Parse(result.StdOut!);
            Assert.IsTrue(document.RootElement.ValueKind is JsonValueKind.Array or JsonValueKind.Object);
        }
    }
}
