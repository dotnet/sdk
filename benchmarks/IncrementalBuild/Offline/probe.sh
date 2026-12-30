#!/usr/bin/env bash
set -euo pipefail
ulimit -c 0
export DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
here=$(cd "$(dirname "$0")" && pwd)
sdk=${1:?Expected an absolute SDK version directory}
ref=${2:?Expected an absolute framework reference directory}
mode=${3:?Expected census, conflicts or plans}
shift 3
refs=("$ref"/*.dll "$sdk"/Microsoft.Build{,.Framework}.dll)
case "$mode" in
    census) sources=("$here/Census.cs") ;;
    conflicts)
        refs+=("$sdk/Microsoft.Build.Utilities.Core.dll" "${1:?Expected task assembly}")
        sources=("$here/Conflicts.cs" "$here/../../../test/Microsoft.NET.Build.Tasks.Tests/Mocks/MockBuildEngine.cs") ;;
    plans)
        sources=("$here/TargetPlans.cs" "${1:?Expected MSBuild source root}/src/Build/Evaluation/TargetRegistrationPlan.cs")
        shift ;;
    *) echo "Expected census, conflicts or plans" >&2; exit 2 ;;
esac

dotnet="$sdk/../../dotnet"
work=$(mktemp -d)
trap 'rm -f "$work/probe.dll"; rmdir "$work"' EXIT
"$dotnet" "$sdk/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -nullable:enable \
    -optimize+ -out:"$work/probe.dll" "${refs[@]/#/-r:}" "${sources[@]}"
export MSBUILD_EXE_PATH="$sdk/MSBuild.dll" MSBuildSDKsPath="$sdk/Sdks" MSBuildExtensionsPath="$sdk"
"$dotnet" exec --runtimeconfig "$sdk/MSBuild.runtimeconfig.json" --depsfile "$sdk/MSBuild.deps.json" \
    "$work/probe.dll" "$@"
