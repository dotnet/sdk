// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.CommandLine;
using System.IO.Compression;

namespace Microsoft.NET.Sdk.StaticWebAssets.Tool;

internal static class Program
{
    private const int DefaultZstandardQuality = 19;
    private const int MaxHttpZstandardWindowLog2 = 23;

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
            return CompressFiles(
                parseResults.GetValue(sourcesOption),
                parseResults.GetValue(outputsOption),
                (source, output) => new BrotliStream(output, c));
        });

        Command zstd = new("zstd");

        Option<int> qualityOption = new("-c")
        {
            DefaultValueFactory = (_) => DefaultZstandardQuality,
            Description = "The quality level for the Zstandard compression algorithm, from 1 to 22."
        };

        zstd.Add(qualityOption);
        zstd.Add(sourcesOption);
        zstd.Add(outputsOption);

        rootCommand.Add(zstd);

        zstd.SetAction((ParseResult parseResults) =>
        {
            var options = new ZstandardCompressionOptions
            {
                Quality = parseResults.GetValue(qualityOption),
                // Browsers reject 'zstd' content encoded responses that use a window larger than 8 MB (RFC 9659).
                WindowLog2 = MaxHttpZstandardWindowLog2,
            };

            return CompressFiles(
                parseResults.GetValue(sourcesOption),
                parseResults.GetValue(outputsOption),
                (source, output) =>
                {
                    var stream = new ZstandardStream(output, options, leaveOpen: false);
                    stream.SetSourceLength(source.Length);
                    return stream;
                });
        });

        return rootCommand.Parse(args).Invoke();
    }

    private static int CompressFiles(List<string> sources, List<string> outputs, Func<Stream, Stream, Stream> createCompressionStream)
    {
        var failed = false;
        Parallel.For(0, sources.Count, i =>
        {
            var source = sources[i];
            var output = outputs[i];
            try
            {
                using var sourceStream = File.OpenRead(source);
                using var fileStream = new FileStream(output, FileMode.Create);

                using var stream = createCompressionStream(sourceStream, fileStream);
                sourceStream.CopyTo(stream);
            }
            catch (Exception ex)
            {
                failed = true;
                Console.Error.WriteLine($"Error compressing '{source}' into '{output}'");
                Console.Error.WriteLine(ex.ToString());

                // A partial output would be considered up to date by the next incremental build.
                try
                {
                    File.Delete(output);
                }
                catch (Exception deleteException)
                {
                    Console.Error.WriteLine($"Error deleting '{output}'");
                    Console.Error.WriteLine(deleteException.ToString());
                }
            }
        });

        return failed ? 1 : 0;
    }
}
