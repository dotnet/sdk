#!/usr/bin/env bash

# Shared dotnetup acquisition helpers (architecture detection, cache freshness, download).
. "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/dotnetup-shared.sh"

function InitializeCustomSDKToolset {
  if [[ "$restore" != true ]]; then
    return
  fi

  # The following frameworks and tools are used only for testing.
  # Do not attempt to install them when building in the VMR.
  if [[ $from_vmr == true ]]; then
    return
  fi

  DISTRO=
  MAJOR_VERSION=
  if [ -e /etc/os-release ]; then
      . /etc/os-release
      DISTRO="$ID"
      MAJOR_VERSION="${VERSION_ID:+${VERSION_ID%%.*}}"
  fi

  InitializeDotNetCli true

  # Redirect dotnetup data directory under artifacts so build scripts
  # don't read/write the user's home-folder manifest.
  export DOTNET_DOTNETUP_DATA_DIR="$artifacts_dir/.dotnetup"

  # The following shared frameworks are only needed for testing.
  # Set DOTNET_INSTALL_TEST_RUNTIMES=false to skip (e.g. cross-build containers with limited disk).
  if [[ "${DOTNET_INSTALL_TEST_RUNTIMES:-true}" != "false" ]]; then
    local runtime_specs_text
    runtime_specs_text=$(GetTestRuntimeSpecs) || return 1
    local runtime_specs=()
    local runtime_spec
    while IFS= read -r runtime_spec; do
      runtime_specs+=("$runtime_spec")
    done <<< "$runtime_specs_text"

    local native_arch
    native_arch=$(GetNativeMachineArchitecture)
    if [[ -n "${TARGET_ARCHITECTURE:-}" && "$TARGET_ARCHITECTURE" != "$native_arch" ]]; then
      # Cross-build (e.g. an x64 host producing an arm64 test payload). The host cannot execute
      # target-architecture runtimes, so installing them into the host .dotnet would break host
      # tools that must load a shared framework there (e.g. the NuGet credential provider, whose
      # libhostpolicy load fails on an architecture mismatch). Instead, download the
      # target-architecture test runtimes into a sidecar folder under artifacts. The matching
      # OverlayCrossArchTestRuntimes target in src/Layout/redist/targets/OverlaySdkOnLKG.targets
      # copies these into the test host that ships to Helix, where they run on target-architecture
      # hardware. The host .dotnet keeps only host-architecture runtimes; host tools roll forward
      # to the host SDK runtime.
      local sidecar_dir="$artifacts_dir/test-runtimes/$TARGET_ARCHITECTURE"
      echo "Cross-build detected (host '$native_arch', target '$TARGET_ARCHITECTURE'). Installing target-architecture test runtimes into sidecar '$sidecar_dir' for the Helix test payload."
      mkdir -p "$sidecar_dir"
      InstallDotNetSharedFrameworks "$sidecar_dir" "$TARGET_ARCHITECTURE" "${runtime_specs[@]}"
    else
      InstallDotNetSharedFrameworks "$DOTNET_INSTALL_DIR" "" "${runtime_specs[@]}"
    fi
  fi

  CreateBuildEnvScript
}

function GetTestRuntimeSpecs {
  local runtime_specs=("6.0" "aspnetcore@6.0.36" "7.0" "8.0" "9.0" "10.0")
  local net110_version
  net110_version=$(ReadVersionProperty "Net110PackageVersion" "ManualVersions.props")
  if [[ -z "$net110_version" ]]; then
    echo "Missing Net110PackageVersion in eng/ManualVersions.props." >&2
    return 1
  fi
  # Generated test apps still target net11 even after the current runtime packs move to net12.
  runtime_specs+=("$net110_version" "aspnetcore@$net110_version")

  local net110_workload_patch
  net110_workload_patch=$(ReadVersionProperty "VersionFeature110ForWorkloads" "Versions.props")
  if [[ "$net110_workload_patch" == '$(VersionFeature110)' ]]; then
    net110_workload_patch=$(ReadVersionProperty "VersionFeature110" "Versions.props")
  fi
  if [[ -z "$net110_workload_patch" ]]; then
    echo "Missing VersionFeature110ForWorkloads in eng/Versions.props." >&2
    return 1
  fi
  # Workload devservers can require a newer net11 runtime than the app targeting packs.
  local net110_workload_version="11.0.$net110_workload_patch"
  if [[ "$net110_workload_version" != "$net110_version" ]]; then
    runtime_specs+=("$net110_workload_version" "aspnetcore@$net110_workload_version")
  fi

  # Also install the exact current toolset runtimes from Version.Details.props.
  local runtime_version
  runtime_version=$(ReadVersionProperty "MicrosoftNETCoreAppRefPackageVersion")
  local aspnetcore_version
  aspnetcore_version=$(ReadVersionProperty "MicrosoftAspNetCoreAppRefPackageVersion")
  if [[ -n "$runtime_version" ]]; then
    runtime_specs+=("$runtime_version")
  fi
  if [[ -n "$aspnetcore_version" ]]; then
    runtime_specs+=("aspnetcore@$aspnetcore_version")
  fi
  printf '%s\n' "${runtime_specs[@]}"
}

