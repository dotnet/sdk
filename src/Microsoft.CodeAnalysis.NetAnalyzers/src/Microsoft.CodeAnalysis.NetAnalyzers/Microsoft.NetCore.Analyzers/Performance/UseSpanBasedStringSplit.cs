// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.NetCore.Analyzers.Performance
{
    using static MicrosoftNetCoreAnalyzersResources;

    /// <summary>
    /// CA1884: <inheritdoc cref="UseSpanBasedStringSplitTitle"/>
    /// Flags calls to <c>string.Split</c> that pass a maximum number of substrings, since those have a direct
    /// span-based equivalent in <c>MemoryExtensions.Split</c> / <c>MemoryExtensions.SplitAny</c> that writes
    /// <c>Range</c>s into a caller-provided <c>Span&lt;Range&gt;</c> instead of allocating an array and substrings.
    /// </summary>
    /// <remarks>
    /// Scope follows the API review in https://github.com/dotnet/runtime/issues/85487: only counted calls are
    /// reported, because uncounted calls have no exact span-based analogue. The rule is C#-only because Visual Basic
    /// cannot declare or consume the ref struct <c>Span&lt;Range&gt;</c> that the replacement requires.
    /// </remarks>
#pragma warning disable RS1004 // Recommend adding language support to diagnostic analyzer - VB cannot use the Span<Range> the replacement requires
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
#pragma warning restore RS1004 // Recommend adding language support to diagnostic analyzer
    public sealed class UseSpanBasedStringSplitAnalyzer : DiagnosticAnalyzer
    {
        internal const string RuleId = "CA1884";

        private const string SplitMethodName = "Split";
        private const string SplitAnyMethodName = "SplitAny";

        internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
            RuleId,
            CreateLocalizableResourceString(nameof(UseSpanBasedStringSplitTitle)),
            CreateLocalizableResourceString(nameof(UseSpanBasedStringSplitMessage)),
            DiagnosticCategory.Performance,
            RuleLevel.IdeSuggestion,
            description: CreateLocalizableResourceString(nameof(UseSpanBasedStringSplitDescription)),
            isPortedFxCopRule: false,
            isDataflowRule: false);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(OnCompilationStart);
        }

        private static void OnCompilationStart(CompilationStartAnalysisContext context)
        {
            // The attribute alone does not stop a host from running the analyzer on a VB compilation.
            if (context.Compilation.Language != LanguageNames.CSharp)
            {
                return;
            }

            var typeProvider = WellKnownTypeProvider.GetOrCreate(context.Compilation);

            if (!typeProvider.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemMemoryExtensions, out var memoryExtensionsType) ||
                !typeProvider.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemSpan1, out var spanType) ||
                !typeProvider.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemReadOnlySpan1, out var readOnlySpanType) ||
                !typeProvider.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemRange, out var rangeType) ||
                !typeProvider.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemStringSplitOptions, out var stringSplitOptionsType))
            {
                return;
            }

            var stringType = context.Compilation.GetSpecialType(SpecialType.System_String);
            var charType = context.Compilation.GetSpecialType(SpecialType.System_Char);

            var spanOfRange = spanType.Construct(rangeType);
            var readOnlySpanOfChar = readOnlySpanType.Construct(charType);
            var readOnlySpanOfString = readOnlySpanType.Construct(stringType);

            // MemoryExtensions.Split(ReadOnlySpan<char>, Span<Range>, char, StringSplitOptions)
            bool hasSplitChar = HasSpanSplitOverload(memoryExtensionsType, SplitMethodName, charType);
            // MemoryExtensions.Split(ReadOnlySpan<char>, Span<Range>, ReadOnlySpan<char>, StringSplitOptions)
            bool hasSplitString = HasSpanSplitOverload(memoryExtensionsType, SplitMethodName, readOnlySpanOfChar);
            // MemoryExtensions.SplitAny(ReadOnlySpan<char>, Span<Range>, ReadOnlySpan<char>, StringSplitOptions)
            bool hasSplitAnyChars = HasSpanSplitOverload(memoryExtensionsType, SplitAnyMethodName, readOnlySpanOfChar);
            // MemoryExtensions.SplitAny(ReadOnlySpan<char>, Span<Range>, ReadOnlySpan<string>, StringSplitOptions)
            bool hasSplitAnyStrings = HasSpanSplitOverload(memoryExtensionsType, SplitAnyMethodName, readOnlySpanOfString);

            // Map each counted string.Split overload to the name of its span-based equivalent.
            var countedSplitMethods = ImmutableDictionary.CreateBuilder<IMethodSymbol, string>(SymbolEqualityComparer.Default);
            foreach (var member in stringType.GetMembers(SplitMethodName))
            {
                if (member is not IMethodSymbol { IsStatic: false } method ||
                    !TryGetCountParameter(method, stringSplitOptionsType, out var separatorType))
                {
                    continue;
                }

                string? replacement = separatorType switch
                {
                    { SpecialType: SpecialType.System_Char } when hasSplitChar => SplitMethodName,
                    { SpecialType: SpecialType.System_String } when hasSplitString => SplitMethodName,
                    IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Char } when hasSplitAnyChars => SplitAnyMethodName,
                    IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_String } when hasSplitAnyStrings => SplitAnyMethodName,
                    _ => null,
                };

                if (replacement is not null)
                {
                    countedSplitMethods[method] = replacement;
                }
            }

            if (countedSplitMethods.Count == 0)
            {
                return;
            }

            var lookup = countedSplitMethods.ToImmutable();
            var linqExpressionType = context.Compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemLinqExpressionsExpression1);

            context.RegisterOperationAction(context =>
            {
                var invocation = (IInvocationOperation)context.Operation;

                if (!lookup.TryGetValue(invocation.TargetMethod, out var replacement) ||
                    !invocation.Arguments.TryGetArgumentForParameterAtIndex(1, out var countArgument) ||
                    IsUnboundedCount(countArgument.Value) ||
                    // Expression trees cannot contain ref structs such as Span<Range> (CS8640).
                    IsWithinExpressionTree(invocation, linqExpressionType))
                {
                    return;
                }

                context.ReportDiagnostic(invocation.CreateDiagnostic(Rule, replacement));
            }, OperationKind.Invocation);

            bool HasSpanSplitOverload(INamedTypeSymbol memoryExtensions, string name, ITypeSymbol separatorType)
            {
                foreach (var member in memoryExtensions.GetMembers(name))
                {
                    if (member is IMethodSymbol { IsStatic: true, IsGenericMethod: false, Parameters: [var source, var destination, var separator, var options] } &&
                        source.Type.Equals(readOnlySpanOfChar, SymbolEqualityComparer.Default) &&
                        destination.Type.Equals(spanOfRange, SymbolEqualityComparer.Default) &&
                        separator.Type.Equals(separatorType, SymbolEqualityComparer.Default) &&
                        options.Type.Equals(stringSplitOptionsType, SymbolEqualityComparer.Default))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// Unlike <c>IOperationExtensions.IsWithinExpressionTree</c>, which only looks at the nearest lambda, this checks
        /// every enclosing lambda, so a delegate lambda nested inside an expression tree is covered too.
        /// </summary>
        private static bool IsWithinExpressionTree(IOperation operation, INamedTypeSymbol? linqExpressionType)
        {
            if (linqExpressionType is null)
            {
                return false;
            }

            for (IOperation? ancestor = operation.Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (ancestor is IAnonymousFunctionOperation &&
                    linqExpressionType.Equals(ancestor.Parent?.Type?.OriginalDefinition, SymbolEqualityComparer.Default))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Matches <c>Split(separator, int count)</c> and <c>Split(separator, int count, StringSplitOptions options)</c>.
        /// </summary>
        private static bool TryGetCountParameter(IMethodSymbol method, INamedTypeSymbol stringSplitOptionsType, out ITypeSymbol separatorType)
        {
            if (method.Parameters is [var separator, { Type.SpecialType: SpecialType.System_Int32 }, ..] rest &&
                (rest.Length == 2 || (rest.Length == 3 && rest[2].Type.Equals(stringSplitOptionsType, SymbolEqualityComparer.Default))))
            {
                separatorType = separator.Type;
                return true;
            }

            separatorType = null!;
            return false;
        }

        /// <summary>
        /// <c>int.MaxValue</c> is the conventional way to say "no limit" when only an overload with a count accepts the
        /// other arguments, so such calls are uncounted in practice and out of scope for this rule.
        /// </summary>
        private static bool IsUnboundedCount(IOperation count)
            => count.ConstantValue is { HasValue: true, Value: int.MaxValue };
    }
}
