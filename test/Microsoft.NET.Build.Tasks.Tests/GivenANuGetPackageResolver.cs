// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using NuGet.ProjectModel;
using NuGet.Versioning;

namespace Microsoft.NET.Build.Tasks.UnitTests
{
    [TestClass]
    public class GivenANuGetPackageResolver
    {
        private static readonly LockFileTargetLibrary s_package = new()
        {
            Name = "Newtonsoft.Json",
            Version = NuGetVersion.Parse("13.0.3"),
        };

        [TestMethod]
        public void ItReportsAMissingFallbackFolderAsAnActionableError()
        {
            var userPackageFolder = CreateTempDirectory("nuget-resolver-user-");
            var missingFallbackFolder = Path.Combine(Path.GetTempPath(), "nuget-resolver-missing-" + Guid.NewGuid().ToString("N"));
            try
            {
                Action act = () => NuGetPackageResolver.CreateResolver(new[] { userPackageFolder, missingFallbackFolder });

                act.Should().ThrowExactly<BuildErrorException>()
                    .WithMessage($"NETSDK1248: The package folder '{missingFallbackFolder}' listed in the project assets file does not exist.*");
            }
            finally
            {
                Directory.Delete(userPackageFolder, true);
            }
        }

        [TestMethod]
        public void ItReportsAMissingUserPackageFolderWhenAPackageCannotBeResolved()
        {
            var missingUserPackageFolder = Path.Combine(Path.GetTempPath(), "nuget-resolver-missing-" + Guid.NewGuid().ToString("N"));
            var resolver = NuGetPackageResolver.CreateResolver(new[] { missingUserPackageFolder });

            Action act = () => resolver.ResolvePackageAssetPath(s_package, "lib/net6.0/Newtonsoft.Json.dll");

            act.Should().ThrowExactly<BuildErrorException>()
                .WithMessage($"NETSDK1248: The package folder '{missingUserPackageFolder}' listed in the project assets file does not exist.*");
        }

        [TestMethod]
        public void ItReportsPackageNotFoundWhenThePackageFolderExists()
        {
            var userPackageFolder = CreateTempDirectory("nuget-resolver-user-");
            try
            {
                var resolver = NuGetPackageResolver.CreateResolver(new[] { userPackageFolder });

                Action act = () => resolver.ResolvePackageAssetPath(s_package, "lib/net6.0/Newtonsoft.Json.dll");

                act.Should().ThrowExactly<BuildErrorException>()
                    .WithMessage("NETSDK1064: Package Newtonsoft.Json, version 13.0.3 was not found.*");
            }
            finally
            {
                Directory.Delete(userPackageFolder, true);
            }
        }

        private static string CreateTempDirectory(string prefix)
        {
            var path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
