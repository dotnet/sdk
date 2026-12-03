// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Microsoft.CodeAnalysis.FlowAnalysis
{
    /// <summary>
    /// Contains aggregated information about a control flow branch.
    /// </summary>
    public sealed class BranchWithInfo
    {
        /// <summary>
        /// PERF: Locals and flow captures going out of scope only depend on the <see cref="ControlFlowBranch"/>, but are
        /// consumed on every flow through the branch, i.e. on every fixed point iteration of every (interprocedural) analysis.
        /// Compute them once per branch. The cache lives as long as the control flow graph that owns the branch.
        /// </summary>
        private static readonly ConditionalWeakTable<ControlFlowBranch, LeavingRegionsInfo> s_leavingRegionsInfoCache = new();
        private static readonly ConditionalWeakTable<ControlFlowBranch, LeavingRegionsInfo>.CreateValueCallback s_computeLeavingRegionsInfo = ComputeLeavingRegionsInfo;

        internal BranchWithInfo(ControlFlowBranch branch)
            : this(branch, GetLeavingRegionsInfo(branch))
        {
        }

        private BranchWithInfo(ControlFlowBranch branch, LeavingRegionsInfo leavingRegionsInfo)
            : this(branch.Destination!, branch.EnteringRegions, branch.LeavingRegions, branch.FinallyRegions,
                  branch.Semantics, branch.Source.BranchValue,
                  GetControlFlowConditionKind(branch),
                  leavingRegionLocals: leavingRegionsInfo.Locals,
                  leavingRegionFlowCaptures: leavingRegionsInfo.FlowCaptures)
        {
        }

        internal BranchWithInfo(BasicBlock destination)
            : this(destination,
                  enteringRegions: ImmutableArray<ControlFlowRegion>.Empty,
                  leavingRegions: ImmutableArray<ControlFlowRegion>.Empty,
                  finallyRegions: ImmutableArray<ControlFlowRegion>.Empty,
                  kind: ControlFlowBranchSemantics.Regular,
                  branchValue: null,
                  controlFlowConditionKind: ControlFlowConditionKind.None,
                  leavingRegionLocals: ImmutableHashSet<ILocalSymbol>.Empty,
                  leavingRegionFlowCaptures: ImmutableHashSet<CaptureId>.Empty)
        {
        }

        private BranchWithInfo(
            BasicBlock destination,
            ImmutableArray<ControlFlowRegion> enteringRegions,
            ImmutableArray<ControlFlowRegion> leavingRegions,
            ImmutableArray<ControlFlowRegion> finallyRegions,
            ControlFlowBranchSemantics kind,
            IOperation? branchValue,
            ControlFlowConditionKind controlFlowConditionKind,
            IEnumerable<ILocalSymbol> leavingRegionLocals,
            IEnumerable<CaptureId> leavingRegionFlowCaptures)
        {
            Destination = destination;
            Kind = kind;
            EnteringRegions = enteringRegions;
            LeavingRegions = leavingRegions;
            FinallyRegions = finallyRegions;
            BranchValue = branchValue;
            ControlFlowConditionKind = controlFlowConditionKind;
            LeavingRegionLocals = leavingRegionLocals;
            LeavingRegionFlowCaptures = leavingRegionFlowCaptures;
        }

        public BasicBlock Destination { get; }
        public ControlFlowBranchSemantics Kind { get; }
        public ImmutableArray<ControlFlowRegion> EnteringRegions { get; }
        public ImmutableArray<ControlFlowRegion> FinallyRegions { get; }
        public ImmutableArray<ControlFlowRegion> LeavingRegions { get; }
        public IOperation? BranchValue { get; }

        public ControlFlowConditionKind ControlFlowConditionKind { get; }

        public IEnumerable<ILocalSymbol> LeavingRegionLocals { get; }
        public IEnumerable<CaptureId> LeavingRegionFlowCaptures { get; }

        internal BranchWithInfo WithEmptyRegions(BasicBlock destination)
        {
            return new BranchWithInfo(
                destination,
                enteringRegions: ImmutableArray<ControlFlowRegion>.Empty,
                leavingRegions: ImmutableArray<ControlFlowRegion>.Empty,
                finallyRegions: ImmutableArray<ControlFlowRegion>.Empty,
                kind: Kind,
                branchValue: BranchValue,
                controlFlowConditionKind: ControlFlowConditionKind,
                leavingRegionLocals: ImmutableHashSet<ILocalSymbol>.Empty,
                leavingRegionFlowCaptures: ImmutableHashSet<CaptureId>.Empty);
        }

        internal BranchWithInfo With(
            IOperation? branchValue,
            ControlFlowConditionKind controlFlowConditionKind)
        {
            return new BranchWithInfo(Destination, EnteringRegions, LeavingRegions,
                FinallyRegions, Kind, branchValue, controlFlowConditionKind,
                LeavingRegionLocals, LeavingRegionFlowCaptures);
        }

        private static LeavingRegionsInfo GetLeavingRegionsInfo(ControlFlowBranch branch)
            => branch.LeavingRegions.IsEmpty
                ? LeavingRegionsInfo.Empty
                : s_leavingRegionsInfoCache.GetValue(branch, s_computeLeavingRegionsInfo);

        private static LeavingRegionsInfo ComputeLeavingRegionsInfo(ControlFlowBranch branch)
        {
            // Preserve the ordering of the previous LINQ based implementation:
            // regions in pre-order (region followed by its transitive nested regions), de-duplicated by first occurrence.
            var visitedRegions = new HashSet<ControlFlowRegion>();
            var locals = ImmutableArray.CreateBuilder<ILocalSymbol>();
            var flowCaptures = ImmutableArray.CreateBuilder<CaptureId>();
            var stack = new Stack<ControlFlowRegion>();
            foreach (var leavingRegion in branch.LeavingRegions)
            {
                stack.Push(leavingRegion);
                while (stack.Count > 0)
                {
                    var region = stack.Pop();
                    if (!visitedRegions.Add(region))
                    {
                        continue;
                    }

                    locals.AddRange(region.Locals);
                    flowCaptures.AddRange(region.CaptureIds);
                    for (var i = region.NestedRegions.Length - 1; i >= 0; i--)
                    {
                        stack.Push(region.NestedRegions[i]);
                    }
                }
            }

            if (locals.Count == 0 && flowCaptures.Count == 0)
            {
                return LeavingRegionsInfo.Empty;
            }

            return new LeavingRegionsInfo(locals.ToArray(), flowCaptures.ToArray());
        }

        private static ControlFlowConditionKind GetControlFlowConditionKind(ControlFlowBranch branch)
        {
            if (branch.IsConditionalSuccessor ||
                branch.Source.ConditionKind == ControlFlowConditionKind.None)
            {
                return branch.Source.ConditionKind;
            }

            return branch.Source.ConditionKind.Negate();
        }

        private sealed class LeavingRegionsInfo
        {
            public static readonly LeavingRegionsInfo Empty = new(Array.Empty<ILocalSymbol>(), Array.Empty<CaptureId>());

            public LeavingRegionsInfo(ILocalSymbol[] locals, CaptureId[] flowCaptures)
            {
                Locals = locals;
                FlowCaptures = flowCaptures;
            }

            public ILocalSymbol[] Locals { get; }
            public CaptureId[] FlowCaptures { get; }
        }
    }
}
