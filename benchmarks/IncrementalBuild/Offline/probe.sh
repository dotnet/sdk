#!/usr/bin/env bash
set -euo pipefail
ulimit -c 0
export DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
here=$(cd "$(dirname "$0")" && pwd)
sdk=${1:?Expected an absolute SDK version directory}
ref=${2:?Expected an absolute framework reference directory}
mode=${3:?Expected census, conflicts, fanout, verify-relink, queries, graph, resume, shapes, tiering, workspace or plans}
shift 3
runtime="$sdk/MSBuild"
refs=("$ref"/*.dll "$sdk"/Microsoft.Build{,.Framework}.dll)
name=probe
options=()
work=$(mktemp -d)
trap 'rm -f "$work/$name.dll" "$work/Base.cs" "$work/Evaluator.cs" "$work/key.snk"; rm -rf "$work/scratch"; rmdir "$work"' EXIT
case "$mode" in
    census) sources=("$here/Census.cs") ;;
    queries)
        refs+=("$sdk/Microsoft.Build.Utilities.Core.dll")
        sources=("$here/Queries.cs" "$here/QueryGraph.cs") ;;
    graph) sources=("$here/GraphSetup.cs" "$here/QueryGraph.cs") ;;
    resume)
        engine=${1:?Expected MSBuild source root}
        installed=${2:?Expected SDK-matched Evaluator.cs}
        shift 2
        path=src/Build/Evaluation/Evaluator.cs
        git -C "$engine" show "17f1463579326629a145ca2c124b9cb0febe7313:$path" > "$work/Base.cs"
        git merge-file -p "$installed" "$work/Base.cs" "$engine/$path" > "$work/Evaluator.cs"
        name=Microsoft.Build.Engine.UnitTests
        options=(-keyfile:"$engine/src/Test.snk" -nowarn:0436 -define:NET,NETCOREAPP,BUILD_ENGINE,RUNTIME_TYPE_NETCORE)
        sources=("$here/Resume.cs" "$here/QueryGraph.cs" "$work/Evaluator.cs") ;;
    verify-relink) sources=("$here/VerifyRelink.cs" "$here/DebugRelink.cs") ;;
    fanout)
        runtime="$sdk/Roslyn/bincore/csc"
        refs+=("$sdk"/Roslyn/bincore/Microsoft.CodeAnalysis{,.CSharp}.dll)
        sources=("$here/Fanout.cs" "$here/DebugRelink.cs" "$here/LookupIndex.cs")
        set -- "$ref" "$@" ;;
    tiering)
        sources=("$here/Tiering.cs")
        set -- "$sdk" "$work/scratch" "$@" ;;
    workspace|shapes)
        roslyn="$sdk/Roslyn/bincore"
        runtime="$roslyn/VBCSCompiler"
        refs+=("$roslyn"/{Microsoft.CodeAnalysis{,.CSharp},VBCSCompiler}.dll)
        # Roslyn grants this name access to its compiler driver. Public signing needs only the public key.
        name=Microsoft.CodeAnalysis.CSharp.CommandLine.UnitTests
        key=$(grep -ao 'csc, PublicKey=[0-9a-f]*' "$roslyn/Microsoft.CodeAnalysis.dll" | sed -n '1s/.*=//p' | sed 's/../\\x&/g')
        printf "$key" > "$work/key.snk"
        options=(-publicsign+ -keyfile:"$work/key.snk" -deterministic+ -nowarn:CS8002,CS0436,CS1701)
        if [ "$mode" = shapes ]; then
            sources=("$here"/{Shapes,ShapeCache,CompiledCache,DebugRelink,ShapesCheck,EdgeCases,Survey,WorkspaceCompiler,Replay,ReplayCheck}.cs)
            set -- "$sdk" "$here/../Shapes.targets" "$work/scratch" "$@"
        else
            sources=("$here/Workspace.cs" "$here/WorkspaceCompiler.cs")
            set -- "$sdk" "$here/../Capture.targets" "$work/scratch" "$@"
        fi ;;
    conflicts)
        refs+=("$sdk/Microsoft.Build.Utilities.Core.dll" "${1:?Expected task assembly}")
        sources=("$here/Conflicts.cs" "$here/../../../test/Microsoft.NET.Build.Tasks.Tests/Mocks/MockBuildEngine.cs") ;;
    plans)
        sources=("$here/TargetPlans.cs" "${1:?Expected MSBuild source root}/src/Build/Evaluation/TargetRegistrationPlan.cs")
        shift ;;
    *) echo "Expected census, conflicts, fanout, verify-relink, queries, graph, resume, shapes, tiering, workspace or plans" >&2; exit 2 ;;
esac

dotnet="$sdk/../../dotnet"
"$dotnet" "$sdk/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -nullable:enable \
    -optimize+ -out:"$work/$name.dll" "${options[@]}" "${refs[@]/#/-r:}" "${sources[@]}" >&2
export MSBUILD_EXE_PATH="$sdk/MSBuild.dll" MSBuildSDKsPath="$sdk/Sdks" MSBuildExtensionsPath="$sdk"
"$dotnet" exec --runtimeconfig "$runtime.runtimeconfig.json" --depsfile "$runtime.deps.json" \
    "$work/$name.dll" "$@"
