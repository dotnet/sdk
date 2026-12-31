// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Buffers;
using System.Collections.Concurrent;
using System.CommandLine;
using System.IO.Compression;

namespace Microsoft.NET.Sdk.StaticWebAssets.Tool;

internal static class Program
{
    private const string ParallelCompressionSwitch = "System.IO.Compression.Brotli.EnableParallelCompression";
    private const int MinParallelFileSize = 8 * 1024 * 1024;
    private const int ParallelBatchSize = 32 * 1024 * 1024;

    private enum FileCompressionMode
    {
        Stream,
        DeferLargeFiles,
        BatchLargeFile,
    }

    public static int Main(string[] args)
    {
        RootCommand rootCommand = new();
        Command brotli = new("brotli");

        Option<CompressionLevel> compressionLevelOption = new("-c")
        {
            DefaultValueFactory = (_) => CompressionLevel.SmallestSize,
            Description = "System.IO.Compression.CompressionLevel for the Brotli compression algorithm."
        };
        Option<List<string>> sourcesOption = new("-s")
        {
            Description = "A list of files to compress.",
            AllowMultipleArgumentsPerToken = false
        };
        Option<List<string>> outputsOption = new("-o")
        {
            Description = "The filenames to output the compressed file to.",
            AllowMultipleArgumentsPerToken = false
        };

        brotli.Add(compressionLevelOption);
        brotli.Add(sourcesOption);
        brotli.Add(outputsOption);

        rootCommand.Add(brotli);

        brotli.SetAction((ParseResult parseResults) =>
        {
            var c = parseResults.GetValue(compressionLevelOption);
            var s = parseResults.GetValue(sourcesOption);
            var o = parseResults.GetValue(outputsOption);

            return CompressFiles(s, o, c);
        });

        return rootCommand.Parse(args).Invoke();
    }

    private static int CompressFiles(List<string> sources, List<string> outputs, CompressionLevel compressionLevel)
    {
        ConcurrentQueue<int> deferredFiles = null;
        if (compressionLevel == CompressionLevel.SmallestSize &&
            AppContext.TryGetSwitch(ParallelCompressionSwitch, out bool enabled) && enabled &&
            Environment.Is64BitProcess && Environment.ProcessorCount > 1)
        {
            deferredFiles = new();
        }

        FileCompressionMode initialMode = deferredFiles is null
            ? FileCompressionMode.Stream
            : FileCompressionMode.DeferLargeFiles;
        Parallel.For(0, sources.Count, i => CompressFile(i, initialMode));

        if (deferredFiles is null || deferredFiles.IsEmpty)
        {
            return 0;
        }

        // Prefer parallelism across files when more than one qualifies.
        if (deferredFiles.Count == 1 && deferredFiles.TryPeek(out int index))
        {
            return CompressFile(index, FileCompressionMode.BatchLargeFile);
        }

        Parallel.ForEach(deferredFiles, i => CompressFile(i, FileCompressionMode.Stream));
        return 0;

        int CompressFile(int i, FileCompressionMode mode)
        {
            string source = sources[i];
            string output = outputs[i];
            bool batched = false;
            try
            {
                using var sourceStream = File.OpenRead(source);
                if (mode != FileCompressionMode.Stream && sourceStream.CanSeek)
                {
                    // Recheck the open file after deferral.
                    long length = sourceStream.Length;
                    if (length >= MinParallelFileSize)
                    {
                        if (mode == FileCompressionMode.DeferLargeFiles)
                        {
                            deferredFiles.Enqueue(i);
                            return 0;
                        }

                        batched = true;
                        if (TryCompressFileInBatches(sourceStream, output, length))
                        {
                            return 0;
                        }

                        batched = false;
                        Console.WriteLine($"Using streaming Brotli compression for '{source}' because the batch buffer could not be allocated.");
                    }
                }

                using var fileStream = new FileStream(output, FileMode.Create);
                using var stream = new BrotliStream(fileStream, compressionLevel);
                sourceStream.CopyTo(stream);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error compressing '{source}' into '{output}'");
                Console.Error.WriteLine(ex.ToString());
                return batched ? 1 : 0;
            }
        }
    }

    private static bool TryCompressFileInBatches(FileStream source, string output, long length)
    {
        int batchSize = (int)Math.Min(length, ParallelBatchSize);
        byte[] buffer;
        try
        {
            buffer = ArrayPool<byte>.Shared.Rent(batchSize);
        }
        catch (OutOfMemoryException)
        {
            // The serial fallback can still use the same input handle.
            return false;
        }

        try
        {
            CompressAndPublishFile(source, output, length, buffer.AsSpan(0, batchSize));
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void CompressAndPublishFile(FileStream source, string output, long remaining, Span<byte> buffer)
    {
        string outputPath = Path.GetFullPath(output);
        string temporaryPath = Path.Combine(Path.GetDirectoryName(outputPath), $".{Guid.NewGuid():N}.tmp");
        bool deleteTemporaryFile = false;
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                deleteTemporaryFile = true;
                using var compressor = new BrotliStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
                while (remaining > 0)
                {
                    Span<byte> batch = buffer[..(int)Math.Min(remaining, buffer.Length)];
                    source.ReadExactly(batch);
                    compressor.Write(batch);
                    remaining -= batch.Length;
                }

                if (source.ReadByte() != -1)
                {
                    throw new IOException("The input file grew while it was being read.");
                }
            }

            // A same-directory move keeps a partial file out of the output path.
            File.Move(temporaryPath, outputPath, overwrite: true);
            deleteTemporaryFile = false;
        }
        finally
        {
            if (deleteTemporaryFile)
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Error deleting temporary Brotli output '{temporaryPath}': {ex.Message}");
                }
            }
        }
    }
}
