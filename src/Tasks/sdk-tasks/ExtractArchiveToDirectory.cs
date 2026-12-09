// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

#if !NETFRAMEWORK
using System.Formats.Tar;
#endif
using System.IO.Compression;

namespace Microsoft.DotNet.Build.Tasks
{
    /// <summary>
    /// Extracts a .zip or .tar.gz file to a directory.
    /// </summary>
    public sealed class ExtractArchiveToDirectory : ToolTask
    {
        /// <summary>
        /// The path to the archive to extract.
        /// </summary>
        [Required]
        public string SourceArchive { get; set; }

        /// <summary>
        /// An optional uncompressed TAR prepared while inventorying <see cref="SourceArchive"/>.
        /// </summary>
        public string UncompressedTarFile { get; set; }

        /// <summary>
        /// The path of the directory to which the archive should be extracted.
        /// </summary>
        [Required]
        public string DestinationDirectory { get; set; }

        /// <summary>
        /// Indicates if the destination directory should be cleaned if it already exists.
        /// </summary>
        public bool CleanDestination { get; set; }

        /// <summary>
        /// A list of directories, relative to the root of the archive to include. If empty all directories will be copied.
        /// </summary>
        public ITaskItem[] DirectoriesToCopy { get; set; }

        protected override bool ValidateParameters()
        {
            base.ValidateParameters();

            var retVal = true;

            if (Directory.Exists(DestinationDirectory) && CleanDestination == true)
            {
                Log.LogMessage(MessageImportance.Low, "'{0}' already exists, trying to delete before unzipping...", DestinationDirectory);
                Directory.Delete(DestinationDirectory, recursive: true);
            }

            if (!File.Exists(SourceArchive))
            {
                Log.LogError($"SourceArchive '{SourceArchive} does not exist.");

                retVal = false;
            }

            if (retVal)
            {
                Log.LogMessage($"Creating Directory {DestinationDirectory}");
                Directory.CreateDirectory(DestinationDirectory);
            }
            
            return retVal;
        }

        public override bool Execute()
        {
            bool retVal = true;
            bool isZipArchive = Path.GetExtension(SourceArchive).Equals(".zip", StringComparison.OrdinalIgnoreCase);
            bool isTarballArchive = SourceArchive.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase);

            //  Inherits from ToolTask in order to shell out to tar for complete extraction
            //  If the file is a .zip, then don't call the base Execute method, just run as a normal task
            //  If the file is a .tar.gz, and DirectoriesToCopy isn't empty, also run a normal task.
            if (isZipArchive || isTarballArchive)
            {
                if (ValidateParameters())
                {
                    if (DirectoriesToCopy != null && DirectoriesToCopy.Length != 0)
                    {
                        // Partial archive extraction
                        if (isZipArchive)
                        {
                            using var zip = new ZipArchive(File.OpenRead(SourceArchive));
                            string fullDestDirPath = GetFullDirectoryPathWithSeperator(DestinationDirectory);

                            foreach (var entry in zip.Entries)
                            {
                                if (entry.Name.Length > 0 && ShouldExtractItem(entry.FullName))
                                {
                                    string destinationPath = Path.GetFullPath(Path.Combine(DestinationDirectory, entry.FullName));

                                    CheckDestinationPath(destinationPath, fullDestDirPath);

                                    Directory.CreateDirectory(Path.GetDirectoryName(destinationPath));

                                    Log.LogMessage(Path.GetDirectoryName(entry.FullName));
                                    entry.ExtractToFile(destinationPath);
                                }
                            }
                        }
                        else
                        {
#if NETFRAMEWORK
                            // Run the base tool, which uses external 'tar' command
                            retVal = base.Execute();
#else
                            if (!string.IsNullOrEmpty(UncompressedTarFile))
                            {
                                using FileStream tar = File.OpenRead(UncompressedTarFile);
                                ExtractTarEntries(tar);
                            }
                            else
                            {
                                using FileStream compressedFileStream = File.OpenRead(SourceArchive);
                                using var decompressor = new GZipStream(compressedFileStream, CompressionMode.Decompress);
                                using var decompressedStream = new MemoryStream();
                                decompressor.CopyTo(decompressedStream);
                                decompressedStream.Position = 0;
                                ExtractTarEntries(decompressedStream);
                            }
#endif
                        }
                    }
                    else
                    {
                        // Complete archive extraction
                        if (isZipArchive)
                        {
#if NETFRAMEWORK
                            //  .NET Framework doesn't have overload to overwrite files
                            ZipFile.ExtractToDirectory(SourceArchive, DestinationDirectory);
#else

                            ZipFile.ExtractToDirectory(SourceArchive, DestinationDirectory, overwriteFiles: true);
#endif
                        }
                        else
                        {
                            // Run the base tool, which uses external 'tar' command
                            retVal = base.Execute();
                        }
                    }
                }
                else
                {
                    retVal = false;
                }
            }
            else
            {
                retVal = base.Execute();
            }

