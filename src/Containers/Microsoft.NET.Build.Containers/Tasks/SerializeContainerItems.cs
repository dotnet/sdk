// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Build.Containers.Tasks;

/// <summary>
/// Serializes container items into a delimiter-safe property value and deserializes them back into items.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SerializeContainerItems : Microsoft.Build.Utilities.Task
{
    /// <summary>
    /// Gets or sets the container items to serialize or the items produced by deserialization.
    /// Each item uses its identity and the metadata selected by <see cref="MetadataNames"/>.
    /// </summary>
    [Output]
    public ITaskItem[] Items { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>
    /// Gets or sets the Base64-encoded JSON representation of the container items.
    /// </summary>
    [Output]
    public string SerializedItems { get; set; } = "";

    /// <summary>
    /// Gets or sets whether to deserialize <see cref="SerializedItems"/> into <see cref="Items"/>.
    /// </summary>
    public bool Deserialize { get; set; }

    /// <summary>
    /// Gets or sets the metadata names used in order for serialization and deserialization.
    /// </summary>
    public string[] MetadataNames { get; set; } = ["Value"];

    public override bool Execute()
    {
        if (!Deserialize)
        {
            // Preserve MSBuild's escaped values inside a delimiter-safe property.
            var items = new string[Items.Length][];
            for (int i = 0; i < Items.Length; i++)
            {
                if (Items[i] is not ITaskItem2 item)
                {
                    Log.LogError("Container items must support MSBuild escaped metadata.");
                    return false;
                }

                var values = new string[MetadataNames.Length + 1];
                values[0] = item.EvaluatedIncludeEscaped;
                for (int j = 0; j < MetadataNames.Length; j++)
                {
                    values[j + 1] = item.GetMetadataValueEscaped(MetadataNames[j]);
                }

                items[i] = values;
            }

            SerializedItems = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(items));
            return true;
        }

        try
        {
            string[][]? items = JsonSerializer.Deserialize<string[][]>(Convert.FromBase64String(SerializedItems));
            if (items is null || items.Any(item => item is null || item.Length != MetadataNames.Length + 1 || item.Any(value => value is null)))
            {
                throw new InvalidDataException("Invalid serialized container items.");
            }

            Items = items.Select(item =>
            {
                var result = new TaskItem(item[0], treatAsFilePath: false);
                for (int i = 0; i < MetadataNames.Length; i++)
                {
                    result.SetMetadata(MetadataNames[i], item[i + 1]);
                }

                return (ITaskItem)result;
            }).ToArray();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidDataException)
        {
            Log.LogErrorFromException(ex);
            return false;
        }
    }
}
