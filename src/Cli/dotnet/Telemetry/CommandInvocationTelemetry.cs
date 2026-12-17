// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Utilities;

namespace Microsoft.DotNet.Cli.Telemetry;

/// <summary>Snapshots approved parser data before command actions can mutate the definition tree.</summary>
internal sealed class CommandInvocationTelemetry
{
    internal const string EventName = "command/complete";
    private readonly Dictionary<string, string?> _properties;

    internal static CommandInvocationTelemetry? Capture(ParseResult parseResult, string? globalJsonState)
    {
        try
        {
            return new(parseResult, globalJsonState);
        }
        catch (Exception exception)
        {
            // Telemetry must not prevent execution, including when native crypto is unavailable.
            Debug.WriteLine($"Failed to capture invocation telemetry: {exception}");
            return null;
        }
    }

    internal CommandInvocationTelemetry(ParseResult? parseResult, string? globalJsonState = null)
    {
        _properties = new(StringComparer.Ordinal)
        {
            ["command"] = "dotnet",
            ["commandKind"] = "unknown"
        };
        if (globalJsonState is not null)
        {
            _properties["globalJson"] = globalJsonState;
        }

        if (parseResult is null)
        {
            return;
        }

        _properties["parseError"] = parseResult.Errors.Count > 0 ? "true" : "false";
        _properties["help"] = parseResult.Action is PrintHelpAction ? "true" : "false";

        Stack<CommandResult> chain = new();
        for (CommandResult? command = parseResult.CommandResult; command is not null; command = command.Parent as CommandResult)
        {
            chain.Push(command);
        }

        List<string> names = [];
        bool dynamic = false;
        foreach (CommandResult command in chain)
        {
            // The root's Name can be the host executable (for example dn), so it is normalized.
            string name = command.Parent is null ? "dotnet"
                : command.Command.HashTelemetryName ? Sha256Hasher.HashWithNormalizedCasing(command.Command.Name)
                : command.Command.Name;
            dynamic |= command.Parent is not null && command.Command.HashTelemetryName;

            names.Add(name);
            if (parseResult.Errors.Count == 0)
            {
                CollectValues(parseResult, command);
            }
        }

        _properties["command"] = string.Join(" ", names);
        _properties["commandKind"] = dynamic ? "dynamic" : names.Count > 1 ? "built-in" : "root";

        if (names.Count == 1 && parseResult.CommandResult.Parent is null
            && parseResult.CommandResult.Children.OfType<ArgumentResult>().Any(a => a.Tokens.Count > 0))
        {
            _properties["commandKind"] = "external";
        }
    }

    private void CollectValues(ParseResult parseResult, CommandResult command)
    {
        IEnumerable<Symbol> symbols = command.Command.Options.Cast<Symbol>().Concat(command.Command.Arguments);
        foreach (Symbol definition in symbols)
        {
            SymbolResult? result = definition switch
            {
                Option option => parseResult.GetResult(option),
                Argument argument => parseResult.GetResult(argument),
                _ => null
            };
            Symbol? symbol = result switch
            {
                OptionResult { Implicit: false } option => option.Option,
                ArgumentResult argument when argument.Tokens.Count > 0 => argument.Argument,
                _ => null
            };
            if (result is null || symbol is null)
            {
                continue;
            }

            List<string> values = [];
            bool scalar = GetArity(symbol).MaximumNumberOfValues <= 1;
            TelemetryValuePolicy? policy = symbol.TelemetryPolicy;
            switch (policy?.Kind)
            {
                case null:
                    // Boolean and enum values come from a fixed, product-defined set and cannot carry user data,
                    // so they are collected without annotation.
                    if (IsBoolean(symbol) && GetValue(result) is bool value)
                    {
                        values.Add(value ? "true" : "false");
                    }
                    else if (IsEnum(symbol))
                    {
                        AddEnumValues(GetValue(result), values);
                    }
                    break;
                case TelemetryValuePolicy.CollectionKind.Presence:
                    values.Add("true");
                    scalar = true;
                    break;
                case TelemetryValuePolicy.CollectionKind.Hash:
                    values.AddRange(result.Tokens.Select(t => Sha256Hasher.HashWithNormalizedCasing(t.Value)));
                    break;
                case TelemetryValuePolicy.CollectionKind.AllowList:
                case TelemetryValuePolicy.CollectionKind.AllowListOrHash:
                    foreach (Token token in result.Tokens)
                    {
                        if (FindApprovedValue(policy, token.Value) is string approved)
                        {
                            values.Add(approved);
                        }
                        else if (policy.Kind == TelemetryValuePolicy.CollectionKind.AllowListOrHash)
                        {
                            values.Add(Sha256Hasher.HashWithNormalizedCasing(token.Value));
                        }
                    }
                    break;
            }

            if (values.Count > 0)
            {
                // The command property identifies the chain, so keys omit it. Commands are visited from
                // root to leaf, so the deepest command wins when the same name is supplied at several levels.
                string kind = symbol is Option ? "option" : "argument";
                // A single-valued symbol reports the value that the parser uses, which is the last one supplied.
                _properties[$"{kind}.{symbol.Name.TrimStart('-')}"] = scalar ? values[^1] : SerializeValues(values);
            }
        }
    }

    private static string? FindApprovedValue(TelemetryValuePolicy policy, string value)
    {
        foreach (string approved in policy.AllowedValues)
        {
            if (string.Equals(approved, value, StringComparison.OrdinalIgnoreCase))
            {
                return approved;
            }
        }
        return null;
    }

    private static ArgumentArity GetArity(Symbol symbol) => symbol switch
    {
        Option option => option.Arity,
        Argument argument => argument.Arity,
        _ => ArgumentArity.ZeroOrMore
    };

    private static bool IsBoolean(Symbol symbol)
    {
        Type? type = GetValueType(symbol);
        return type == typeof(bool) || type == typeof(bool?);
    }

    private static bool IsEnum(Symbol symbol)
    {
        Type? type = GetValueType(symbol);
        if (type?.IsArray == true)
        {
            type = type.GetElementType();
        }
        type = type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
        return type?.IsEnum == true;
    }

    private static void AddEnumValues(object? value, List<string> values)
    {
        switch (value)
        {
            case Enum single:
                values.Add(single.ToString());
                break;
            case Array array:
                foreach (object? item in array)
                {
                    if (item is Enum element)
                    {
                        values.Add(element.ToString());
                    }
                }
                break;
        }
    }

    private static Type? GetValueType(Symbol symbol) => symbol switch
    {
        Option option => option.ValueType,
        Argument argument => argument.ValueType,
        _ => null
    };

    private static object? GetValue(SymbolResult result) => result switch
    {
        OptionResult option => option.GetValueOrDefault<object>(),
        ArgumentResult argument => argument.GetValueOrDefault<object>(),
        _ => null
    };

    private static string SerializeValues(List<string> values)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartArray();
            foreach (string value in values)
            {
                writer.WriteStringValue(value);
            }
            writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    internal void Complete(ITelemetryClient client, int exitCode, TimeSpan duration)
    {
        Dictionary<string, string?> properties = new(_properties, StringComparer.Ordinal)
        {
            ["exitCode"] = exitCode.ToString(CultureInfo.InvariantCulture),
            ["durationMs"] = duration.TotalMilliseconds.ToString(CultureInfo.InvariantCulture)
        };
        client.TrackEvent(EventName, properties);
    }
}