function ReadVersionProperty {
  local property_name=$1
  local file_name=${2:-Version.Details.props}
  sed -n "s:.*<$property_name>\([^<]*\)</$property_name>.*:\1:p" "$repo_root/eng/$file_name" | head -n 1
}

function GetRuntimeInstallVersion {
  local component=$1
  local version=$2
  local product_version build_version_property
  case "$component" in
    dotnet)
      product_version=$(ReadVersionProperty "MicrosoftNETCoreAppRefPackageVersion")
      build_version_property="MicrosoftNETCorePlatformsPackageVersion"
      ;;
    aspnetcore)
      product_version=$(ReadVersionProperty "MicrosoftAspNetCoreAppRefPackageVersion")
      build_version_property="MicrosoftAspNetCoreAppRefInternalPackageVersion"
      ;;
    *) echo "$version"; return ;;
  esac

  if [[ "$version" != "$product_version" ]]; then
    echo "$version"
    return
  fi

  local build_version
  build_version=$(ReadVersionProperty "$build_version_property")
  if [[ -z "$build_version" ]]; then
    echo "Missing runtime build version property '$build_version_property' in eng/Version.Details.props." >&2
    return 1
  fi
  echo "$build_version"
}

# Maps a dotnetup component (aspnetcore/windowsdesktop/dotnet) to the name of
# its shared-framework folder under <dotnet root>/shared.
function GetSharedFrameworkName {
  local component=$1
  case "$component" in
    aspnetcore) echo "Microsoft.AspNetCore.App" ;;
    windowsdesktop) echo "Microsoft.WindowsDesktop.App" ;;
    *) echo "Microsoft.NETCore.App" ;;
  esac
}

# Returns the shared-framework directory for a component
# (e.g. <dotnet root>/shared/Microsoft.AspNetCore.App).
function GetSharedFrameworkPath {
  local dotnet_root=$1
  local component=$2
  echo "$dotnet_root/shared/$(GetSharedFrameworkName "$component")"
}

# Returns success (0) if a shared framework matching $version (a major.minor
# channel such as 6.0 or an exact version) is already present for $component.
# Stabilized product folders also require a matching stamp when a build is specified.
function IsSharedFrameworkInstalled {
  local dotnet_root=$1
  local component=$2
  local version=$3
  local build_version=${4:-}
  local fx_root
  fx_root="$(GetSharedFrameworkPath "$dotnet_root" "$component")"

  # Only a major.minor channel (e.g. 6.0) should match any patch via a glob. An
  # exact version must match an exact folder so that, for example, 8.0.1 does not
  # spuriously match an installed 8.0.10.
  if [[ "$version" =~ ^[0-9]+\.[0-9]+$ ]]; then
    compgen -G "$fx_root/$version*" > /dev/null 2>&1
    return $?
  fi

  local framework_path="$fx_root/$version"
  [[ -d "$framework_path" ]] || return 1
  if [[ -n "$build_version" && "$build_version" != "$version" ]]; then
    local build_version_file="$framework_path/.sdk-runtime-build-version"
    [[ -f "$build_version_file" ]] && [[ "$(cat "$build_version_file")" == "$build_version" ]]
    return $?
  fi
  return 0
}

