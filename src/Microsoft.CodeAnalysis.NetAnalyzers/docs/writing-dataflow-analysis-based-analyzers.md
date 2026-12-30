# Writing dataflow analysis based analyzers

## Introduction

### Definition

Data-flow analysis is a technique for gathering information about the possible set of values calculated at various points in a computer program. A program's control flow graph (CFG) is used to determine those parts of a program to which a particular value assigned to a variable might propagate.

### Theory and concepts

Please read [this introductory article](https://wikipedia.org/wiki/Data-flow_analysis) to understand the basic terminology, concepts and common algorithms for dataflow analysis.

### ControlFlowGraph (CFG) API

[Microsoft.CodeAnalysis](https://www.nuget.org/packages/Microsoft.CodeAnalysis/) NuGet package provides public APIs to generate a ControlFlowGraph based on low-level IOperation nodes as statements/instructions within a basic block. See more [details](https://github.com/dotnet/roslyn/blob/1deafee3682da88bf07d1c18521a99f47446cee8/src/Compilers/Core/Portable/Operations/ControlFlowGraph.cs#L13-L20).

## Dataflow analysis framework

We have built a dataflow analysis [framework](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow) based on the above CFG API in this repo. Additionally, we have implemented certain [well-known dataflow analyses](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis) on top of this framework. This enables you to implement either or both of the following:

1. Write dataflow based analyzers which consume the analysis result from these well-known analyses.
2. Write your own custom dataflow analyses, which can optionally consume analysis results from these well-known analyses.

Let us start by listing out the most important concepts and datatypes in our framework.

### Important concepts and datatypes

1. [DataflowAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowAnalysis.cs): Base type for all dataflow analyses on a control flow graph. It performs a worklist based approach to flow abstract data values across the basic blocks until a fix point is reached.

2. [AbstractDataFlowAnalysisContext](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractDataFlowAnalysisContext.cs): Base type for analysis contexts for execution of DataFlowAnalysis on a control flow graph. It is the primary input to the core dataflow analysis computation routine [DataFlowAnalysis.Run](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowAnalysis.cs#L52), and includes things such as input CFG, owning symbol, etc.

3. [DataFlowAnalysisResult](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowAnalysisResult.cs): Result from execution of DataFlowAnalysis on a control flow graph. It stores:
    1. Analysis values for all operations in the graph and
    2. `AbstractBlockAnalysisResult` for every basic block in the graph and
    3. Merged analysis state for all the unhandled throw operations in the graph.

4. [AbstractBlockAnalysisResult](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractBlockAnalysisResult.cs): Common base type for result from execution of DataFlowAnalysis on a basic block.

5. [AbstractDomain](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractDomain.cs): Abstract domain for DataFlowAnalysis to merge and compare values across different control flow paths. The primary abstract domains of interest are:
    1. [AbstractValueDomain](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractValueDomain.cs): Abstract value domain for a DataFlowAnalysis to merge and compare individual dataflow analysis values.
    2. [AbstractAnalysisDomain](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractAnalysisDomain.cs): Abstract analysis domain for a DataFlowAnalysis to merge and compare entire analysis data sets or dictionary of analysis values.

    Each dataflow analysis must define its own value domain and analysis domain. These domains are used by DataFlowAnalysis to perform following primary operations:
    1. _Merge_ individual analysis values and analysis sets at various program points in the graph and also at start of basic blocks which have more then one incoming control flow branches.
    2. _Compare_ analysis values at same program point/basic blocks across different flow analysis iterations to determine if the algorithm has reached a fix point and can be terminated.

6. [DataFlowOperationVisitor](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowOperationVisitor.cs): Operation visitor to flow the abstract dataflow analysis values across a given statement (IOperation) in a basic block or a given control flow branch. Operation visitor basically defines the _transfer functions_ for analysis values.

7. [AnalysisEntity](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AnalysisEntity.cs): Primary entity for which analysis data is tracked by majority of dataflow analyses. The entity is based on one or more of the following:
    1. An [ISymbol](https://github.com/dotnet/roslyn/blob/version-3.0.0/src/Compilers/Core/Portable/Symbols/ISymbol.cs)
    2. One or more [AbstractIndex](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractIndex.cs) indices to index into the parent entity. For example, an index into an array or collection.
    3. "this" or "Me" instance.
    4. An allocation or an object creation.

    Each entity has:
    1. An associated non-null "Type" and
    2. A non-null "InstanceLocation" indicating the abstract location at which the entity is located and
    3. An optional parent entity if this entity has the same "InstanceLocation" as the parent (i.e. parent is a value type allocated on stack).

8. [AbstractLocation](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractLocation.cs): Represents an abstract analysis location. This may be used to represent a location where an AnalysisEntity resides, i.e. `AnalysisEntity.InstanceLocation` or a location that is pointed to by a reference type variable, and tracked with [PointsToAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/PointsToAnalysis/PointsToAnalysis.cs). An analysis location can be created for one of the following cases:
    1. An allocation or an object creation operation.
    2. Location for the implicit 'this' or 'Me' instance being analyzed.
    3. Location created for certain symbols which do not have a declaration in executable code, i.e. no IOperation for declaration (such as parameter symbols, member symbols, etc.).
    4. Location created for flow capture entities, i.e. for [InterproceduralCaptureId](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/InterproceduralCaptureId.cs) created for [IFlowCaptureOperation](https://github.com/dotnet/roslyn/blob/version-3.0.0/src/Compilers/Core/Portable/Operations/IFlowCaptureOperation.cs) or [IFlowCaptureReferenceOperation](https://github.com/dotnet/roslyn/blob/version-3.0.0/src/Compilers/Core/Portable/Operations/IFlowCaptureReferenceOperation.cs).

9. [PointsToAbstractValue](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/PointsToAnalysis/PointsToAbstractValue.cs): Abstract PointsTo value for an AnalysisEntity/IOperation tracked by PointsToAnalysis. It contains the set of possible AbstractLocations that the entity or the operation can point to and the "Kind" of the location(s).

## Implementing a custom dataflow analysis

Now that we are familiar with the basic concepts and data types for flow analysis, let us walk through an existing flow analysis implementation and a step by step guide to creating your own flow analysis implementation, say `MyCustomAnalysis`. We will use [ValueContentAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis) as the sample flow analysis implementation.

1. Start by creating a new folder, say `MyCustomAnalysis` within [this folder](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis) in the repo.

2. Add **MyCustomAnalysis.cs** that defines **MyCustomAnalysis**: Sub-type of `DataFlowAnalysis` that provides the public entry points `TryGetOrComputeResult` into your analysis. It takes a bunch of input parameters, packages them into your analysis specific analysis context, and invokes `DataFlowAnalysis.TryGetOrComputeResultForAnalysisContext` to compute the analysis result. The implementation of this type should be almost identical for all analyses. Note that the type arguments for this type will be defined in subsequent steps. See [ValueContentAnalysis.cs](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysis.cs) for reference.

3. Add **MyCustomAbstractValue.cs** that defines **MyCustomAbstractValue**: This type defines the core analysis _value_ that needs to be tracked by your analysis. For example, ValueContentAnalysis defines [ValueContentAbstractValue](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAbstractValue.cs), such that each instance of `ValueContentAbstractValue` contains a set of potential constant literal values and a [ValueContainsNonLiteralState](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContainsNonLiteralState.cs) for the non-literal state of the abstract value. It also defines a bunch of static instances of common value content values, see [here](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAbstractValue.cs#L23-L32).

4. Add **MyCustomAnalysis.MyCustomAbstractValueDomain.cs** that defines **MyCustomAbstractValueDomain**: Sub-type of `AbstractValueDomain` that defines how to compare and merge different `MyCustomAbstractValue` across different control flow paths or flow analysis iterations. For example, see [ValueContentAbstractValueDomain](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysis.ValueContentAbstractDomain.cs)

5. Define the core data structure for the global CFG wide and/or per-block _analysis data_ that will tracked by your analysis, i.e. **MyCustomAnalysisData**. For most analyses, you likely won't need to define a separate type or source file for `MyCustomAnalysisData`. A likely definition would be just a using such as `using MyCustomAnalysisData = DictionaryAnalysisData<AnalysisEntity, MyCustomAbstractValue>;`. See [here](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/DisposeAnalysis/DisposeAnalysis.cs#L13) for such an example for `DisposeAnalysisData`. However, for complex cases, you may need to define your own `MyCustomAnalysisData` user defined type. For example, see [ValueContentAnalysisData](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysisData.cs) that has an aggregated analysis data, which contains core analysis data dictionary from AnalysisEntity to ValueContentAbstractValue per-basic block and additional predicated analysis data.

6. Define **MyCustomAnalysisDomain**: Sub-type of `AbstractAnalysisDomain` that defines how to compare and merge different `MyCustomAnalysisData` data sets across different control flow paths or flow analysis iterations. For most analyses, where `MyCustomAnalysisData` is defined as a simple dictionary, this domain will be defined with a simple using such as `using MyCustomAnalysisDomain = MapAbstractDomain<AnalysisEntity, MyCustomAbstractValue>;`. See [here](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/DisposeAnalysis/DisposeAnalysis.cs#L14) for such an example for `DisposeAnalysisDomain`. However, for complex cases, you may need to define your own `MyCustomAnalysisDomain` user defined type, such as [ValueContentAnalysis.CoreAnalysisDataDomain](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysis.CoreAnalysisDataDomain.cs).

7. Add **MyCustomAnalysis.MyCustomBlockAnalysisResult.cs** that defines **MyCustomBlockAnalysisResult**: Sub-type of `AbstractBlockAnalysisResult` that is the immutable per-basic block result from dataflow analysis. It is immutable equivalent of the mutable `MyCustomAnalysisData` that was used during flow analysis execution. For reference, see [ValueContentBlockAnalysisResult](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentBlockAnalysisResult.cs), the core immutable data exposed being `ImmutableDictionary<AnalysisEntity, ValueContentAbstractValue>`.

8. Define **MyCustomAnalysisResult**: Parameterized version of `DataFlowAnalysisResult` with `MyCustomBlockAnalysisResult` and `MyCustomAbstractValue` as type arguments. For most cases, this will be just a simple using directive such as `using MyCustomAnalysisResult = DataFlowAnalysisResult<MyCustomBlockAnalysisResult, MyCustomAbstractValue>;`. For example, see [ValueContentAnalysisResult](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysis.cs#L12).

9. Add **MyCustomAnalysisContext.cs** that defines **MyCustomAnalysisContext**: Sub-type of `AbstractDataFlowAnalysisContext` that packages the core input parameters to dataflow analysis. Most of the code in this type is common boiler plate code that is identical for all analyses. You should be able to just clone an existing file, for example [ValueContentAnalysisContext.cs](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysisContext.cs), and just do a simple find and replace of "ValueContent" with "MyCustom" in the file.

10. Add **MyCustomAnalysis.MyCustomDataFlowOperationVisitor.cs** that defines **MyCustomDataFlowOperationVisitor**: Sub-type of `DataFlowOperationVisitor` that contains the core operation visitor, which tracks the `CurrentAnalysisData` and overrides the required `VisitXXXOperation` to define the transfer functions for how the current analysis data changes with operations and also computes the analysis values for the overridden operation (program points in CFG). You have three potential options for implementing this operation visitor:
    1. Derive from [AnalysisEntityDataFlowOperationVisitor](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AnalysisEntityDataFlowOperationVisitor.cs): If your core `MyCustomAnalysisData` is a dictionary keyed on `AnalysisEntity`, then you should most likely be deriving from this type. This operation visitor is intended for all analyses which track some data pertaining to symbols, which are represented by analysis entities. For example, [ValueContentDataFlowOperationVisitor](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysis.ValueContentDataFlowOperationVisitor.cs#L18) derives from this visitor.
    2. Derive from [AbstractLocationDataFlowOperationVisitor](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AbstractLocationDataFlowOperationVisitor.cs): If your core `MyCustomAnalysisData` is a dictionary keyed on `AbstractLocation`, then you should most likely be deriving from this type. This operation visitor is intended for all analyses which track some data pertaining to locations/allocations, which are represented by abstract locations. For example, [DisposeDataFlowOperationVisitor](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/DisposeAnalysis/DisposeAnalysis.DisposeDataFlowOperationVisitor.cs#L22) derives from this visitor.
    3. Derive from [DataFlowOperationVisitor](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowOperationVisitor.cs): If none of the above two special visitor sub-types are suitable for your analysis, you can directly sub-type the core `DataFlowOperationVisitor`, although you will likely have a more complicated implementation with many more overrides. Hopefully, this will not be required often.

Once you have implemented the above custom analysis pieces, your dataflow analyzers can invoke `MyCustomAnalysis.TryGetOrComputeResult` API to get the analysis result. Your analyzer can then consume any of the below components of the analysis result:

   1. Analysis values for any given operation in the graph OR
   2. AbstractBlockAnalysisResult for any basic block in the graph OR
   3. Merged analysis state for all the unhandled throw operations in the graph.

**PERFORMANCE NOTE:** Dataflow analysis is computationally quite expensive, especially for large method bodies with complex control flow and symbols that can lead to large analysis data sets and multiple flow analysis iterations and data set merges to reach fix point. Analyzers should make sure that they have adequate syntactic and/or semantic checks upfront to try and limit the cases where flow analysis is invoked.

When an analysis context is available, acquire CFGs through the shared context-aware extensions in [OperationBlocksExtensions](../src/Utilities/FlowAnalysis/Extensions/OperationBlocksExtensions.cs) or [IOperationExtensions](../src/Utilities/Compiler/Extensions/IOperationExtensions.cs). These populate the helper cache from the host's CFG factory on a miss, so context and interprocedural consumers can reuse the same graph and compatible analysis results. Pass callback contexts as state to noncapturing factories; binding a context method group before the lookup boxes the context even on cache hits. A graph already created by context-free analysis remains canonical while it is live; do not replace it mid-analysis. Each compilation owns a separate cache with weak operation-root keys and weak graph references. Only the weak compilation-to-cache association is static, so unrelated compilations cannot replace its live canonical graphs and abandoned compilations or unused graphs are not retained. Host factories are invoked during acquisition, not retained beyond the callback, and unsupported attribute/parameter-initializer roots still produce no CFG.

[DataFlowAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowAnalysis.cs) also gives each compilation its own result cache, separate for each analysis type. The weak compilation-to-cache association does not keep an abandoned compilation alive. Its [BoundedCacheWithFactory](../src/Utilities/Compiler/BoundedCacheWithFactory.cs) conditionally anchors up to five operation-root result maps to their live keys; this is a bound on root maps, not on contexts within a map. Holding a cached root alive prevents GC alone from discarding its map, while otherwise unreachable key/value cycles can still be collected. Another compilation cannot evict these maps. Activity within the same compilation can still exceed the root-map capacity, so result-cache object identity is not guaranteed after that eviction.

Include all result-affecting policies in analysis-context cache keys. [ValueContentAnalysisContext](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysisContext.cs) compares additional supported types with `SymbolEqualityComparer.Default` and distinguishes their mapping delegate; a matching type-list hash does not establish identity. Keep mapping policies stable while their cached results can be reused. Cached delegates must not share a capture with per-block pooled collections, even after those collections are returned: a later canceled lease can leave unrelated compiler state in the same object. [PlatformCompatibilityAnalyzer](../src/Microsoft.CodeAnalysis.NetAnalyzers/Microsoft.NetCore.Analyzers/InteropServices/PlatformCompatibilityAnalyzer.cs) creates its mapper once per compilation in a dedicated capture containing only mapping symbols.

When reading [DataFlowAnalysisResult](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowAnalysisResult.cs) inside a flow visitor, use the `[IOperation]` accessor with the operation from the CFG. The `[OperationKind, SyntaxNode]` accessor is for callers with operations from the original tree, whose operation instances differ from the CFG's. It initially scans the operation map, then lazily indexes repeated lookups once cumulative scans have examined a map's worth of operations. This keeps isolated lookups allocation-free while avoiding repeated whole-map searches for many candidates, preserving the preference for the first explicit match or the last implicit match.

Source-presence prepasses should stop after finding a source and avoid collecting target sets that only the full analysis needs. When checking multiple predicates for one invocation, compute argument analysis values once and reuse them. The tainted-data source helpers distinguish these original-tree prepasses from CFG visitors so each uses the correct result accessor; the full analysis still retains value-content analysis when computed values or branch predicates require it.

For idempotent merges, reuse existing abstract values and persistent collections when no tracked data changes. For example, merging identical taint origins need not allocate a new value or rebuild its origin set. Do not apply this identity shortcut to merges that accumulate counts, where merging a value with itself can change the result. Preserve widening checks before identity returns: [value-content binary operations](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAbstractValue.cs) can produce more literals than the merge bound permits, even when both merge operands are the same instance.

Argument escape/reset processing runs after the containing invocation, creation, or indexed-property operation, in argument visitation order. The shared visitor groups pending arguments by that parent operation instead of searching all pending arguments after every visited node. Keep this boundary when extending argument handling: a nested call must not reset an outer call's arguments before the outer operation consumes their values.

Indexer keys in [AnalysisEntityFactory](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AnalysisEntityFactory.cs) use bound parameter order, independently of argument visitation order. Reordered C# named arguments must identify the same element. Unbound or duplicate parameter positions in error-recovery operations are not tracked as valid keys, and pooled index builders must be disposed even when argument access fails.

[AnalysisEntity](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AnalysisEntity.cs) hashes are lookup filters, not identity. After matching hashes, compare symbols and types with `SymbolEqualityComparer.Default`, and compare actual locations, parents, captures, indices, and call frames. Its dependent location and index types must obey the same contract; a colliding nested component must not conflate otherwise distinct keys. Abstract values (for example [DisposeAbstractValue](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/DisposeAnalysis/DisposeAbstractValue.cs) and [CopyAbstractValue](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/CopyAnalysis/CopyAbstractValue.cs)) and [ArgumentInfo](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/ArgumentInfo.cs) follow it as well: they compare their actual operations, entities, symbols, and set contents after matching hashes. Fixed-point convergence checks and interprocedural callsite memoization rely on this equality.

Child-entity lookup should filter candidates before materializing its immutable result, rather than copying all tracked entities into a temporary set and removing unrelated entries. [PointsToAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/PointsToAnalysis/PointsToAnalysis.PointsToDataFlowOperationVisitor.cs) indexes child candidates by instance location in its monotonically growing [tracked-entity registry](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/PointsToAnalysis/TrackedEntitiesBuilder.cs). That index includes entities from other flow states: lookups must still filter by the current analysis data or tracked default values, as well as the requested ancestor.

[AnalysisEntityBasedPredicateAnalysisData](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/AnalysisEntityBasedPredicateAnalysisData.cs) maintains a separate lazy index of its current keys for value-content, copy, and tainted-data analysis. Key-add/remove/clear notifications from [DictionaryAnalysisData](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DictionaryAnalysisData.cs) keep it synchronized even when predicate application, imports, or copy analysis write directly to `CoreAnalysisData`. Cloned and merged states build their own indexes; do not copy indexes between mutable states or bypass dictionary mutation notifications. Child lookup still applies ancestor filtering and materializes a snapshot before reset/transfer operations mutate the state.

Overlapping indexed writes cache ordered location-hash/rank candidate lists instead of repeatedly scanning the whole map. Candidates still undergo full container and per-index overlap checks: a nonconstant index may alias every compatible constant index. Collect updates before invoking virtual setters, then preserve their captured values and synchronous recursive processing order. Widening can discard literals, so remerging newer sibling state or changing traversal order can change downstream diagnostics; an override can also inspect overlapping state after its base setter returns, so do not defer that setter's nested updates. Key mutations invalidate the ordered candidate lists, including mutations of unrelated keys that can affect dictionary slot reuse. Lists are rebuilt from current dictionary enumeration order and reused while the key set is unchanged. Unchanged value-content merges reuse their existing abstract values without bypassing the widening bound.

Scope and parameter cleanup use a separate index over their fixed tracked-entity snapshot, shared across all roots being removed. Keep that index scoped to the snapshot; sharing it across mutations of the tracked keys would miss newly introduced children.

## Well-known flow analyses

We have some common analyses that you may likely want to consume for your custom dataflow analysis implementation or use directly in dataflow analyzers:

1. [PointsToAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/PointsToAnalysis/PointsToAnalysis.cs): Dataflow analysis to track locations pointed to by AnalysisEntity and IOperation instances. This is the most commonly used dataflow analysis in all our flow based analyzers/analyses. Consider the following example:

    ```csharp
    var x = new MyClass();
    object y = x;
    var z = flag ? new MyClass() : y;
    ```

    PointsToAnalysis will compute that variables `x` and `y` have identical non-null `PointsToAbstractValue`, which contains a single `AbstractLocation` corresponding to the first `IObjectCreationOperation` for `new MyClass()`. Variable `z` has a different `PointsToAbstractValue`, which is guaranteed to be non-null, but has two potential `AbstractLocation`, one for each `IObjectCreationOperation` in the above code.

2. [CopyAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/CopyAnalysis/CopyAnalysis.cs): Dataflow analysis to track AnalysisEntity instances that share the same value type or reference type value, determined based on [CopyAbstractValueKind](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/CopyAnalysis/CopyAbstractValueKind.cs#L8). Consider the following example:

    ```csharp
    var x = new MyClass();
    object y = x;
    int c1 = 0;
    int c2 = 0;
    ```

   CopyAnalysis will compute that variables `x` and `y` have identical `CopyAbstractValue` with `CopyAbstractValueKind.KnownReferenceCopy` with two `AnalysisEntity` instances, one for `x` and one for `y`. Similarly, it will compute that `c1` and `c2` have identical `CopyAbstractValue` with `CopyAbstractValueKind.KnownValueCopy` with two `AnalysisEntity` instances, one for `c1` and one for `c2`. CopyAnalysis is currently off by default for all analyzers as it has known performance issues and needs performance tuning. It can be enabled by end users with editorconfig option [copy_analysis](analyzer-configuration.md#configure-execution-of-copy-analysis-tracks-value-and-reference-copies).

3. [ValueContentAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAnalysis.cs): Dataflow analysis to track possible constant values that might be stored in an AnalysisEntity and IOperation instances. This is identical to constant propagation for constant values stored in non-constant symbols. Consider the following example:

    ```csharp
    int c1 = 0;
    int c2 = 0;
    int c3 = c1 + c2;
    int c4 = flag ? c3 : c3 + param;     // assume 'param' is a parameter for this method block with unknown value content from callers.
    ```

    ValueContentAnalysis will compute that variables `c1`, `c2` and `c3` have identical `ValueContentAbstractValue` with a single literal value `0` and `ValueContainsNonLiteralState.No` to indicate it cannot contain a non-literal value. It will compute that `c4` has a different `ValueContentAbstractValue` with a single literal value `0` and `ValueContainsNonLiteralState.Maybe` to indicate that it may contain some non-literal value(s) in some code path(s).

    [ValueContentAbstractValue](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/ValueContentAnalysis/ValueContentAbstractValue.cs) bounds each set to 10 distinct literals. Both control-flow merges and binary operations widen to an unknown value when their result exceeds this bound. Binary operations enforce the bound while constructing the result, rather than materializing an unbounded Cartesian product first; repeated results do not count toward the bound.

4. [TaintedDataAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/TaintedDataAnalysis/TaintedDataAnalysis.cs): Dataflow analysis to track tainted state of AnalysisEntity and IOperation instances.

5. [PropertySetAnalysis](../src/Utilities/FlowAnalysis/FlowAnalysis/Analysis/PropertySetAnalysis/PropertySetAnalysis.cs): Dataflow analysis to track values assigned to one or more properties of an object to identify and flag incorrect/insecure object state. The upstream `Utilities.UnitTests` project, which held its worked examples, did not migrate into `dotnet/sdk`; the security rules under `Microsoft.NetCore.Analyzers/Security` are the live consumers to read instead.

## Interprocedural dataflow analysis

We also support a complete context sensitive interprocedural flow analysis for invocations of methods within the same compilation. See [InterproceduralAnalysisKind](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/InterproceduralAnalysisKind.cs) for more details.

Interprocedural analysis support is baked into the core `DataFlowOperationVisitor` and each custom dataflow analysis implementation gets all this support for free, without requiring to add any code specific to interprocedural analysis. Each dataflow analysis defines the default `InterproceduralAnalysisKind` in its `TryGetOrComputeResult` entry point, and the analyzer is free to override the interprocedural analysis kind. Interprocedural analysis almost always leads to more precise analysis results at the expense of more computation resources, i.e. it likely takes more memory and time to complete. So, an analyzer should be extremely fine tuned for performance if it defaults to enabling context sensitive interprocedural analysis by default. Note that the end user can override the interprocedural analysis kind for specific rule ID or all dataflow rules with the editorconfig option [interprocedural-analysis-kind](analyzer-configuration.md#interprocedural-analysis-kind). This option takes precedence over the defaults in the `TryGetOrComputeResult` entry points to analysis and also any overrides from individual analyzers invoking this API.

We also have couple of additional configuration/customization points for interprocedural analysis:

1. [InterproceduralAnalysisConfiguration](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/InterproceduralAnalysisConfiguration.cs): Defines interprocedural analysis configuration parameters. For example, `MaxInterproceduralMethodCallChain` and `MaxInterproceduralLambdaOrLocalFunctionCallChain` control the size of the maximum height of the interprocedural call tree. Each analyzer can override the defaults for these chain lengths (3 as of current implementation), and end users can override it with editorconfig options [max_interprocedural_method_call_chain](analyzer-configuration.md#maximum-method-call-chain-length-to-analyze-for-interprocedural-dataflow-analysis) and [max_interprocedural_lambda_or_local_function_call_chain](analyzer-configuration.md#maximum-lambda-or-local-function-call-chain-length-to-analyze-for-interprocedural-dataflow-analysis).

2. [InterproceduralAnalysisPredicate](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/InterproceduralAnalysisPredicate.cs): Optional predicates that can be provided by each analyzer to determine if interprocedural analysis should be invoked or not for specific callsites. For example, [this predicate](../src/Microsoft.CodeAnalysis.NetAnalyzers/Microsoft.NetCore.Analyzers/Runtime/DisposeObjectsBeforeLosingScope.cs#L175) used by dispose analysis significantly trims down the size of interprocedural call trees and provides huge performance improvements for interprocedural analysis.

The caller re-analyzes a callsite every time fixed-point iteration revisits its block. [DataFlowOperationVisitor](../src/Utilities/FlowAnalysis/FlowAnalysis/Framework/DataFlow/DataFlowOperationVisitor.cs) memoizes the inputs of the last callee analysis for each callsite and re-uses its result when the new inputs are equivalent: the interprocedural context (compared by `IsEquivalentInterproceduralAnalysisContext`, including the initial analysis data and its predicate reachability), and every caller value that the callee read through `InterproceduralAnalysisData.GetCachedAbstractValueFromCaller`, which is recorded during the callee analysis and re-read before re-use. A new callee input that reads mutable caller state must be part of this comparison. Debug builds re-analyze the callee when a callsite result is re-used, outside of such a verification, and assert that every part of the result that the caller or a dependent analysis consumes is the same: exit block data, return value, unhandled exception data, task wrapped values, escaped and analyzed lambdas and local functions, per-operation values of the callee and its nested interprocedural results, and analysis specific parts of the result through `IsEquivalentAnalysisResultSpecific`.
