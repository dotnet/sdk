// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.NET.Build.Tests
{
    [TestClass]
    public class EvaluatorFastPathTests : SdkTest
    {
        [TestMethod]
        public void FastPathDoesNotNeedReflection()
        {
            var testAsset = TestAssetsManager
                .CopyTestAsset("MSBuildBareBonesProject")
                .WithSource();
            // Temporarily disable MT mode until the fix for https://github.com/dotnet/msbuild/issues/15479 reaches the SDK.
            var command = new MSBuildCommand(testAsset, string.Empty);
            command
                .WithEnvironmentVariable("MSBuildLogPropertyFunctionsRequiringReflection", "true")
                .WithWorkingDirectory(testAsset.Path);
            command
                .ExecuteWithoutRestore("-mt:false")
                .Should()
                .Pass();

            var logPath = Path.Combine(testAsset.Path, "PropertyFunctionsRequiringReflection");
            File.Exists(logPath).Should().BeFalse();
        }

        [TestMethod]
        [DataRow("console")]
        [DataRow("webapp")]
        public void EnsureDotnetCommonProjectPropertyFunctionsOnFastPath(string alias)
        {
            var testDir = TestAssetsManager.CreateTestDirectory().Path;

            new DotnetNewCommand(Log, alias)
                .WithoutCustomHive()
                .WithWorkingDirectory(testDir)
                .Execute()
                .Should()
                .Pass();

            // Temporarily disable MT mode until the fix for https://github.com/dotnet/msbuild/issues/15479 reaches the SDK.
            new DotnetBuildCommand(Log)
                .WithWorkingDirectory(testDir)
                .WithEnvironmentVariable("MSBuildLogPropertyFunctionsRequiringReflection", "true")
                .Execute("-mt:false")
                .Should()
                .Pass();

            var logPath = Path.Combine(testDir, "PropertyFunctionsRequiringReflection");

            // MSBuild creates the log only when a property function falls back to reflection, so no file
            // means every property function used a fast path.
            if (!File.Exists(logPath))
            {
                return;
            }

            // Functions from Microsoft.Build.Utilities.ToolLocationHelper are pending to add fast path,
            // tracked by https://github.com/dotnet/msbuild/issues/10411.
            const string ToolLocationHelper_GetPlatformSDKLocation = "ReceiverType=Microsoft.Build.Utilities.ToolLocationHelper; ObjectInstanceType=; MethodName=GetPlatformSDKLocation(String, String)";
            const string ToolLocationHelper_GetPlatformSDKDisplayName = "ReceiverType=Microsoft.Build.Utilities.ToolLocationHelper; ObjectInstanceType=; MethodName=GetPlatformSDKDisplayName(String, String)";

            // The dotnet-watch browser tools targets read checked-in JavaScript templates as exact
            // multiline text. Add a dedicated MSBuild fast path before removing this exception.
            const string File_ReadAllText = "ReceiverType=System.IO.File; ObjectInstanceType=; MethodName=ReadAllText(String)";

            var lines = File.ReadAllLines(logPath);
            var allOnFastPathWithExceptions = lines.All(static l =>
                ToolLocationHelper_GetPlatformSDKLocation.Equals(l) ||
                ToolLocationHelper_GetPlatformSDKDisplayName.Equals(l) ||
                File_ReadAllText.Equals(l));
            allOnFastPathWithExceptions.Should().BeTrue("If this test fails, file a bug to add the new fast path in MSBuild like https://github.com/dotnet/msbuild/issues/12029. You may add an exclusion with a comment in this test while that is in process.");
        }
    }
}
