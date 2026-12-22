#!/usr/bin/env bash
# Evaluates changed files on a Pull Request build to determine which secondary
# pipeline legs in sdk-job-matrix.yml need to run.
#
# Output variables (set via ##vso[task.setvariable ...;isOutput=true] when TF_BUILD is set):
#   - RunCrossArchAot:  Windows arm64 AOT, Linux arm64 AOT
#   - RunAot:           Windows x64 AOT, Linux x64 AOT, Mac arm64 AOT
#   - RunFullFramework: Windows x64 FullFramework
#
# Safe-by-default: on non-PR builds, manual ForceAllPrJobs=true overrides, or if
# changed files cannot be determined, all outputs default to true.

set -euo pipefail

build_reason="${BUILD_REASON:-}"
target_branch="${TARGET_BRANCH:-}"
force_all="${FORCE_ALL_PR_JOBS:-false}"

run_cross_arch_aot="false"
run_aot="false"
run_full_framework="false"

cross_arch_reason="no trigger match"
aot_reason="no trigger match"
full_framework_reason="no trigger match"

emit_outputs() {
  echo "Decision summary:"
  echo "  RunCrossArchAot=${run_cross_arch_aot} (${cross_arch_reason})"
  echo "  RunAot=${run_aot} (${aot_reason})"
  echo "  RunFullFramework=${run_full_framework} (${full_framework_reason})"

  if [ -n "${TF_BUILD:-}" ]; then
    echo "##vso[task.setvariable variable=RunCrossArchAot;isOutput=true]${run_cross_arch_aot}"
    echo "##vso[task.setvariable variable=RunAot;isOutput=true]${run_aot}"
    echo "##vso[task.setvariable variable=RunFullFramework;isOutput=true]${run_full_framework}"
  fi
}

enable_all() {
  local reason="$1"
  run_cross_arch_aot="true"
  run_aot="true"
  run_full_framework="true"
  cross_arch_reason="$reason"
  aot_reason="$reason"
  full_framework_reason="$reason"
  emit_outputs
  exit 0
}

echo "Build reason: ${build_reason:-"(none)"}"
echo "Target branch: ${target_branch:-"(none)"}"
echo "ForceAllPrJobs: ${force_all}"

if [ "${build_reason}" != "PullRequest" ]; then
  enable_all "non-PR build (${build_reason:-unknown})"
fi

if [ "${force_all,,}" = "true" ]; then
  enable_all "ForceAllPrJobs=true override"
fi

changed_files=""
if git rev-parse --verify HEAD^2 >/dev/null 2>&1; then
  # On GitHub PR builds, Azure Pipelines checks out refs/pull/<N>/merge where
  # HEAD^1 is the target branch tip and HEAD is the merged tree.
  echo "Diff source: merge commit HEAD^1..HEAD"
  changed_files="$(git diff --name-only --no-renames HEAD^1 HEAD || true)"
elif [ -n "${target_branch}" ]; then
  normalized_branch="${target_branch#refs/heads/}"
  if ! git rev-parse --verify "origin/${normalized_branch}" >/dev/null 2>&1; then
    git fetch --no-tags --depth=50 origin "${normalized_branch}:refs/remotes/origin/${normalized_branch}" >/dev/null 2>&1 || true
  fi
  if git rev-parse --verify "origin/${normalized_branch}" >/dev/null 2>&1; then
    echo "Diff source: origin/${normalized_branch}...HEAD"
    changed_files="$(git diff --name-only --no-renames "origin/${normalized_branch}...HEAD" || true)"
  fi
fi

if [ -z "${changed_files}" ]; then
  enable_all "could not determine changed files (safe fallback)"
fi

file_count="$(printf '%s\n' "${changed_files}" | wc -l | tr -d ' ')"
echo "Changed files (${file_count}):"
printf '%s\n' "${changed_files}" | head -n 50 | sed 's/^/  /'
if [ "${file_count}" -gt 50 ]; then
  echo "  ... ($((file_count - 50)) more)"
fi

