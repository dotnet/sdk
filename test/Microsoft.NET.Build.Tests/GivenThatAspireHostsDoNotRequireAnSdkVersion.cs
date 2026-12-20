// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

namespace Microsoft.NET.Build.Tests
{
    [TestClass]
    public class GivenThatAspireHostsDoNotRequireAnSdkVersion : SdkTest
    {
        [TestMethod]
        public void It_does_not_error_when_Aspire_host_has_no_SDK_version()
        {
            var testProject = new TestProject()
            {
                Name = "AspireHost",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            testProject.AdditionalProperties["IsAspireHost"] = "true";

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            new BuildCommand(testAsset).Execute()
                .Should()
                .Pass()
                .And
                .NotHaveStdOutContaining("NETSDK1228");
        }
    }
}
