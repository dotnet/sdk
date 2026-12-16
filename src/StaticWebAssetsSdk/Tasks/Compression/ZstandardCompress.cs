// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace Microsoft.AspNetCore.StaticWebAssets.Tasks;

public class ZstandardCompress : ToolCompressTask
{
    private const int MinCompressionLevel = -131072;
    private const int MaxCompressionLevel = 22;

    protected override string CommandName => "zstd";

    protected override bool ValidateParameters()
    {
        if (!string.IsNullOrEmpty(CompressionLevel) &&
            (!int.TryParse(CompressionLevel, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var level) ||
             level < MinCompressionLevel ||
             level > MaxCompressionLevel))
        {
            Log.LogError(
                "The Zstandard compression level '{0}' is not valid. Use an integer from {1} to {2}.",
                CompressionLevel,
                MinCompressionLevel,
                MaxCompressionLevel);
            return false;
        }

        return base.ValidateParameters();
    }
}
