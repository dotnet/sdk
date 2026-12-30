// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Diagnostics;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Analyzer.Utilities.PooledObjects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.NetCore.Analyzers.Performance
{
    using static MicrosoftNetCoreAnalyzersResources;

    /// <summary>
    /// CA1873: <inheritdoc cref="AvoidPotentiallyExpensiveCallWhenLoggingTitle"/>
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
    public sealed class AvoidPotentiallyExpensiveCallWhenLoggingAnalyzer : DiagnosticAnalyzer
    {
        private const string RuleId = "CA1873";

        private const int LogLevelTrace = 0; // LogLevel.Trace
        private const int LogLevelDebug = 1; // LogLevel.Debug
        private const int LogLevelInformation = 2; // LogLevel.Information
        private const int LogLevelWarning = 3; // LogLevel.Warning
        private const int LogLevelError = 4; // LogLevel.Error
        private const int LogLevelCritical = 5; // LogLevel.Critical
        private const int LogLevelPassedAsParameter = int.MinValue;

        private static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
            RuleId,
            CreateLocalizableResourceString(nameof(AvoidPotentiallyExpensiveCallWhenLoggingTitle)),
            CreateLocalizableResourceString(nameof(AvoidPotentiallyExpensiveCallWhenLoggingMessage)),
            DiagnosticCategory.Performance,
            RuleLevel.IdeSuggestion,
            CreateLocalizableResourceString(nameof(AvoidPotentiallyExpensiveCallWhenLoggingDescription)),
            isPortedFxCopRule: false,
            isDataflowRule: false);

        private static readonly Dictionary<string, int> s_logLevelsByName = new(StringComparer.OrdinalIgnoreCase)
        {
            ["trace"] = LogLevelTrace,
            ["debug"] = LogLevelDebug,
            ["information"] = LogLevelInformation,
            ["warning"] = LogLevelWarning,
            ["error"] = LogLevelError,
            ["critical"] = LogLevelCritical,
        };

        public sealed override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

        public sealed override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(OnCompilationStart);
        }

        private void OnCompilationStart(CompilationStartAnalysisContext context)
        {
            if (RequiredSymbols.GetSymbols(context.Compilation) is not { } symbols)
            {
                return;
            }

            context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);

            void AnalyzeInvocation(OperationAnalysisContext context)
            {
                var invocation = (IInvocationOperation)context.Operation;

                // Check if we have a log invocation and capture the log level used, either as IOperation or as int.
                // Then, check if the invocation is guarded by 'ILogger.IsEnabled' and bail out if it is.
                if (!symbols.IsLogInvocation(invocation, out var logLevel, out var logLevelArgumentOperation) ||
                    symbols.IsGuardedByIsEnabled(invocation, logLevel, logLevelArgumentOperation))
                {
                    return;
                }

                // Check if the log level exceeds the configured maximum threshold.
                if (logLevel != LogLevelPassedAsParameter &&
                    logLevel <= LogLevelCritical &&
                    logLevel > ParseLogLevel(context.Options.GetStringOptionValue(EditorConfigOptionNames.MaxLogLevel, Rule, invocation.Syntax.SyntaxTree, context.Compilation)))
                {
                    return;
                }

                // Check each argument if it is potentially expensive to evaluate and raise a diagnostic if it is.
                foreach (var argument in invocation.Arguments.Skip(invocation.IsExtensionMethodAndHasNoInstance() ? 1 : 0))
                {
                    if (GetExpenseReason(argument.Value) is { } reason)
                    {
                        context.ReportDiagnostic(argument.CreateDiagnostic(Rule, reason));
                    }
                }

                static int ParseLogLevel(string? logLevelString) =>
                    logLevelString is not null && s_logLevelsByName.TryGetValue(logLevelString, out var level) ? level :
                    LogLevelInformation; // Default to Information if invalid
            }
        }

        private static string? GetExpenseReason(IOperation? operation)
        {
            if (operation is null)
            {
                return null;
            }

            if (operation is ICollectionExpressionOperation)
            {
                return MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonCollectionExpression;
            }

            if (operation is IAnonymousObjectCreationOperation)
            {
                return MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonAnonymousObjectCreation;
            }

            if (operation is IAwaitOperation)
            {
                return MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonAwaitExpression;
            }

            if (operation is IWithOperation)
            {
                return MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonWithExpression;
            }

            if (operation is IInvocationOperation invocationOperation)
            {
                return !IsTrivialInvocation(invocationOperation)
                    ? MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonMethodInvocation
                    : null;
            }

            if (operation is IObjectCreationOperation { Type.IsReferenceType: true })
            {
                return MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonObjectCreation;
            }

            if (operation is IArrayCreationOperation arrayCreationOperation)
            {
                return !IsEmptyImplicitParamsArrayCreation(arrayCreationOperation)
                    ? MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonArrayCreation
                    : null;
            }

            if (operation is IConversionOperation conversionOperation)
            {
                return IsBoxing(conversionOperation)
                    ? MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonBoxingConversion
                    : GetExpenseReason(conversionOperation.Operand);
            }

            if (operation is IArrayElementReferenceOperation arrayElementReferenceOperation)
            {
                return GetExpenseReason(arrayElementReferenceOperation.ArrayReference) ??
                       arrayElementReferenceOperation.Indices.Select(GetExpenseReason).FirstOrDefault(r => r is not null);
            }

            if (operation is IBinaryOperation binaryOperation)
            {
                return GetExpenseReason(binaryOperation.LeftOperand) ??
                       GetExpenseReason(binaryOperation.RightOperand);
            }

            if (operation is ICoalesceOperation coalesceOperation)
            {
                return GetExpenseReason(coalesceOperation.Value) ??
                       GetExpenseReason(coalesceOperation.WhenNull);
            }

            if (operation is IConditionalAccessOperation conditionalAccessOperation)
            {
                return GetExpenseReason(conditionalAccessOperation.WhenNotNull);
            }

            if (operation is IIncrementOrDecrementOperation incrementOrDecrementOperation)
            {
                return GetExpenseReason(incrementOrDecrementOperation.Target);
            }

            if (operation is IInterpolatedStringOperation interpolatedStringOperation)
            {
                return interpolatedStringOperation.Parts.Any(p => p is
                    IInterpolationOperation { Expression.ConstantValue.HasValue: false } or
                    IInterpolatedStringTextOperation { Text.ConstantValue.HasValue: false })
                    ? MicrosoftNetCoreAnalyzersResources.AvoidPotentiallyExpensiveCallWhenLoggingReasonStringInterpolation
                    : null;
            }

            if (operation is IMemberReferenceOperation memberReferenceOperation)
            {
                var instanceReason = GetExpenseReason(memberReferenceOperation.Instance);
                if (instanceReason is not null)
                {
                    return instanceReason;
                }

                if (memberReferenceOperation is IPropertyReferenceOperation propertyReferenceOperation)
                {
                    // We assume simple property accesses are cheap. For properties with arguments (indexers),
                    // we do still need to validate the arguments.
                    return propertyReferenceOperation.Arguments.Select(static a => GetExpenseReason(a.Value)).FirstOrDefault(r => r is not null);
                }
            }

            if (operation is IUnaryOperation unaryOperation)
            {
                return GetExpenseReason(unaryOperation.Operand);
            }

            return null;

            static bool IsTrivialInvocation(IInvocationOperation invocationOperation)
            {
                var method = invocationOperation.TargetMethod;

                // Special-case methods that are cheap enough we don't need to warn and
                // that are reasonably common as arguments to logging methods.

                // object.GetType / object.GetHashCode
                if (method.ContainingType?.SpecialType == SpecialType.System_Object &&
                    method.Parameters.IsEmpty &&
                    (method.Name is nameof(GetType) or nameof(GetHashCode)))
                {
                    return true;
                }

                // Stopwatch.GetTimestamp
                if (method.Name == nameof(Stopwatch.GetTimestamp) &&
                    method.IsStatic &&
                    method.Parameters.IsEmpty &&
                    SymbolEqualityComparer.Default.Equals(
                        method.ContainingType,
                        WellKnownTypeProvider.GetOrCreate(invocationOperation.SemanticModel!.Compilation).GetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemDiagnosticsStopwatch)))
                {
                    return true;
                }

                return false;
            }

            static bool IsBoxing(IConversionOperation conversionOperation) =>
                conversionOperation.Type?.IsReferenceType is true &&
                conversionOperation.Operand.Type?.IsValueType is true;

            static bool IsEmptyImplicitParamsArrayCreation(IArrayCreationOperation arrayCreationOperation) =>
                arrayCreationOperation.IsImplicit &&
                arrayCreationOperation.DimensionSizes.Length == 1 &&
                arrayCreationOperation.DimensionSizes[0].ConstantValue.HasValue &&
                arrayCreationOperation.DimensionSizes[0].ConstantValue.Value is int size &&
                size == 0;
        }

        internal sealed class RequiredSymbols(
            INamedTypeSymbol iLoggerType,
            IMethodSymbol logMethod,
            IMethodSymbol isEnabledMethod,
            Dictionary<IMethodSymbol, int> logExtensionsMethodsAndLevel,
            INamedTypeSymbol? loggerMessageAttributeType)
        {
            private readonly INamedTypeSymbol _iLoggerType = iLoggerType;
            private readonly IMethodSymbol _logMethod = logMethod;
            private readonly IMethodSymbol _isEnabledMethod = isEnabledMethod;
            private readonly Dictionary<IMethodSymbol, int> _logExtensionsMethodsAndLevel = logExtensionsMethodsAndLevel;
            private readonly INamedTypeSymbol? _loggerMessageAttributeType = loggerMessageAttributeType;

            public static RequiredSymbols? GetSymbols(Compilation compilation)
            {
                if (compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftExtensionsLoggingILogger) is not { } iLoggerType ||
                    iLoggerType.GetMembers("Log").OfType<IMethodSymbol>().FirstOrDefault() is not { } logMethod ||
                    iLoggerType.GetMembers("IsEnabled").OfType<IMethodSymbol>().FirstOrDefault() is not { } isEnabledMethod)
                {
                    return null;
                }

                Dictionary<IMethodSymbol, int> logExtensionsMethods = new(SymbolEqualityComparer.Default);
                if (compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftExtensionsLoggingLoggerExtensions) is { } loggerExtensionsType)
                {
                    foreach (var m in loggerExtensionsType.GetMembers().OfType<IMethodSymbol>())
                    {
                        switch (m.Name)
                        {
                            case "LogTrace": logExtensionsMethods[m] = LogLevelTrace; break;
                            case "LogDebug": logExtensionsMethods[m] = LogLevelDebug; break;
                            case "LogInformation": logExtensionsMethods[m] = LogLevelInformation; break;
                            case "LogWarning": logExtensionsMethods[m] = LogLevelWarning; break;
                            case "LogError": logExtensionsMethods[m] = LogLevelError; break;
                            case "LogCritical": logExtensionsMethods[m] = LogLevelCritical; break;
                            case "Log": logExtensionsMethods[m] = LogLevelPassedAsParameter; break;
                        }
                    }
                }

                return new RequiredSymbols(
                    iLoggerType,
                    logMethod,
                    isEnabledMethod,
                    logExtensionsMethods,
                    compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftExtensionsLoggingLoggerMessageAttribute));
            }

            public bool IsLogInvocation(IInvocationOperation invocation, out int logLevel, out IArgumentOperation? logLevelArgumentOperation)
            {
                logLevel = LogLevelPassedAsParameter;
                logLevelArgumentOperation = default;

                var method = invocation.TargetMethod.ReducedFrom ?? invocation.TargetMethod;

                // ILogger.Log
                if (SymbolEqualityComparer.Default.Equals(method.ConstructedFrom, _logMethod) ||
                    method.ConstructedFrom.IsOverrideOrImplementationOfInterfaceMember(_logMethod))
                {
                    logLevelArgumentOperation = invocation.Arguments.GetArgumentForParameterAtIndex(0);

                    if (logLevelArgumentOperation?.Value.ConstantValue.HasValue == true)
                    {
                        logLevel = (int)logLevelArgumentOperation.Value.ConstantValue.Value!;
                    }

                    return true;
                }

                // LoggerExtensions.Log and named variants (e.g. LoggerExtensions.LogInformation)
                if (_logExtensionsMethodsAndLevel.TryGetValue(method, out logLevel))
                {
                    // LoggerExtensions.Log
                    if (logLevel == LogLevelPassedAsParameter)
                    {
                        logLevelArgumentOperation = invocation.Arguments.GetArgumentForParameterAtIndex(invocation.IsExtensionMethodAndHasNoInstance() ? 1 : 0);

                        if (logLevelArgumentOperation?.Value.ConstantValue.HasValue == true)
                        {
                            logLevel = (int)logLevelArgumentOperation.Value.ConstantValue.Value!;
                        }
                    }

                    return true;
                }

                if (method.GetAttribute(_loggerMessageAttributeType) is not { } loggerMessageAttribute)
                {
                    return false;
                }

                // Try to get the log level from the attribute arguments.
                logLevel = loggerMessageAttribute.NamedArguments
                    .FirstOrDefault(p => p.Key.Equals("Level", StringComparison.Ordinal))
                    .Value.Value as int?
                    ?? LogLevelPassedAsParameter;

                if (logLevel == LogLevelPassedAsParameter)
                {
                    logLevelArgumentOperation = invocation.Arguments
                        .FirstOrDefault(a => a.Value.Type?.Name.Equals("LogLevel", StringComparison.Ordinal) ?? false);

                    if (logLevelArgumentOperation is null)
                    {
                        return false;
                    }

                    if (logLevelArgumentOperation.Value.ConstantValue.HasValue)
                    {
                        logLevel = (int)logLevelArgumentOperation.Value.ConstantValue.Value!;
                    }
                }

                return true;
            }

            public bool IsGuardedByIsEnabled(IInvocationOperation logInvocation, int logLevel, IArgumentOperation? logLevelArgumentOperation)
            {
                // Check each block for conditionals that contain an 'ILogger.IsEnabled' invocation that guards the log invocation:
                //   1. If the 'ILogger.IsEnabled' invocation is negated, the 'WhenTrue' branch must contain a return.
                //   2. If the 'ILogger.IsEnabled' invocation is not negated, the 'WhenTrue' branch must contain the log invocation.
                // This is also not perfect, but should be good enough to prevent false positives.
                var logTargetMethod = logInvocation.TargetMethod.ReducedFrom ?? logInvocation.TargetMethod;
                var isLoggerMessageInvocation = logTargetMethod.HasAnyAttribute(_loggerMessageAttributeType);

                // The logger used by a [LoggerMessage] method depends only on 'logTargetMethod', so it is resolved at
                // most once per log invocation rather than for every candidate 'IsEnabled' invocation.
                (IParameterSymbol? parameter, ISymbol? member)? loggerMessageLogger = null;

                var currentBlockAncestor = logInvocation.GetAncestor<IBlockOperation>(OperationKind.Block);
                while (currentBlockAncestor is not null)
                {
                    var guardConditionals = currentBlockAncestor.Descendants().OfType<IConditionalOperation>();
                    if (guardConditionals.Any(IsValidGuardConditional))
                    {
                        return true;
                    }

                    currentBlockAncestor = currentBlockAncestor.GetAncestor<IBlockOperation>(OperationKind.Block);
                }

                return false;

                bool IsValidGuardConditional(IConditionalOperation conditional)
                {
                    if (conditional.Syntax.SpanStart > logInvocation.Syntax.SpanStart)
                    {
                        return false;
                    }

                    var conditionInvocations = conditional.Condition
                        .DescendantsAndSelf()
                        .OfType<IInvocationOperation>();

                    if (conditionInvocations.Any(IsValidIsEnabledGuardInvocation))
                    {
                        return true;
                    }

                    return false;

                    bool IsValidIsEnabledGuardInvocation(IInvocationOperation invocation)
                    {
                        if (!IsIsEnabledInvocation(invocation) ||
                            !IsSameLogLevel(invocation.Arguments[0]) ||
                            !IsSameLoggerInstance(invocation))
                        {
                            return false;
                        }

                        var isNegated = invocation.Parent is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not };
                        var descendants = conditional.WhenTrue.DescendantsAndSelf();

                        return isNegated && descendants.OfType<IReturnOperation>().Any() || !isNegated && descendants.Contains(logInvocation);
                    }
                }

                bool IsIsEnabledInvocation(IInvocationOperation invocation)
                {
                    return SymbolEqualityComparer.Default.Equals(_isEnabledMethod, invocation.TargetMethod) ||
                        invocation.TargetMethod.IsOverrideOrImplementationOfInterfaceMember(_isEnabledMethod);
                }

                bool IsSameLoggerInstance(IInvocationOperation isEnabledInvocation)
                {
                    var isEnabledInstance = GetInstanceResolvingConditionalAccess(isEnabledInvocation);

                    if (!isLoggerMessageInvocation)
                    {
                        return AreSameInstance(GetInstanceResolvingConditionalAccess(logInvocation), isEnabledInstance);
                    }

                    // For [LoggerMessage] methods, require a resolvable logger so that an unrelated guard such as
                    // 'GetLogger().IsEnabled(...)' is not matched against a log invocation on the implicit 'this' instance.
                    if (isEnabledInstance is null)
                    {
                        return false;
                    }

                    var (loggerParameter, loggerMember) = ResolveLoggerMessageLogger();

                    if (loggerParameter is not null)
                    {
                        return AreSameInstance(GetOperationForLoggerParameter(loggerParameter), isEnabledInstance);
                    }

                    return loggerMember is not null && IsGeneratorSelectedLoggerMember(loggerMember, isEnabledInstance);
                }

                (IParameterSymbol? parameter, ISymbol? member) ResolveLoggerMessageLogger()
                {
                    if (loggerMessageLogger is null)
                    {
                        // A [LoggerMessage] method with an ILogger parameter gets its logger from the first such parameter in
                        // declaration order, which may be an extension method's 'this' parameter. For example:
                        // 'Log.SomeMessage(logger, argument)' or 'logger.SomeMessage(argument)'. Like the source generator,
                        // this uses the declared (not substituted) parameter types, so a 'T where T : ILogger' parameter
                        // without a 'class' constraint is never the logger, even when 'T' is inferred as a reference type.
                        var parameter = logTargetMethod.OriginalDefinition.Parameters.FirstOrDefault(p => IsLoggerType(p.Type));

                        // An instance [LoggerMessage] method without an ILogger parameter gets its logger from the single
                        // ILogger field accessible from the containing type's hierarchy or, if none exists, an ILogger
                        // primary constructor parameter of its containing type or, if none exists, an ILogger property
                        // accessible from the containing type's hierarchy. For example: 'this.SomeMessage(argument)'.
                        var member = parameter is null && !logTargetMethod.IsStatic
                            ? GetGeneratorSelectedLoggerMember(logTargetMethod.ContainingType)
                            : null;

                        loggerMessageLogger = (parameter, member);
                    }

                    return loggerMessageLogger.Value;
                }

                // Returns the operation that supplies the value of the given parameter of 'logTargetMethod'. Arguments are in
                // call-site order (which differs from declaration order when named arguments are used), so they are matched
                // by ordinal. VB represents an extension method invoked on a receiver as a reduced method whose receiver is
                // the invocation's 'Instance' and whose parameters exclude the 'this' parameter.
                IOperation? GetOperationForLoggerParameter(IParameterSymbol loggerParameter)
                {
                    var ordinalOffset = logInvocation.TargetMethod.ReducedFrom is not null ? 1 : 0;
                    if (ordinalOffset == 1 && loggerParameter.Ordinal == 0)
                    {
                        return ResolveConditionalAccessInstance(logInvocation.Instance);
                    }

                    var loggerArgument = logInvocation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal + ordinalOffset == loggerParameter.Ordinal);
                    return ResolveConditionalAccessInstance(loggerArgument?.Value);
                }

                // Unlike 'WalkDownConversion()' alone, this also strips parentheses (e.g. '(logger)'), which can wrap
                // either a conversion or another parenthesized operation in any order.
                static IOperation? WalkDownParenthesesAndConversions(IOperation? operation)
                {
                    while (true)
                    {
                        switch (operation)
                        {
                            case IParenthesizedOperation parenthesized:
                                operation = parenthesized.Operand;
                                continue;

                            case IConversionOperation conversion:
                                operation = conversion.Operand;
                                continue;

                            default:
                                return operation;
                        }
                    }
                }

                // Only an explicit or implicit reference to the containing type's own instance ('this' in C#, 'Me' in
                // VB) is a known receiver. The implicit receiver of a VB 'With' block is also an instance reference,
                // but it refers to the 'With' expression's object rather than the containing instance, so it is
                // conservatively never matched.
                static bool IsContainingTypeInstance(IOperation? operation)
                    => operation is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };

                // Two operations refer to the same logger instance only when they resolve to the same
                // field/property/parameter/local *and* are accessed through the same receiver. This matters because
                // 'GetReferencedMemberOrLocalOrParameter()' returns the same '_logger' field symbol for both
                // 'this._logger' and 'other._logger', even though they are different logger instances. A receiver
                // reached through a conditional access (e.g. the 'context' in 'context?.Logger') is resolved at every
                // level, so 'context?.Logger' and 'context.Logger' are the same instance.
                static bool AreSameInstance(IOperation? a, IOperation? b)
                {
                    a = WalkDownParenthesesAndConversions(ResolveConditionalAccessInstance(a));
                    b = WalkDownParenthesesAndConversions(ResolveConditionalAccessInstance(b));

                    if (a is null || b is null)
                    {
                        return a is null && b is null;
                    }

                    if (a is IInstanceReferenceOperation || b is IInstanceReferenceOperation)
                    {
                        return IsContainingTypeInstance(a) && IsContainingTypeInstance(b);
                    }

                    if (a is IMemberReferenceOperation memberA && b is IMemberReferenceOperation memberB)
                    {
                        if (!SymbolEqualityComparer.Default.Equals(memberA.Member, memberB.Member) ||
                            !AreSameInstance(memberA.Instance, memberB.Instance))
                        {
                            return false;
                        }

                        // An indexer is a property reference with arguments, so 'providers[0]' and 'providers[1]'
                        // resolve to the same member on the same receiver but are different logger instances.
                        if (memberA is IPropertyReferenceOperation propertyA && memberB is IPropertyReferenceOperation propertyB)
                        {
                            return AreSameIndexerArguments(propertyA.Arguments, propertyB.Arguments);
                        }

                        return true;
                    }

                    if (a is IArrayElementReferenceOperation arrayElementA && b is IArrayElementReferenceOperation arrayElementB)
                    {
                        return AreSameInstance(arrayElementA.ArrayReference, arrayElementB.ArrayReference) &&
                            AreSameArrayIndices(arrayElementA.Indices, arrayElementB.Indices);
                    }

                    if (a is IParameterReferenceOperation parameterA && b is IParameterReferenceOperation parameterB)
                    {
                        return SymbolEqualityComparer.Default.Equals(parameterA.Parameter, parameterB.Parameter);
                    }

                    if (a is ILocalReferenceOperation localA && b is ILocalReferenceOperation localB)
                    {
                        return SymbolEqualityComparer.Default.Equals(localA.Local, localB.Local);
                    }

                    return false;
                }

                // Arguments are in call-site order (which differs from declaration order when named arguments are
                // used), so they are matched by parameter ordinal: 'providers[x: 0, y: 1]' and 'providers[y: 0, x: 1]'
                // select different elements despite having the same argument values in call-site order.
                static bool AreSameIndexerArguments(ImmutableArray<IArgumentOperation> argumentsA, ImmutableArray<IArgumentOperation> argumentsB)
                {
                    if (argumentsA.Length != argumentsB.Length)
                    {
                        return false;
                    }

                    foreach (var argumentA in argumentsA)
                    {
                        if (argumentA.Parameter is not { } parameterA)
                        {
                            return false;
                        }

                        var argumentB = argumentsB.FirstOrDefault(a => a.Parameter?.Ordinal == parameterA.Ordinal);
                        if (argumentB is null || !IsSameArgument(argumentA.Value, argumentB.Value))
                        {
                            return false;
                        }
                    }

                    return true;
                }

                static bool AreSameArrayIndices(ImmutableArray<IOperation> indicesA, ImmutableArray<IOperation> indicesB)
                {
                    if (indicesA.Length != indicesB.Length)
                    {
                        return false;
                    }

                    for (var i = 0; i < indicesA.Length; i++)
                    {
                        if (!IsSameArgument(indicesA[i], indicesB[i]))
                        {
                            return false;
                        }
                    }

                    return true;
                }

                // Two indexer or array element arguments select the same element only when they are either the same
                // constant value or a reference to the same field/property/parameter/local. Anything else (e.g. a
                // method call) is conservatively treated as a different element.
                static bool IsSameArgument(IOperation argumentA, IOperation argumentB)
                {
                    if (argumentA.ConstantValue.HasValue || argumentB.ConstantValue.HasValue)
                    {
                        return argumentA.ConstantValue.HasValue &&
                            argumentB.ConstantValue.HasValue &&
                            Equals(argumentA.ConstantValue.Value, argumentB.ConstantValue.Value);
                    }

                    return AreSameInstance(argumentA, argumentB);
                }

                bool IsGeneratorSelectedLoggerMember(ISymbol loggerMember, IOperation isEnabledInstance)
                {
                    var logInstance = WalkDownParenthesesAndConversions(ResolveConditionalAccessInstance(logInvocation.Instance));

                    switch (isEnabledInstance)
                    {
                        case IMemberReferenceOperation memberReference:
                            // Compare the constructed members so that a guard on 'Log<int>.s_logger' does not apply to a log
                            // invocation on 'Log<string>', whose 's_logger' is a different instance despite sharing a definition.
                            if (!SymbolEqualityComparer.Default.Equals(memberReference.Member, loggerMember))
                            {
                                return false;
                            }

                            var memberInstance = WalkDownParenthesesAndConversions(memberReference.Instance);
                            if (memberInstance is null)
                            {
                                // Static member of the containing type.
                                return true;
                            }

                            return AreSameInstance(memberInstance, logInstance);

                        case IParameterReferenceOperation parameterReference:
                            // Primary constructor parameter, which can only be the logger of the current instance.
                            return SymbolEqualityComparer.Default.Equals(parameterReference.Parameter, loggerMember) &&
                                IsContainingTypeInstance(logInstance);

                        default:
                            return false;
                    }
                }

                // Mirrors the logging source generator's own field/parameter resolution ('FindLoggerField'): search
                // the containing type and its base types (skipping private fields inherited from a base type) for a
                // single ILogger-typed field, falling back to an ILogger-typed parameter of a (non-record) primary
                // constructor that is not shadowed by a non-logger field, only when no field is found. Returns 'null'
                // when no logger member is found or when more than one candidate exists, since the generator itself
                // reports an error and does not emit the method in that case.
                //
                // The generator in 'Microsoft.Extensions.Telemetry.Abstractions', which replaces the one above for the
                // same attribute, also accepts an ILogger-typed property. A type whose only logger is a property does
                // not compile with the first generator, so a property is used as a last resort. Where the two
                // generators would select different members (e.g. a type with both a logger property and a logger
                // primary constructor parameter), the first generator's selection is used.
                ISymbol? GetGeneratorSelectedLoggerMember(INamedTypeSymbol containingType)
                {
                    IFieldSymbol? loggerField = null;
                    IPropertySymbol? loggerProperty = null;
                    var isLoggerPropertyAmbiguous = false;
                    var currentType = containingType;
                    var onMostDerivedType = true;

                    // Like the source generator, track the names of accessible non-logger fields: such a field shadows a
                    // primary constructor parameter with the same name, so that parameter cannot be used as the logger.
                    using var shadowedNames = PooledHashSet<string>.GetInstance(StringComparer.Ordinal);

                    while (currentType is { SpecialType: not SpecialType.System_Object })
                    {
                        foreach (var field in currentType.GetMembers().OfType<IFieldSymbol>())
                        {
                            if (!onMostDerivedType && field.DeclaredAccessibility == Accessibility.Private)
                            {
                                continue;
                            }

                            // Like the source generator, skip compiler-generated fields such as auto-property backing fields.
                            if (!field.CanBeReferencedByName)
                            {
                                continue;
                            }

                            if (!IsLoggerType(field.Type))
                            {
                                shadowedNames.Add(field.Name);
                                continue;
                            }

                            if (loggerField is not null)
                            {
                                // Ambiguous: more than one candidate field.
                                return null;
                            }

                            loggerField = field;
                        }

                        // Like the second source generator, prefer a property of the most derived type over one of a
                        // base type, and treat more than one candidate property on the same type as ambiguous.
                        if (loggerProperty is null)
                        {
                            foreach (var property in currentType.GetMembers().OfType<IPropertySymbol>())
                            {
                                if ((!onMostDerivedType && property.DeclaredAccessibility == Accessibility.Private) ||
                                    !property.CanBeReferencedByName ||
                                    !IsLoggerType(property.Type))
                                {
                                    continue;
                                }

                                isLoggerPropertyAmbiguous = loggerProperty is not null;
                                loggerProperty = property;
                            }
                        }

                        onMostDerivedType = false;
                        currentType = currentType.BaseType;
                    }

                    // The source generator prioritizes a field over a primary constructor parameter.
                    if (loggerField is not null)
                    {
                        return loggerField;
                    }

                    IParameterSymbol? loggerParameter = null;
                    if (containingType.TypeKind == TypeKind.Class && !containingType.IsRecord)
                    {
                        foreach (var constructor in containingType.InstanceConstructors)
                        {
                            if (!IsPrimaryConstructor(constructor, containingType))
                            {
                                continue;
                            }

                            foreach (var parameter in constructor.Parameters)
                            {
                                if (!IsLoggerType(parameter.Type) || shadowedNames.Contains(parameter.Name))
                                {
                                    continue;
                                }

                                if (loggerParameter is not null)
                                {
                                    // Ambiguous: more than one candidate parameter.
                                    return null;
                                }

                                loggerParameter = parameter;
                            }
                        }
                    }

                    if (loggerParameter is not null)
                    {
                        return loggerParameter;
                    }

                    return isLoggerPropertyAmbiguous ? null : loggerProperty;

                    // A primary constructor's declaring syntax node is the type declaration itself (there is no
                    // separate constructor declaration), unlike an explicit constructor's syntax node, which is its
                    // own, smaller node nested within the type declaration.
                    static bool IsPrimaryConstructor(IMethodSymbol constructor, INamedTypeSymbol containingType) =>
                        constructor.DeclaringSyntaxReferences.Any(constructorReference =>
                            containingType.DeclaringSyntaxReferences.Any(typeReference =>
                                typeReference.SyntaxTree == constructorReference.SyntaxTree && typeReference.Span == constructorReference.Span));
                }

                bool IsLoggerType(ITypeSymbol? type)
                {
                    if (type is null)
                    {
                        return false;
                    }

                    // Mirrors the logging source generator's own check ('IsBaseOrIdentity'): only an identity match or
                    // an implicit reference conversion counts. A conversion that only exists because of a type
                    // parameter constraint without a 'class' constraint (e.g. 'T where T : ILogger') is a boxing
                    // conversion and is not accepted by the generator.
                    var conversion = logInvocation.SemanticModel!.Compilation.ClassifyCommonConversion(type, _iLoggerType);
                    return conversion.IsIdentity || (conversion.IsReference && conversion.IsImplicit);
                }

                static IOperation? GetInstanceResolvingConditionalAccess(IInvocationOperation invocation)
                    => ResolveConditionalAccessInstance(invocation.GetInstance());

                static IOperation? ResolveConditionalAccessInstance(IOperation? operation)
                {
                    var instance = WalkDownParenthesesAndConversions(operation);

                    if (instance is IConditionalAccessInstanceOperation conditionalAccessInstance)
                    {
                        return conditionalAccessInstance.GetConditionalAccess()?.Operation;
                    }

                    return instance;
                }

                bool IsSameLogLevel(IArgumentOperation isEnabledArgument)
                {
                    if (isEnabledArgument.Value.ConstantValue.HasValue)
                    {
                        int isEnabledLogLevel = (int)isEnabledArgument.Value.ConstantValue.Value!;

                        return logLevel == LogLevelPassedAsParameter
                            ? logLevelArgumentOperation?.Value.HasConstantValue(isEnabledLogLevel) ?? false
                            : isEnabledLogLevel == logLevel;
                    }

                    return SymbolEqualityComparer.Default.Equals(
                        isEnabledArgument.Value.GetReferencedMemberOrLocalOrParameter(),
                        logLevelArgumentOperation?.Value.GetReferencedMemberOrLocalOrParameter());
                }
            }
        }
    }
}
