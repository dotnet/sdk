// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using NuGet.Packaging;
using NuGet.ProjectModel;
using NuGet.Versioning;

namespace Microsoft.NET.Build.Tasks
{
    internal sealed class NuGetPackageResolver : IPackageResolver
    {
        private readonly FallbackPackagePathResolver _packagePathResolver;
        private readonly string _userPackageFolder;

        // Used when no package folders are provided, finds no packages.
        private static readonly NuGetPackageResolver s_noPackageFolderResolver = new();

        private NuGetPackageResolver()
        {
        }

        private NuGetPackageResolver(string userPackageFolder, IEnumerable<string> fallbackPackageFolders)
        {
            _userPackageFolder = userPackageFolder;
            _packagePathResolver = new FallbackPackagePathResolver(userPackageFolder, fallbackPackageFolders);
        }

        public string GetPackageDirectory(string packageId, NuGetVersion version)
            => _packagePathResolver?.GetPackageDirectory(packageId, version);

        public string GetPackageDirectory(string packageId, NuGetVersion version, out string packageRoot)
        {
            var packageInfo = _packagePathResolver?.GetPackageInfo(packageId, version);
            if (packageInfo == null)
            {
                packageRoot = null;
                return null;
            }

            packageRoot = packageInfo.PathResolver.RootPath;
            return packageInfo.PathResolver.GetInstallPath(packageId, version);
        }

        public string ResolvePackageAssetPath(LockFileTargetLibrary package, string relativePath)
        {
            string packagePath = GetPackageDirectory(package.Name, package.Version);

            if (packagePath == null)
            {
                // A missing package root usually means the assets file was restored on another OS or machine.
                if (_userPackageFolder != null && !Directory.Exists(_userPackageFolder))
                {
                    throw new BuildErrorException(
                        string.Format(Strings.AssetsFilePackageFolderNotFound, _userPackageFolder));
                }

                throw new BuildErrorException(
                    string.Format(Strings.PackageNotFound, package.Name, package.Version));
            }

            return Path.Combine(packagePath, NormalizeRelativePath(relativePath));
        }

        public static string NormalizeRelativePath(string relativePath)
            => relativePath.Replace('/', Path.DirectorySeparatorChar);

        public static NuGetPackageResolver CreateResolver(LockFile lockFile)
            => CreateResolver(lockFile.PackageFolders.Select(f => f.Path));

        public static NuGetPackageResolver CreateResolver(IEnumerable<string> packageFolders)
        {
            string userPackageFolder = packageFolders.FirstOrDefault();

            if (userPackageFolder == null)
            {
                return s_noPackageFolderResolver;
            }

            IEnumerable<string> fallbackPackageFolders = packageFolders.Skip(1);

            // FallbackPackagePathResolver throws a PackagingException for a missing fallback folder,
            // which surfaces as an unexpected task failure. Report it as an actionable build error instead.
            foreach (string fallbackPackageFolder in fallbackPackageFolders)
            {
                if (!Directory.Exists(fallbackPackageFolder))
                {
                    throw new BuildErrorException(
                        string.Format(Strings.AssetsFilePackageFolderNotFound, fallbackPackageFolder));
                }
            }

            return new NuGetPackageResolver(userPackageFolder, fallbackPackageFolders);
        }
    }
}