while IFS= read -r file; do
  [ -z "${file}" ] && continue

  # Global triggers: dependency flows, root build config, and layout/redist changes.
  case "${file}" in
    eng/Version.Details.xml|\
    eng/Version.Details.props|\
    eng/Versions.props|\
    eng/ManualVersions.props|\
    global.json|\
    Directory.Build.props|\
    Directory.Build.targets|\
    Directory.Packages.props|\
    sdk.slnx|\
    NuGet.config|\
    src/Layout/*)
      enable_all "global trigger '${file}'"
      ;;
  esac

  # Shared test-framework / Helix harness triggers affect test legs (AOT + FullFramework),
  # but not build-only cross-arch legs (runTests: false).
  case "${file}" in
    test/Microsoft.NET.TestFramework/*|\
    test/Microsoft.NET.TestFramework.MSTest/*|\
    test/UnitTests.proj|\
    test/Directory.Build.props|\
    test/Directory.Build.targets|\
    test/test-runner/*)
      if [ "${run_aot}" != "true" ]; then
        run_aot="true"
        aot_reason="test framework trigger '${file}'"
      fi
      if [ "${run_full_framework}" != "true" ]; then
        run_full_framework="true"
        full_framework_reason="test framework trigger '${file}'"
      fi
      ;;
  esac

  # Cross-arch NativeAOT triggers (Windows arm64 AOT, Linux arm64 AOT).
  # Also enables RunAot so all five /aot-size platform artifacts stay available together.
  if [ "${run_cross_arch_aot}" != "true" ]; then
    case "${file}" in
      src/Cli/dotnet-aot/*|\
      src/Cli/dn/*|\
      eng/common/native/*|\
      eng/restore-toolset.ps1|\
      eng/restore-toolset.sh)
        run_cross_arch_aot="true"
        cross_arch_reason="matched '${file}'"
        if [ "${run_aot}" != "true" ]; then
          run_aot="true"
          aot_reason="matched '${file}'"
        fi
        ;;
    esac
  fi

  # AOT test legs (Windows/Linux/Mac AOT: Blazor WebAssembly AoT tests + NativeAOT size artifacts).
  if [ "${run_aot}" != "true" ]; then
    case "${file}" in
      src/BlazorWasmSdk/*|\
      src/WasmSdk/*|\
      src/StaticWebAssetsSdk/*|\
      src/RazorSdk/*|\
      src/Cli/dotnet-aot/*|\
      src/Cli/dn/*|\
      eng/common/native/*|\
      test/Microsoft.NET.Sdk.BlazorWebAssembly.AoT.Tests/*|\
      test/Microsoft.NET.Sdk.BlazorWebAssembly.Tests/*|\
      test/TestAssets/TestProjects/Blazor*|\
      test/dotnet-aot.Tests/*)
        run_aot="true"
        aot_reason="matched '${file}'"
        ;;
    esac
  fi

  # FullFramework leg (Windows x64 FullFramework: net472 tasks/resolvers + desktop MSBuild tests).
  if [ "${run_full_framework}" != "true" ]; then
    case "${file}" in
      src/Tasks/*|\
      src/Resolvers/*|\
      src/Compatibility/*|\
      src/BlazorWasmSdk/*|\
      src/StaticWebAssetsSdk/*|\
      src/WasmSdk/*|\
      src/WebSdk/*|\
      src/RazorSdk/*|\
      src/Microsoft.DotNet.TemplateLocator/*|\
      src/Microsoft.Win32.Msi/*|\
      src/Microsoft.Net.Sdk.Compilers.Toolset/*|\
      src/Workloads/*|\
      src/TemplateEngine/*|\
      src/Common/*|\
      src/Cli/Microsoft.DotNet.Cli.CoreUtils/*|\
      src/Cli/Microsoft.DotNet.Cli.Utils/*|\
      src/Cli/Microsoft.DotNet.InternalAbstractions/*|\
      src/Dotnet.Watch/HotReloadClient/*|\
      build/SetupHelixEnvironment.cmd|\
      eng/restore-toolset.ps1|\
      eng/print-full-msbuild-path.ps1|\
      eng/enable-preview-sdks.ps1|\
      test/Compatibility/*|\
      test/Microsoft.DotNet.MSBuildSdkResolver.Tests/*|\
      test/Microsoft.DotNet.TemplateLocator.Tests/*|\
      test/Microsoft.NET.Sdk.Publish.Tasks.Tests/*|\
      test/Microsoft.NET.Sdk.WorkloadManifestReader.Tests/*|\
      test/Microsoft.Win32.Msi.Tests/*|\
      test/Msbuild.Tests.Utilities/*|\
      test/msbuild.Integration.Tests/*|\
      test/Microsoft.NET.Build.Tests/*|\
      test/Microsoft.NET.Build.Tasks.Tests/*|\
      test/Microsoft.NET.Build.Extensions.Tasks.Tests/*|\
      test/Microsoft.NET.Publish.Tests/*|\
      test/Microsoft.NET.Pack.Tests/*|\
      test/Microsoft.NET.Clean.Tests/*|\
      test/Microsoft.NET.Rebuild.Tests/*|\
      test/Microsoft.NET.Restore.Tests/*|\
      test/Microsoft.NET.Sdk.Web.Tests/*|\
      test/Microsoft.NET.Sdk.Razor.Tests/*|\
      test/Microsoft.NET.Sdk.Razor.Tool.Tests/*|\
      test/Microsoft.NET.Sdk.StaticWebAssets.Tests/*|\
      test/Microsoft.NET.Sdk.BlazorWebAssembly.Tests/*)
        run_full_framework="true"
        full_framework_reason="matched '${file}'"
        ;;
    esac
  fi

  if [ "${run_cross_arch_aot}" = "true" ] && [ "${run_aot}" = "true" ] && [ "${run_full_framework}" = "true" ]; then
    break
  fi
done <<< "${changed_files}"

emit_outputs
