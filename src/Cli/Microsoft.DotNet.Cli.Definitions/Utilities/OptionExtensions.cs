// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.ObjectModel;
using System.CommandLine;
using Microsoft.DotNet.Cli.CommandLine;

namespace Microsoft.DotNet.Cli;

public static class OptionExtensions
{
    public static Option<T> AsHidden<T>(this Option<T> o)
    {
        o.Hidden = true;
        return o;
    }

    public static Option<T> WithDescription<T>(this Option<T> o, string description)
    {
        o.Description = description;
        return o;
    }

    public static Option<T> DisableAllowMultipleArgumentsPerToken<T>(this Option<T> o)
    {
        o.AllowMultipleArgumentsPerToken = false;
        return o;
    }

    /// <summary>
    /// Set up an option to be forwarded as an output path to MSBuild
    /// </summary>
    /// <param name="option">The command line option</param>
    /// <param name="outputPropertyName">The property name for the output path (such as OutputPath or PublishDir)</param>
    /// <param name="surroundWithDoubleQuotes">Whether the path should be surrounded with double quotes.  This may not be necessary but preserves the previous behavior of "dotnet test"</param>
    /// <param name="escapePropertyValue">
    /// Escapes the literal full path for MSBuild before any quoting. The managed CLI supplies MSBuild's escaping;
    /// other consumers of these definitions (such as dotnet-watch) keep forwarding the unescaped path.
    /// </param>
    /// <returns>The option</returns>
    public static Option<string> ForwardAsOutputPath(this Option<string> option, string outputPropertyName, bool surroundWithDoubleQuotes = false, Func<string, string>? escapePropertyValue = null)
    {
        return option.SetForwardingFunction((string? o) =>
        {
            if (o is null)
            {
                return [];
            }
            string argVal = GetFullPathFromArgument(o);
            if (!Path.EndsInDirectorySeparator(argVal))
            {
                argVal += Path.DirectorySeparatorChar;
            }
            return [
                $"--property:{outputPropertyName}={FormatPathPropertyValue(argVal, surroundWithDoubleQuotes, escapePropertyValue)}",
                "--property:_CommandLineDefinedOutputPath=true"
            ];
        });
    }

    /// <summary>
    /// Set up an option whose value is a file system path to be forwarded to MSBuild as the full path in <paramref name="propertyName"/>.
    /// </summary>
    /// <param name="option">The command line option</param>
    /// <param name="propertyName">The MSBuild property that receives the full path</param>
    /// <param name="surroundWithDoubleQuotes">Whether the path should be surrounded with double quotes</param>
    /// <param name="escapePropertyValue">
    /// Escapes the literal full path for MSBuild before any quoting. The managed CLI supplies MSBuild's escaping;
    /// other consumers of these definitions (such as dotnet-watch) keep forwarding the unescaped path.
    /// </param>
    /// <returns>The option</returns>
    public static Option<string> ForwardAsPathProperty(this Option<string> option, string propertyName, bool surroundWithDoubleQuotes = false, Func<string, string>? escapePropertyValue = null)
    {
        return option.SetForwardingFunction((string? o) =>
            o is null
                ? []
                : [$"--property:{propertyName}={FormatPathPropertyValue(GetFullPathFromArgument(o), surroundWithDoubleQuotes, escapePropertyValue)}"]);
    }

    private static string GetFullPathFromArgument(string path)
        => CommandDirectoryContext.GetFullPath(TrimTrailingQuoteOnWindows(path));

    /// <summary>
    /// On Windows, a quoted path with a trailing separator such as <c>-o "C:\dir\"</c> is parsed with the trailing
    /// <c>\"</c> as an escaped literal quote, so the CLI receives <c>C:\dir"</c>. A double quote is not valid in a
    /// Windows path, so trailing quotes are removed to forward the intended directory instead of an escaped quote.
    /// </summary>
    internal static string TrimTrailingQuoteOnWindows(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return path;
        }

        string trimmed = path.TrimEnd('"');
        return trimmed.Length > 0 ? trimmed : path;
    }

    private static string FormatPathPropertyValue(string fullPath, bool surroundWithDoubleQuotes, Func<string, string>? escapePropertyValue)
    {
        string propertyValue = escapePropertyValue is null ? fullPath : escapePropertyValue(fullPath);
        //  Quote after escaping so the quotes remain MSBuild command-line syntax rather than part of the literal path.
        return surroundWithDoubleQuotes ? MSBuildPropertyParser.SurroundWithDoubleQuotes(propertyValue) : propertyValue;
    }

    /// <summary>
    /// Set up an option to be forwarded as an MSBuild property
    /// This will parse the values as MSBuild properties and forward them in the format <c>optionName:key=value</c>.
    /// For example, if the option is named "--property", and the values are "A=B" and "C=D", it will be forwarded as:
    /// <c>--property:A=B --property:C=D</c>.
    /// This is useful for options that can take multiple key-value pairs, such as --property.
    /// </summary>
    public static Option<ReadOnlyDictionary<string, string>?> ForwardAsMSBuildProperty(this Option<ReadOnlyDictionary<string, string>?> option) =>
        option.SetForwardingFunction(propertyDict => ForwardedMSBuildPropertyValues(propertyDict, option.Name));

    private static IEnumerable<string> ForwardedMSBuildPropertyValues(ReadOnlyDictionary<string, string>? properties, string optionName)
    {
        if (properties is null || properties.Count == 0)
        {
            return Enumerable.Empty<string>();
        }

        return properties.Select(kv => $"{optionName}:{kv.Key}={kv.Value}");
    }
}
