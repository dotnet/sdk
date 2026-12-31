// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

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

        // Windows does not allow deleting a directory that a process is using as its current directory.
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
        [DataRow("--version", "0")]
        [DataRow("--version", "1")]
        [DataRow("--info", "0")]
        [DataRow("--info", "1")]
        public void GivenADeletedCurrentDirectoryItExecutesInformationalOptionsSuccessfully(string option, string enableAot)
        {
            string directory = Path.Combine(TestAssetsManager.CreateTestDirectory(identifier: option + enableAot).Path, "deleted");
            Directory.CreateDirectory(directory);

            new RunExeCommand(Log, "/bin/sh", "-c", "cd \"$1\" && rmdir \"$1\" && exec \"$2\" \"$3\"",
                    "sh", directory, SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath, option)
                .WithEnvironmentVariable("DOTNET_CLI_ENABLEAOT", enableAot)
                // Collecting telemetry properties also reads the current directory.
                .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "false")
                .WithEnvironmentVariable("DOTNET_CLI_TELEMETRY_DISABLE_TRACE_EXPORT", "true")
                .Execute()
                .Should().Pass()
                    .And.NotHaveStdErrContaining("Exception");

            Directory.Exists(directory).Should().BeFalse();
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
    }
}
