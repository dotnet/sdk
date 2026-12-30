// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Analyzer.Utilities.FlowAnalysis.Analysis.TaintedDataAnalysis;
using Analyzer.Utilities.PooledObjects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis.DataFlow;
using Microsoft.CodeAnalysis.FlowAnalysis.DataFlow.PointsToAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis.DataFlow.ValueContentAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.NetCore.Analyzers.Security
{
    using ValueContentAnalysisResult = DataFlowAnalysisResult<ValueContentBlockAnalysisResult, ValueContentAbstractValue>;

    /// <summary>
    /// Base class to aid in implementing tainted data analyzers.
    /// </summary>
    public abstract class SourceTriggeredTaintedDataAnalyzerBase : DiagnosticAnalyzer
    {
        // The engine defaults to three nested method calls; a higher prepass cap avoids unbounded recursion
        // without pruning any path that its configurable analysis could follow.
        private const int MaxPrepassCallDepth = 32;

        // Bounds the sink reachability check for very large call graphs, e.g. in generated code. Beyond this number of methods,
        // a sink is assumed to be reachable.
        private const int MaxSinkReachabilityMethods = 1024;

        /// <summary>
        /// <see cref="DiagnosticDescriptor"/> for when tainted data enters a sink.
        /// </summary>
        /// <remarks>Format string arguments are:
        /// 0. Sink symbol.
        /// 1. Method name containing the code where the tainted data enters the sink.
        /// 2. Source symbol.
        /// 3. Method name containing the code where the tainted data came from the source.
        /// </remarks>
        protected abstract DiagnosticDescriptor TaintedDataEnteringSinkDescriptor { get; }

        /// <summary>
        /// Kind of tainted data sink.
        /// </summary>
        protected abstract SinkKind SinkKind { get; }

        protected virtual bool RequiresReachableSink => true;

        // Per-analyzer observer keeps performance assertions isolated across concurrent tests.
        internal Action? SinkReachabilityCheckStarted { get; set; }
        internal Action? DataflowAnalysisStarted { get; set; }
        internal Action? ValueContentAnalysisStarted { get; set; }

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(TaintedDataEnteringSinkDescriptor);

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);

            context.RegisterCompilationStartAction(
                (CompilationStartAnalysisContext compilationContext) =>
                {
                    Compilation compilation = compilationContext.Compilation;
                    TaintedDataConfig taintedDataConfig = TaintedDataConfig.GetOrCreate(compilation);
                    TaintedDataSymbolMap<SourceInfo> sourceInfoSymbolMap = taintedDataConfig.GetSourceSymbolMap(this.SinkKind);
                    if (sourceInfoSymbolMap.IsEmpty)
                    {
                        return;
                    }

                    TaintedDataSymbolMap<SinkInfo> sinkInfoSymbolMap = taintedDataConfig.GetSinkSymbolMap(this.SinkKind);
                    if (sinkInfoSymbolMap.IsEmpty)
                    {
                        return;
                    }

                    ConcurrentDictionary<IMethodSymbol, bool>? sinkReachabilityCache = RequiresReachableSink
                        ? new ConcurrentDictionary<IMethodSymbol, bool>(SymbolEqualityComparer.Default)
                        : null;
                    // The callees that dataflow analysis can follow for each scanned method, or a default array if the method contains a sink.
                    var calleesCache = new ConcurrentDictionary<IMethodSymbol, ImmutableArray<IMethodSymbol>>(SymbolEqualityComparer.Default);
                    ConcurrentDictionary<IMethodSymbol, bool>? valueContentAnalysisCache = RequiresReachableSink && sourceInfoSymbolMap.RequiresValueContentAnalysis
                        ? new ConcurrentDictionary<IMethodSymbol, bool>(SymbolEqualityComparer.Default)
                        : null;
                    compilationContext.RegisterOperationBlockStartAction(
                        operationBlockStartContext =>
                        {
                            ISymbol owningSymbol = operationBlockStartContext.OwningSymbol;
                            AnalyzerOptions options = operationBlockStartContext.Options;
                            CancellationToken cancellationToken = operationBlockStartContext.CancellationToken;
                            if (options.IsConfiguredToSkipAnalysis(TaintedDataEnteringSinkDescriptor, owningSymbol, compilation))
                            {
                                return;
                            }

                            Lazy<bool>? mayReachSink = sinkReachabilityCache is not null ? new Lazy<bool>(() =>
                            {
                                SinkReachabilityCheckStarted?.Invoke();
                                return HasReachableSink(operationBlockStartContext.OperationBlocks, compilation, sinkInfoSymbolMap,
                                    this.SinkKind, sinkReachabilityCache, calleesCache, cancellationToken);
                            }) : null;

                            WellKnownTypeProvider wellKnownTypeProvider = WellKnownTypeProvider.GetOrCreate(compilation);
                            Lazy<ControlFlowGraph?> controlFlowGraphFactory = new Lazy<ControlFlowGraph?>(
                                () => operationBlockStartContext.OperationBlocks.GetControlFlowGraph());
                            Lazy<PointsToAnalysisResult?> pointsToFactory = new Lazy<PointsToAnalysisResult?>(
                                () =>
                                {
                                    if (controlFlowGraphFactory.Value == null)
                                    {
                                        return null;
                                    }

                                    InterproceduralAnalysisConfiguration interproceduralAnalysisConfiguration = InterproceduralAnalysisConfiguration.Create(
                                                                    options,
                                                                    SupportedDiagnostics,
                                                                    controlFlowGraphFactory.Value,
                                                                    operationBlockStartContext.Compilation,
                                                                    defaultInterproceduralAnalysisKind: InterproceduralAnalysisKind.ContextSensitive);
                                    return PointsToAnalysis.TryGetOrComputeResult(
                                                                controlFlowGraphFactory.Value,
                                                                owningSymbol,
                                                                options,
                                                                wellKnownTypeProvider,
                                                                PointsToAnalysisKind.Complete,
                                                                interproceduralAnalysisConfiguration,
                                                                interproceduralAnalysisPredicate: null);
                                });
                            Lazy<(PointsToAnalysisResult?, ValueContentAnalysisResult?)> valueContentFactory = new Lazy<(PointsToAnalysisResult?, ValueContentAnalysisResult?)>(
                                () =>
                                {
                                    if (controlFlowGraphFactory.Value == null)
                                    {
                                        return (null, null);
                                    }

                                    InterproceduralAnalysisConfiguration interproceduralAnalysisConfiguration = InterproceduralAnalysisConfiguration.Create(
                                                                    options,
                                                                    SupportedDiagnostics,
                                                                    controlFlowGraphFactory.Value,
                                                                    operationBlockStartContext.Compilation,
                                                                    defaultInterproceduralAnalysisKind: InterproceduralAnalysisKind.ContextSensitive);
                                    ValueContentAnalysisResult? valuecontentAnalysisResult = ValueContentAnalysis.TryGetOrComputeResult(
                                                                    controlFlowGraphFactory.Value,
                                                                    owningSymbol,
                                                                    options,
                                                                    wellKnownTypeProvider,
                                                                    PointsToAnalysisKind.Complete,
                                                                    interproceduralAnalysisConfiguration,
                                                                    out _,
                                                                    out PointsToAnalysisResult? p);

                                    return (p, valuecontentAnalysisResult);
                                });

                            int hasSource = 0;

                            operationBlockStartContext.RegisterOperationAction(
                                operationAnalysisContext =>
                                {
                                    IPropertyReferenceOperation propertyReferenceOperation = (IPropertyReferenceOperation)operationAnalysisContext.Operation;
                                    if (sourceInfoSymbolMap.IsSourceProperty(propertyReferenceOperation.Property))
                                    {
                                        Interlocked.Exchange(ref hasSource, 1);
                                    }
                                },
                                OperationKind.PropertyReference);

                            if (sourceInfoSymbolMap.RequiresParameterReferenceAnalysis)
                            {
                                operationBlockStartContext.RegisterOperationAction(
                                    operationAnalysisContext =>
                                    {
                                        IParameterReferenceOperation parameterReferenceOperation = (IParameterReferenceOperation)operationAnalysisContext.Operation;
                                        if (sourceInfoSymbolMap.IsSourceParameter(parameterReferenceOperation.Parameter, wellKnownTypeProvider))
                                        {
                                            Interlocked.Exchange(ref hasSource, 1);
                                        }
                                    },
                                    OperationKind.ParameterReference);
                            }

                            operationBlockStartContext.RegisterOperationAction(
                                operationAnalysisContext =>
                                {
                                    IInvocationOperation invocationOperation = (IInvocationOperation)operationAnalysisContext.Operation;
                                    // Only check the sinks early if the source check itself needs dataflow analysis.
                                    if (mayReachSink is not null &&
                                        IsSourceThatNeedsDataflowAnalysis(invocationOperation, sourceInfoSymbolMap) &&
                                        !mayReachSink.Value)
                                    {
                                        return;
                                    }

                                    if (sourceInfoSymbolMap.IsSourceMethod(
                                            invocationOperation.TargetMethod,
                                            invocationOperation.Arguments,
                                            pointsToFactory,
                                            valueContentFactory,
                                            out _))
                                    {
                                        Interlocked.Exchange(ref hasSource, 1);
                                    }
                                },
                                OperationKind.Invocation);

                            if (TaintedDataConfig.HasTaintArraySource(SinkKind))
                            {
                                operationBlockStartContext.RegisterOperationAction(
                                    operationAnalysisContext =>
                                    {
                                        IArrayInitializerOperation arrayInitializerOperation = (IArrayInitializerOperation)operationAnalysisContext.Operation;
                                        if (arrayInitializerOperation.GetAncestor<IArrayCreationOperation>(OperationKind.ArrayCreation)?.Type is IArrayTypeSymbol arrayTypeSymbol
                                            && sourceInfoSymbolMap.IsSourceConstantArrayOfType(arrayTypeSymbol, arrayInitializerOperation))
                                        {
                                            Interlocked.Exchange(ref hasSource, 1);
                                        }
                                    },
                                    OperationKind.ArrayInitializer);
                            }

                            operationBlockStartContext.RegisterOperationBlockEndAction(
                                operationBlockAnalysisContext =>
                                {
                                    if (Volatile.Read(ref hasSource) == 0 || mayReachSink is { Value: false })
                                    {
                                        return;
                                    }

                                    if (controlFlowGraphFactory.Value == null)
                                    {
                                        return;
                                    }

                                    TaintedDataSymbolMap<SanitizerInfo> sanitizerInfoSymbolMap = taintedDataConfig.GetSanitizerSymbolMap(this.SinkKind);
                                    // Computed source values and branch predicates may need value-content flow,
                                    // even when every literal array element is already known.
                                    bool performValueContentAnalysis = valueContentAnalysisCache is null ||
                                        sanitizerInfoSymbolMap.RequiresValueContentAnalysis ||
                                        sinkInfoSymbolMap.RequiresValueContentAnalysis ||
                                        (sourceInfoSymbolMap.RequiresValueContentAnalysis &&
                                            MayRequireValueContentAnalysis(operationBlockStartContext.OperationBlocks,
                                                compilation, sourceInfoSymbolMap, valueContentAnalysisCache,
                                                cancellationToken));
                                    DataflowAnalysisStarted?.Invoke();
                                    TaintedDataAnalysisResult? taintedDataAnalysisResult = TaintedDataAnalysis.TryGetOrComputeResult(
                                        controlFlowGraphFactory.Value,
                                        operationBlockAnalysisContext.Compilation,
                                        operationBlockAnalysisContext.OwningSymbol,
                                        operationBlockAnalysisContext.Options,
                                        TaintedDataEnteringSinkDescriptor,
                                        sourceInfoSymbolMap,
                                        sanitizerInfoSymbolMap,
                                        sinkInfoSymbolMap,
                                        performValueContentAnalysis,
                                        onValueContentAnalysis: ValueContentAnalysisStarted);
                                    if (taintedDataAnalysisResult == null)
                                    {
                                        return;
                                    }

                                    foreach (TaintedDataSourceSink sourceSink in taintedDataAnalysisResult.TaintedDataSourceSinks)
                                    {
                                        if (!sourceSink.SinkKinds.Contains(this.SinkKind))
                                        {
                                            continue;
                                        }

                                        foreach (SymbolAccess sourceOrigin in sourceSink.SourceOrigins)
                                        {
                                            // Something like:
                                            // CA3001: Potential SQL injection vulnerability was found where '{0}' in method '{1}' may be tainted by user-controlled data from '{2}' in method '{3}'.
                                            Diagnostic diagnostic = Diagnostic.Create(
                                                this.TaintedDataEnteringSinkDescriptor,
                                                sourceSink.Sink.Location,
                                                additionalLocations: new Location[] { sourceOrigin.Location },
                                                messageArgs: new object[] {
                                            sourceSink.Sink.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                            sourceSink.Sink.AccessingMethod.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                            sourceOrigin.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                            sourceOrigin.AccessingMethod.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)});
                                            operationBlockAnalysisContext.ReportDiagnostic(diagnostic);
                                        }
                                    }
                                });
                        });
                });
        }

        /// <summary>
        /// Checks if any code that the dataflow engine can follow from the given blocks contains a sink.
        /// </summary>
        /// <remarks>
        /// The engine only follows invocations, object creations, lambdas and local functions, and only if the target has a body
        /// in this compilation and cannot be overridden. Property accessors are included as a precaution, although the engine does
        /// not follow them. It does not follow user-defined operators or Deconstruct methods, so these need no special handling
        /// here. It only knows the targets of delegates that are created in the followed code, and their bodies are checked where
        /// the delegate is created.
        /// </remarks>
        private static bool HasReachableSink(
            ImmutableArray<IOperation> operationBlocks,
            Compilation compilation,
            TaintedDataSymbolMap<SinkInfo> sinkInfoSymbolMap,
            SinkKind sinkKind,
            ConcurrentDictionary<IMethodSymbol, bool> sinkReachabilityCache,
            ConcurrentDictionary<IMethodSymbol, ImmutableArray<IMethodSymbol>> calleesCache,
            CancellationToken cancellationToken)
        {
            using PooledHashSet<IMethodSymbol> callees = PooledHashSet<IMethodSymbol>.GetInstance(SymbolEqualityComparer.Default);
            foreach (IOperation operationBlock in operationBlocks)
            {
                if (HasSinkOrAddCallees(operationBlock))
                {
                    return true;
                }
            }

            // Each visited method with the method it was first called from, or null if it is called from the given blocks.
            var callers = new Dictionary<IMethodSymbol, IMethodSymbol?>(SymbolEqualityComparer.Default);
            var pendingMethods = new Stack<IMethodSymbol>();
            AddPendingMethods(callees, caller: null);
            while (pendingMethods.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (callers.Count > MaxSinkReachabilityMethods)
                {
                    // Nothing is known about the visited methods, so do not cache a result for them.
                    return true;
                }

                IMethodSymbol method = pendingMethods.Pop();
                if (!sinkReachabilityCache.TryGetValue(method, out bool canReachSink))
                {
                    ImmutableArray<IMethodSymbol> methodCallees = GetCallees(method);
                    canReachSink = methodCallees.IsDefault;
                    if (!canReachSink)
                    {
                        AddPendingMethods(methodCallees, method);
                    }
                }

                if (canReachSink)
                {
                    for (IMethodSymbol? caller = method; caller is not null; caller = callers[caller])
                    {
                        sinkReachabilityCache.TryAdd(caller, true);
                    }

                    return true;
                }
            }

            // No sink in the transitive closure, so none of the visited methods can reach one, even if they are recursive.
            foreach (IMethodSymbol method in callers.Keys)
            {
                sinkReachabilityCache.TryAdd(method, false);
            }

            return false;

            void AddPendingMethods(IEnumerable<IMethodSymbol> methods, IMethodSymbol? caller)
            {
                foreach (IMethodSymbol method in methods)
                {
                    if (!callers.ContainsKey(method))
                    {
                        callers.Add(method, caller);
                        pendingMethods.Push(method);
                    }
                }
            }

            ImmutableArray<IMethodSymbol> GetCallees(IMethodSymbol method)
            {
                if (!calleesCache.TryGetValue(method, out ImmutableArray<IMethodSymbol> result))
                {
                    callees.Clear();

                    // Without a block (e.g. auto-property accessors), there is nothing to follow.
                    IBlockOperation? block = method.GetTopmostOperationBlock(compilation, cancellationToken);
                    result = block is not null && HasSinkOrAddCallees(block.GetRoot()) ? default : callees.ToImmutableArray();
                    calleesCache.TryAdd(method, result);
                }

                return result;
            }

            bool HasSinkOrAddCallees(IOperation root)
            {
                bool hasImplicitCalls = false;
                foreach (IOperation operation in root.DescendantsAndSelf())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (operation is IDynamicInvocationOperation || IsSinkOrAddCallee(operation))
                    {
                        return true;
                    }

                    hasImplicitCalls |= operation is IForEachLoopOperation or IUsingOperation or IUsingDeclarationOperation ||
                        (operation is ILockOperation { LockedValue.Type: { } lockedType } && IsThreadingLockFromSource(lockedType));
                }

                if (!hasImplicitCalls)
                {
                    return false;
                }

                // The calls to GetEnumerator, MoveNext, Current, Dispose and EnterScope are only visible in the control flow graph.
                return !root.TryGetEnclosingControlFlowGraph(out ControlFlowGraph? cfg) || HasSinkOrAddCalleesInGraph(cfg);
            }

            // Only a System.Threading.Lock that is declared in this compilation, e.g. a polyfill, has methods that can be followed.
            bool IsThreadingLockFromSource(ITypeSymbol type) =>
                SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) &&
                SymbolEqualityComparer.Default.Equals(type, compilation.GetTypeByMetadataName("System.Threading.Lock"));

            bool HasSinkOrAddCalleesInGraph(ControlFlowGraph cfg)
            {
                foreach (IOperation operation in cfg.DescendantOperations())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (IsSinkOrAddCallee(operation) ||
                        (operation is IFlowAnonymousFunctionOperation lambda &&
                            HasSinkOrAddCalleesInGraph(cfg.GetAnonymousFunctionControlFlowGraphInScope(lambda, cancellationToken))))
                    {
                        return true;
                    }
                }

                foreach (IMethodSymbol localFunction in cfg.LocalFunctions)
                {
                    if (HasSinkOrAddCalleesInGraph(cfg.GetLocalFunctionControlFlowGraphInScope(localFunction, cancellationToken)))
                    {
                        return true;
                    }
                }

                return false;
            }

            bool IsSinkOrAddCallee(IOperation operation)
            {
                switch (operation)
                {
                    case IInvocationOperation invocation:
                        return IsSinkMethodOrAdd(invocation.TargetMethod);

                    case IObjectCreationOperation { Constructor: { } constructor }:
                        return IsSinkMethodOrAdd(constructor);

                    case IMethodReferenceOperation reference:
                        return IsSinkMethodOrAdd(reference.Method);

                    case IPropertyReferenceOperation { Property: var property }:
                        AddCallee(property.GetMethod);
                        AddCallee(property.SetMethod);
                        return IsSinkProperty(property, sinkInfoSymbolMap, sinkKind);

                    case IPropertyInitializerOperation initializer:
                        return initializer.InitializedProperties.Any(property => IsSinkProperty(property, sinkInfoSymbolMap, sinkKind));

                    default:
                        return false;
                }
            }

            bool IsSinkMethodOrAdd(IMethodSymbol method)
            {
                AddCallee(method);
                return IsSinkMethod(method, sinkInfoSymbolMap, sinkKind);
            }

            void AddCallee(IMethodSymbol? method)
            {
                // The dataflow engine cannot analyze metadata bodies or dispatch to virtual implementations.
                if (method is null ||
                    !SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly) ||
                    method.IsAbstract || method.IsVirtual || method.IsOverride || method.IsImplicitlyDeclared)
                {
                    return;
                }

                callees.Add(method.OriginalDefinition);
            }
        }

        private static bool IsSinkMethod(IMethodSymbol method, TaintedDataSymbolMap<SinkInfo> sinkInfoSymbolMap, SinkKind sinkKind)
        {
            foreach (SinkInfo sinkInfo in sinkInfoSymbolMap.GetInfosForType(method.ContainingType))
            {
                if (!sinkInfo.SinkKinds.Contains(sinkKind))
                {
                    continue;
                }

                if (method.MethodKind == MethodKind.Constructor &&
                    sinkInfo.IsAnyStringParameterInConstructorASink &&
                    method.Parameters.Any(parameter => parameter.Type.SpecialType == SpecialType.System_String))
                {
                    return true;
                }

                if (sinkInfo.SinkMethodParameters.TryGetValue(method.MetadataName, out ImmutableHashSet<string>? sinkParameters) &&
                    method.Parameters.Any(parameter => sinkParameters.Contains(parameter.MetadataName)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSinkProperty(IPropertySymbol property, TaintedDataSymbolMap<SinkInfo> sinkInfoSymbolMap, SinkKind sinkKind)
        {
            return sinkInfoSymbolMap.GetInfosForType(property.ContainingType)
                .Any(sinkInfo => sinkInfo.SinkKinds.Contains(sinkKind) && sinkInfo.SinkProperties.Contains(property.MetadataName));
        }

        private static bool MayRequireValueContentAnalysis(
            ImmutableArray<IOperation> operationBlocks,
            Compilation compilation,
            TaintedDataSymbolMap<SourceInfo> sourceInfoSymbolMap,
            ConcurrentDictionary<IMethodSymbol, bool> cache,
            CancellationToken cancellationToken)
        {
            using PooledHashSet<IMethodSymbol> visitingMethods = PooledHashSet<IMethodSymbol>.GetInstance(SymbolEqualityComparer.Default);
            return operationBlocks.Any(block =>
                MayRequireValueContentAnalysis(block, compilation, sourceInfoSymbolMap, cache, visitingMethods, cancellationToken));
        }

        private static bool MayRequireValueContentAnalysis(
            IOperation root,
            Compilation compilation,
            TaintedDataSymbolMap<SourceInfo> sourceInfoSymbolMap,
            ConcurrentDictionary<IMethodSymbol, bool> cache,
            PooledHashSet<IMethodSymbol> visitingMethods,
            CancellationToken cancellationToken)
        {
            foreach (IOperation operation in root.DescendantsAndSelf())
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (operation)
                {
                    case IArrayInitializerOperation initializer
                        when initializer.GetAncestor<IArrayCreationOperation>(OperationKind.ArrayCreation)?.Type is IArrayTypeSymbol arrayType
                            && sourceInfoSymbolMap.IsSourceConstantArrayOfType(arrayType, initializer)
                            && initializer.ElementValues.Any(element => !element.ConstantValue.HasValue):
                        // Nonconstant elements can become literals through value propagation.
                        return true;

                    case IInvocationOperation invocation:
                        if (IsValueContentSource(invocation.TargetMethod, invocation.Arguments, sourceInfoSymbolMap) ||
                            MethodMayRequireValueContentAnalysis(invocation.TargetMethod, compilation, sourceInfoSymbolMap,
                                cache, visitingMethods, cancellationToken))
                        {
                            return true;
                        }

                        break;

                    case IObjectCreationOperation creation when creation.Constructor is IMethodSymbol constructor:
                        if (IsValueContentSource(constructor, creation.Arguments, sourceInfoSymbolMap) ||
                            MethodMayRequireValueContentAnalysis(constructor, compilation, sourceInfoSymbolMap,
                                cache, visitingMethods, cancellationToken))
                        {
                            return true;
                        }

                        break;

                    case IPropertyReferenceOperation property:
                        if ((property.Property.GetMethod is IMethodSymbol getter &&
                                MethodMayRequireValueContentAnalysis(getter, compilation, sourceInfoSymbolMap,
                                    cache, visitingMethods, cancellationToken)) ||
                            (property.Property.SetMethod is IMethodSymbol setter &&
                                MethodMayRequireValueContentAnalysis(setter, compilation, sourceInfoSymbolMap,
                                    cache, visitingMethods, cancellationToken)))
                        {
                            return true;
                        }

                        break;

                    case IMethodReferenceOperation reference:
                        if (sourceInfoSymbolMap.GetInfosForType(reference.Method.ContainingType)
                                .Any(source => source.TaintedMethodsNeedsValueContentAnalysis.Count > 0) ||
                            MethodMayRequireValueContentAnalysis(reference.Method, compilation, sourceInfoSymbolMap,
                                cache, visitingMethods, cancellationToken))
                        {
                            return true;
                        }

                        break;

                    case IDynamicInvocationOperation:
                    case IForEachLoopOperation:
                    case IUsingOperation:
                    case IUsingDeclarationOperation:
                    case IDeconstructionAssignmentOperation:
                    case ILockOperation lockOperation when lockOperation.LockedValue.Type is ITypeSymbol lockedType &&
                        SymbolEqualityComparer.Default.Equals(lockedType, compilation.GetTypeByMetadataName("System.Threading.Lock")):
                    case IConditionalOperation conditional when !conditional.Condition.ConstantValue.HasValue:
                    case ICatchClauseOperation { Filter: { ConstantValue.HasValue: false } }:
                    case ILoopOperation:
                    case ISwitchOperation:
                    case ISwitchExpressionOperation:
                    case IConditionalAccessOperation:
                    case ICoalesceOperation:
                    case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr }:
                    case IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.And or BinaryOperatorKind.Or }:
                    case IConversionOperation { OperatorMethod: not null }:
                    case IBinaryOperation { OperatorMethod: not null }:
                    case IUnaryOperation { OperatorMethod: not null }:
                    case ICompoundAssignmentOperation { OperatorMethod: not null }:
                    case IIncrementOrDecrementOperation { OperatorMethod: not null }:
                        return true;
                }
            }

            return false;
        }

        /// <remarks>
        /// This runs for every invocation, so it avoids the allocations of LINQ.
        /// </remarks>
        private static bool IsSourceThatNeedsDataflowAnalysis(IInvocationOperation invocation, TaintedDataSymbolMap<SourceInfo> sourceInfoSymbolMap)
        {
            string methodName = invocation.TargetMethod.Name;
            foreach (SourceInfo sourceInfo in sourceInfoSymbolMap.GetInfosForType(invocation.TargetMethod.ContainingType))
            {
                if (!sourceInfo.TaintedMethodsNeedsPointsToAnalysis.IsEmpty)
                {
                    foreach ((MethodMatcher methodMatcher, _) in sourceInfo.TaintedMethodsNeedsPointsToAnalysis)
                    {
                        if (methodMatcher(methodName, invocation.Arguments))
                        {
                            return true;
                        }
                    }
                }

                if (!sourceInfo.TaintedMethodsNeedsValueContentAnalysis.IsEmpty)
                {
                    foreach ((MethodMatcher methodMatcher, _) in sourceInfo.TaintedMethodsNeedsValueContentAnalysis)
                    {
                        if (methodMatcher(methodName, invocation.Arguments))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static bool IsValueContentSource(
            IMethodSymbol method,
            ImmutableArray<IArgumentOperation> arguments,
            TaintedDataSymbolMap<SourceInfo> sourceInfoSymbolMap)
        {
            return sourceInfoSymbolMap.GetInfosForType(method.ContainingType)
                .Any(source => source.TaintedMethodsNeedsValueContentAnalysis
                    .Any(entry => entry.MethodMatcher(method.Name, arguments)));
        }

        private static bool MethodMayRequireValueContentAnalysis(
            IMethodSymbol method,
            Compilation compilation,
            TaintedDataSymbolMap<SourceInfo> sourceInfoSymbolMap,
            ConcurrentDictionary<IMethodSymbol, bool> cache,
            PooledHashSet<IMethodSymbol> visitingMethods,
            CancellationToken cancellationToken)
        {
            if (method.MethodKind == MethodKind.DelegateInvoke)
            {
                return true;
            }

            if (!SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly))
            {
                return false;
            }

            if (method.IsAbstract || method.IsVirtual || method.IsOverride)
            {
                return true;
            }

            if (method.IsImplicitlyDeclared)
            {
                return false;
            }

            method = method.OriginalDefinition;
            if (cache.TryGetValue(method, out bool requiresValueContent))
            {
                return requiresValueContent;
            }

            if (visitingMethods.Count >= MaxPrepassCallDepth || !visitingMethods.Add(method))
            {
                return true;
            }

            try
            {
                IBlockOperation? block = method.GetTopmostOperationBlock(compilation, cancellationToken);
                requiresValueContent = block is null ||
                    MayRequireValueContentAnalysis(block.GetRoot(), compilation, sourceInfoSymbolMap, cache,
                        visitingMethods, cancellationToken);
                cache.TryAdd(method, requiresValueContent);
                return requiresValueContent;
            }
            finally
            {
                visitingMethods.Remove(method);
            }
        }
    }
}