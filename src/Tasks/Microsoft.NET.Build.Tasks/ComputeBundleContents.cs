// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Build.Framework;
using Microsoft.NET.HostModel.Bundle;

namespace Microsoft.NET.Build.Tasks
{
    /// <summary>
    /// Determines which files the single-file bundler will exclude from the bundle, without generating it.
    /// The excluded files are placed in the publish directory next to the bundle.
    /// </summary>
    [MSBuildMultiThreadableTask]
    public class ComputeBundleContents : TaskBase, IMultiThreadableTask
    {
        /// <inheritdoc />
        public TaskEnvironment TaskEnvironment { get; set; } = TaskEnvironment.Fallback;

        [Required]
        public ITaskItem[] FilesToBundle { get; set; } = null!;
        [Required]
        public string AppHostName { get; set; } = null!;
        [Required]
        public bool IncludeSymbols { get; set; }
        [Required]
        public bool IncludeNativeLibraries { get; set; }
        [Required]
        public bool IncludeAllContent { get; set; }
        [Required]
        public string TargetFrameworkVersion { get; set; } = null!;
        [Required]
        public string RuntimeIdentifier { get; set; } = null!;

        [Output]
        public ITaskItem[] ExcludedFiles { get; set; } = null!;

        protected override void ExecuteCore()
        {
            var bundler = new Bundler(
                AppHostName,
                TaskEnvironment.ProjectDirectory.Value,
                GenerateBundle.GetBundleOptions(IncludeNativeLibraries, IncludeAllContent, IncludeSymbols, enableCompression: false),
                GenerateBundle.GetTargetOS(RuntimeIdentifier),
                GenerateBundle.GetTargetArchitecture(RuntimeIdentifier),
                new Version(TargetFrameworkVersion));

            var items = new List<ITaskItem>(FilesToBundle.Length);
            var fileSpecs = new List<FileSpec>(FilesToBundle.Length);
            bool hasHost = false;
            foreach (ITaskItem item in FilesToBundle)
            {
                string sourcePath = TaskEnvironment.GetAbsolutePath(item.ItemSpec).Value;
                string relativePath = item.GetMetadata(MetadataKeys.RelativePath);
                if (relativePath == AppHostName)
                {
                    hasHost = true;
                }
                else if (!File.Exists(sourcePath))
                {
                    // The bundler classifies files by their contents. A missing file can't be classified,
                    // so leave it in the bundle inputs, where bundling reports it.
                    continue;
                }

                items.Add(item);
                fileSpecs.Add(new FileSpec(sourcePath, relativePath));
            }

            // The bundler requires a host entry, but doesn't read it to compute the bundle contents.
            if (!hasHost)
            {
                fileSpecs.Add(new FileSpec(AppHostName, AppHostName));
            }

            bundler.ComputeBundleContents(fileSpecs);
            ExcludedFiles = items.Where((item, i) => fileSpecs[i].Excluded).ToArray();
        }
    }
}
