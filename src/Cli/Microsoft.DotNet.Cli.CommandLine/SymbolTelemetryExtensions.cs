// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using System.Runtime.CompilerServices;

namespace Microsoft.DotNet.Cli.CommandLine;

/// <summary>
/// Explicit collection rules for a command-line value. Unannotated <see cref="bool"/> values are collected;
/// other unannotated values are omitted.
/// </summary>
public sealed class TelemetryValuePolicy
{
    public enum CollectionKind { Presence, Hash, AllowList, AllowListOrHash }

    private readonly Lazy<IReadOnlyList<string>> _allowedValues;

    public CollectionKind Kind { get; }
    public IReadOnlyList<string> AllowedValues => _allowedValues.Value;

    private TelemetryValuePolicy(CollectionKind kind, Func<IEnumerable<string>> allowedValues)
    {
        Kind = kind;
        _allowedValues = new(() => Array.AsReadOnly(allowedValues().ToArray()));
    }

    public static TelemetryValuePolicy Presence { get; } = new(CollectionKind.Presence, () => []);
    public static TelemetryValuePolicy Hash { get; } = new(CollectionKind.Hash, () => []);

    /// <summary>Reports approved values in plain text and omits all other values.</summary>
    public static TelemetryValuePolicy AllowList(params string[] values)
    {
        string[] copy = (string[])values.Clone();
        return new(CollectionKind.AllowList, () => copy);
    }

    /// <summary>Reports approved values in plain text and hashes all other values.</summary>
    public static TelemetryValuePolicy AllowListOrHash(params string[] values)
    {
        string[] copy = (string[])values.Clone();
        return new(CollectionKind.AllowListOrHash, () => copy);
    }

    /// <summary>
    /// Reports approved values in plain text and hashes all other values. The collector reads
    /// <paramref name="values"/> only when the symbol has a supplied value, so the list can be expensive to compute.
    /// </summary>
    public static TelemetryValuePolicy AllowListOrHash(Func<IEnumerable<string>> values) =>
        new(CollectionKind.AllowListOrHash, values);
}

/// <summary>Dependency-light metadata shared by managed and Native AOT command definitions.</summary>
public static class SymbolTelemetryExtensions
{
    private sealed class Metadata
    {
        public bool HashName;
        public TelemetryValuePolicy? Policy;
    }

    private static readonly ConditionalWeakTable<Symbol, Metadata> s_metadata = new();

    extension(Command command)
    {
        /// <summary>
        /// Commands report their <see cref="Symbol.Name"/> by default. Set this for commands whose
        /// name comes from user or machine state (for example installed templates) so it is reported hashed.
        /// </summary>
        public bool HashTelemetryName
        {
            get => s_metadata.TryGetValue(command, out Metadata? data) && data.HashName;
            set => s_metadata.GetOrCreateValue(command).HashName = value;
        }
    }

    extension(Symbol symbol)
    {
        public TelemetryValuePolicy? TelemetryPolicy
        {
            get => s_metadata.TryGetValue(symbol, out Metadata? data) ? data.Policy : null;
            set => s_metadata.GetOrCreateValue(symbol).Policy = value;
        }
    }

    public static T WithTelemetry<T>(this T symbol, TelemetryValuePolicy policy) where T : Symbol
    {
        symbol.TelemetryPolicy = policy;
        return symbol;
    }

    /// <summary>
    /// Restricts the option to <paramref name="values"/> and also records them as its telemetry allowlist.
    /// </summary>
    /// <remarks>
    /// <para>
    /// System.CommandLine's <c>AcceptOnlyFromAmong</c> keeps the accepted values only inside a validator
    /// closure and a completion source. Neither can be read back reliably: reflection over the closure is
    /// not trim- or AOT-safe, and completion sources may also contain dynamic, user-specific suggestions.
    /// The telemetry collector therefore cannot infer which values are safe to report.
    /// </para>
    /// <para>
    /// Use this method instead of <c>AcceptOnlyFromAmong</c> so the parser restriction and the
    /// <see cref="TelemetryValuePolicy.AllowList(string[])"/> policy come from one list and cannot drift.
    /// Only pass fixed, product-defined values. Do not use it for values that come from user or machine
    /// state, such as template choices, because the allowlist reports them in plain text.
    /// </para>
    /// </remarks>
    public static Option<T> AcceptOnlyFromAmongWithTracking<T>(this Option<T> option, params string[] values)
    {
        option.AcceptOnlyFromAmong(values);
        option.TelemetryPolicy = TelemetryValuePolicy.AllowList(values);
        return option;
    }

    /// <summary>
    /// Restricts the argument to <paramref name="values"/> and also records them as its telemetry allowlist.
    /// </summary>
    /// <inheritdoc cref="AcceptOnlyFromAmongWithTracking{T}(Option{T}, string[])" path="/remarks"/>
    public static Argument<T> AcceptOnlyFromAmongWithTracking<T>(this Argument<T> argument, params string[] values)
    {
        argument.AcceptOnlyFromAmong(values);
        argument.TelemetryPolicy = TelemetryValuePolicy.AllowList(values);
        return argument;
    }
}