# Installs additional shared frameworks for testing purposes.
function InstallDotNetSharedFrameworks {
  local dotnet_root=$1
  local arch=$2
  shift 2
  local specs_to_install=()

  for spec in "$@"; do
    # Accept either a dotnet runtime version/channel or a component@version spec
    # such as aspnetcore@11.0.0-preview.6. Treat major.minor channels as present
    # if any matching patch (e.g. 6.0.36) exists.
    local component="dotnet"
    local version="$spec"
    if [[ "$spec" == *@* ]]; then
      component="${spec%@*}"
      version="${spec#*@}"
    fi

    local runtime_install_version
    runtime_install_version=$(GetRuntimeInstallVersion "$component" "$version") || return 1
    if ! IsSharedFrameworkInstalled "$dotnet_root" "$component" "$version" "$runtime_install_version"; then
      specs_to_install+=("$spec")
    fi
  done

  if [[ ${#specs_to_install[@]} -eq 0 ]]; then
    return
  fi

  # dotnetup installs runtimes for its own process architecture and has no
  # architecture override (InstallerUtilities.GetDefaultInstallArchitecture uses
  # RuntimeInformation.ProcessArchitecture). On a cross-build (e.g. an x64 host
  # producing an arm64 test payload), dotnetup would silently install the host
  # architecture, so the test runtimes would not match the target Helix queue.
  # When a specific architecture is requested, use the dotnet-install script
  # directly since it honors --architecture.
  if [[ -n "$arch" ]]; then
    InstallDotNetSharedFrameworksWithInstallScript "$dotnet_root" "$arch" "${specs_to_install[@]}"
    return
  fi

  local dotnetup_specs=()
  for spec in "${specs_to_install[@]}"; do
    local component="dotnet"
    local version="$spec"
    if [[ "$spec" == *@* ]]; then
      component="${spec%@*}"
      version="${spec#*@}"
    fi
    local runtime_install_version
    runtime_install_version=$(GetRuntimeInstallVersion "$component" "$version") || return 1
    if [[ "$runtime_install_version" != "$version" ]]; then
      # Stabilized runtimes live under build-stamped directories before the GA release is published.
      # Explicit native architecture avoids installing x64 runtimes under Rosetta.
      InstallDotNetSharedFrameworksWithInstallScript "$dotnet_root" "$(GetNativeMachineArchitecture)" "$spec" || return $?
    else
      dotnetup_specs+=("$spec")
    fi
  done
  specs_to_install=("${dotnetup_specs[@]}")
  if [[ ${#specs_to_install[@]} -eq 0 ]]; then
    return
  fi

  local script_dir
  script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
  local dotnetup_dir="$script_dir/dotnetup"
  local dotnetup_exe="$dotnetup_dir/dotnetup"

  if ! ShouldUseCachedDotnetup "$dotnetup_exe"; then
    if ! AcquireDotnetup "$dotnetup_dir"; then
      Write-PipelineTelemetryError -category 'InitializeToolset' "Failed to acquire dotnetup; falling back to dotnet install script."
      InstallDotNetSharedFrameworksWithInstallScript "$dotnet_root" "$arch" "${specs_to_install[@]}"
      return
    fi
  fi

  RunWithoutErrexit "$dotnetup_exe" runtime install "${specs_to_install[@]}" --install-path "$dotnet_root" --set-default-install false --untracked --interactive false
  local lastexitcode=$_RunWithoutErrexit

  if [[ $lastexitcode != 0 ]]; then
    Write-PipelineTelemetryError -category 'InitializeToolset' "Failed to install shared frameworks (${specs_to_install[*]}) to '$dotnet_root' using dotnetup (exit code '$lastexitcode'); falling back to dotnet install script."
    InstallDotNetSharedFrameworksWithInstallScript "$dotnet_root" "$arch" "${specs_to_install[@]}"
  fi
}

function InstallDotNetSharedFrameworksWithInstallScript {
  local dotnet_root=$1
  local arch=$2
  shift 2

  GetDotNetInstallScript "$dotnet_root"
  local install_script=$_GetDotNetInstallScript

  for spec in "$@"; do
    local component="dotnet"
    local version="$spec"
    if [[ "$spec" == *@* ]]; then
      component="${spec%@*}"
      version="${spec#*@}"
    fi
    # Map dotnetup channel (e.g. "9.0") to the specific version the install
    # script's --version parameter expects (e.g. "9.0.0").
    local runtime_install_version
    runtime_install_version=$(GetRuntimeInstallVersion "$component" "$version") || return 1
    local install_version="$runtime_install_version"
    if [[ "$install_version" =~ ^[0-9]+\.[0-9]+$ ]]; then
      install_version="$install_version.0"
    fi

    local install_args=(--version "$install_version" --install-dir "$dotnet_root" --runtime "$component" --skip-non-versioned-files)
    if [[ "$runtime_install_version" != "$version" ]]; then
      # The installer resolves the stabilized filename using this build's productVersion.txt.
      install_args+=(--azure-feed "https://ci.dot.net/public")

      # Installers skip existing versioned directories, even if they contain an older build.
      local framework_path
      framework_path="$(GetSharedFrameworkPath "$dotnet_root" "$component")/$version"
      rm -rf -- "$framework_path" || return $?
      if [[ "$component" == "dotnet" ]]; then
        rm -rf -- "$dotnet_root/host/fxr/$version" || return $?
      fi
    fi
    if [[ -n "$arch" ]]; then
      install_args+=(--architecture "$arch")
    fi

    # Disable errexit around the install-script call so the exit-code and filesystem checks below always run.
    RunWithoutErrexit bash "$install_script" "${install_args[@]}"
    local lastexitcode=$_RunWithoutErrexit

    # Ensure the download was actually successful to some degree.
    local framework_installed=false
    if IsSharedFrameworkInstalled "$dotnet_root" "$component" "$version"; then
      framework_installed=true
    fi

    # Promote a false success (exit 0 but nothing on disk) to a real failure.
    if [[ $lastexitcode == 0 && "$framework_installed" != true ]]; then
      lastexitcode=1
    fi

    if [[ $lastexitcode != 0 ]]; then
      local architecture_message=""
      if [[ -n "$arch" ]]; then
        architecture_message=" for architecture '$arch'"
      fi
      echo "Failed to install shared framework spec '$spec' to '$dotnet_root' using dotnet install script${architecture_message} (exit code '$lastexitcode', installed '$framework_installed')."
      ExitWithExitCode $lastexitcode
    fi
    if [[ "$runtime_install_version" != "$version" ]]; then
      printf '%s' "$runtime_install_version" > "$framework_path/.sdk-runtime-build-version" || return $?
    fi
  done
}

function CreateBuildEnvScript {
  mkdir -p $artifacts_dir
  scriptPath="$artifacts_dir/sdk-build-env.sh"
  scriptContents="
#!/usr/bin/env bash

export DOTNET_ROOT=$DOTNET_INSTALL_DIR
export DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR=$DOTNET_INSTALL_DIR

export PATH=$DOTNET_INSTALL_DIR:\$PATH
export NUGET_PACKAGES=$NUGET_PACKAGES
export DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0
"

  echo "$scriptContents" > ${scriptPath}
  chmod +x ${scriptPath}
}

# ReadVersionFromJson [json key]
function ReadGlobalVersion {
  local key=$1

  if command -v jq &> /dev/null; then
    _ReadGlobalVersion="$(jq -r ".[] | select(has(\"$key\")) | .\"$key\"" "$global_json_file")"
  elif [[ "$(cat "$global_json_file")" =~ \"$key\"[[:space:]\:]*\"([^\"]+) ]]; then
    _ReadGlobalVersion=${BASH_REMATCH[1]}
  fi

  if [[ -z "$_ReadGlobalVersion" ]]; then
    Write-PipelineTelemetryError -category 'Build' "Error: Cannot find \"$key\" in $global_json_file"
    ExitWithExitCode 1
  fi
}

function CleanOutStage0ToolsetsAndRuntimes {
  if [[ "$restore" != true ]]; then
    return
  fi

  ReadGlobalVersion "dotnet"
  local dotnetSdkVersion=$_ReadGlobalVersion
  local dotnetRoot=$DOTNET_INSTALL_DIR
  local versionPath="$dotnetRoot/.version"
  local majorVersion="${dotnetSdkVersion%%.*}"
  local aspnetRuntimePath="$(GetSharedFrameworkPath "$dotnetRoot" aspnetcore)/$majorVersion.*"
  local coreRuntimePath="$(GetSharedFrameworkPath "$dotnetRoot" dotnet)/$majorVersion.*"
  local wdRuntimePath="$(GetSharedFrameworkPath "$dotnetRoot" windowsdesktop)/$majorVersion.*"
  local sdkPath="$dotnetRoot/sdk/*"

  if [ -f "$versionPath" ]; then
    local lastInstalledSDK=$(cat $versionPath)
    if [[ "$lastInstalledSDK" != "$dotnetSdkVersion" ]]; then
      echo $dotnetSdkVersion > $versionPath
      rm -rf $aspnetRuntimePath
      rm -rf $coreRuntimePath
      rm -rf $wdRuntimePath
      rm -rf $sdkPath
      rm -rf "$dotnetRoot/packs"
      rm -rf "$dotnetRoot/sdk-manifests"
      rm -rf "$dotnetRoot/templates"
      Write-PipelineTelemetryError -category 'Build' "Found old version of SDK, cleaning out folder. Please run build.sh again"
      ExitWithExitCode 1
    fi
  else
    echo $dotnetSdkVersion > $versionPath
  fi
}

InitializeCustomSDKToolset

CleanOutStage0ToolsetsAndRuntimes
