// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.CodeAnalysis.FlowAnalysis.DataFlow
{
    /// <summary>
    /// Marker interface for analysis results from execution of <see cref="DataFlowAnalysis"/> on a control flow graph.
    /// Primarily exists for specifying constraints on analysis result type parameters.
    /// </summary>
    public interface IDataFlowAnalysisResult<TAbstractAnalysisValue>
    {
        ControlFlowGraph ControlFlowGraph { get; }
        (TAbstractAnalysisValue Value, PredicateValueKind PredicateValueKind)? ReturnValueAndPredicateKind { get; }
        object? AnalysisDataForUnhandledThrowOperations { get; }
        object? TaskWrappedValuesMap { get; }
        LambdaAndLocalFunctionAnalysisInfo LambdaAndLocalFunctionAnalysisInfo { get; }
    }

#if DEBUG
    /// <summary>
    /// Debug only access to the per-operation results of an <see cref="IDataFlowAnalysisResult{TAbstractAnalysisValue}"/>,
    /// used to verify that re-using a memoized interprocedural analysis result is indistinguishable from a new analysis.
    /// </summary>
    internal interface IDataFlowAnalysisResultVerification<TAbstractAnalysisValue>
    {
        /// <summary>
        /// Determines if <paramref name="other"/> has the same per-operation values and predicate kinds,
        /// and equivalent nested interprocedural and standalone local function analysis results.
        /// </summary>
        bool HasEquivalentOperationResults(IDataFlowAnalysisResult<TAbstractAnalysisValue> other);
    }
#endif
}