            if (!retVal)
            {
                Log.LogMessage($"Deleting Directory {DestinationDirectory}");
                Directory.Delete(DestinationDirectory);
            }

            return retVal;
        }

#if !NETFRAMEWORK
        private void ExtractTarEntries(Stream tar)
        {
            string fullDestDirPath = GetFullDirectoryPathWithSeperator(DestinationDirectory);
            using var reader = new TarReader(tar, leaveOpen: true);
            while (reader.GetNextEntry() is TarEntry entry)
            {
                if (entry.EntryType != TarEntryType.Directory)
                {
                    string entryName = entry.Name.StartsWith("./", StringComparison.Ordinal) ? entry.Name[2..] : entry.Name;
                    if (ShouldExtractItem(entryName))
                    {
                        string destinationPath = Path.GetFullPath(Path.Combine(DestinationDirectory, entryName));
                        CheckDestinationPath(destinationPath, fullDestDirPath);
                        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath));
                        Log.LogMessage(entryName);
                        entry.ExtractToFile(destinationPath, overwrite: true);
                    }
                }
            }
        }
#endif

        private string GetFullDirectoryPathWithSeperator(string directory)
        {
            string fullDirectoryPath = Path.GetFullPath(directory);

            if (!fullDirectoryPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                fullDirectoryPath = string.Concat(fullDirectoryPath, Path.DirectorySeparatorChar);
            }

            return fullDirectoryPath;
        }

        private void CheckDestinationPath(string destinationFileName, string fullDestDirPath)
        {
            if (!destinationFileName.StartsWith(fullDestDirPath, StringComparison.Ordinal))
            {
                throw new System.InvalidOperationException("Entry is outside the target dir: " + destinationFileName);
            }
        }

        // Keep this boundary rule aligned with GetArchiveLayout so inventory and extraction select the same entries.
        private bool ShouldExtractItem(string path) => DirectoriesToCopy?.Any(p =>
            path.StartsWith(p.ItemSpec, StringComparison.Ordinal)
            && (path.Length == p.ItemSpec.Length || path[p.ItemSpec.Length] == '/')) ?? false;

        protected override string ToolName => "tar";

        protected override MessageImportance StandardOutputLoggingImportance => MessageImportance.High;

        protected override string GenerateFullPathToTool() => "tar";

        protected override string GenerateCommandLineCommands()
        {
            var commandLine = new CommandLineBuilder();
            commandLine.AppendSwitch("xf");
            commandLine.AppendFileNameIfNotNull(string.IsNullOrEmpty(UncompressedTarFile) ? SourceArchive : UncompressedTarFile);
            commandLine.AppendSwitch("-C");
            commandLine.AppendFileNameIfNotNull(DestinationDirectory);
            return commandLine.ToString();
        }
    }
}
