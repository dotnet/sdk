<#
.SYNOPSIS
    Lists the dotnet/sdk release branches that are in active servicing.

.DESCRIPTION
    Reads the inter-branch merge chain from github-merge-flow.jsonc on main and drops
    branches whose .NET channel is end of life according to the official release metadata.
    Warns when the merge chain and the latest shipped SDK feature bands disagree.

.PARAMETER Exclude
    Branches to omit from the output, such as the source PR's base branch.

.PARAMETER AsJson
    Emit JSON instead of objects.
#>
[CmdletBinding()]
param(
    [string[]] $Exclude = @(),
    [switch] $AsJson
)

$ErrorActionPreference = 'Stop'

# pwsh -File passes "a,b" as a single string.
$Exclude = @($Exclude | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

$mergeFlowUrl = 'https://raw.githubusercontent.com/dotnet/sdk/main/github-merge-flow.jsonc'
$metadataRoot = 'https://builds.dotnet.microsoft.com/dotnet/release-metadata'

$mergeFlow = (Invoke-WebRequest -Uri $mergeFlowUrl -UseBasicParsing).Content | ConvertFrom-Json
$edges = @{}
foreach ($property in $mergeFlow.'merge-flow-configurations'.PSObject.Properties) {
    $edges[$property.Name] = $property.Value.MergeToBranch
}

$targets = [System.Collections.Generic.HashSet[string]]::new([string[]]$edges.Values)
$starts = @($edges.Keys | Where-Object { -not $targets.Contains($_) })
if ($starts.Count -ne 1) {
    throw "Expected one start of the merge chain in github-merge-flow.jsonc, found: $($starts -join ', ')"
}

$chain = [System.Collections.Generic.List[string]]::new()
$branch = $starts[0]
while ($branch) {
    if ($chain.Contains($branch)) { throw "Merge chain has a cycle at $branch." }
    $chain.Add($branch)
    $branch = $edges[$branch]
}

$index = Invoke-RestMethod -Uri "$metadataRoot/releases-index.json"
$phases = @{}
foreach ($release in $index.'releases-index') {
    $phases[$release.'channel-version'] = $release.'support-phase'
}

$shippedBands = @{}
function Get-ShippedBands([string] $channel) {
    if (-not $shippedBands.ContainsKey($channel)) {
        $latest = (Invoke-RestMethod -Uri "$metadataRoot/$channel/releases.json").releases[0]
        $shippedBands[$channel] = @($latest.sdks | ForEach-Object {
            if ($_.version -match '^\d+\.\d+\.(\d)\d\d') { "$($Matches[1])xx" }
        } | Sort-Object -Unique)
    }
    return $shippedBands[$channel]
}

$result = foreach ($name in $chain) {
    if ($name -notmatch '^release/(?<channel>\d+\.\d+)\.(?<band>\dxx)$') { continue }
    $channel = $Matches.channel
    $band = $Matches.band
    $phase = $phases[$channel]
    if (-not $phase -or $phase -eq 'eol') { continue }
    if ($Exclude -contains $name) { continue }

    [pscustomobject]@{
        Branch       = $name
        Channel      = $channel
        SupportPhase = $phase
        BandShipped  = (Get-ShippedBands $channel) -contains $band
    }
}

foreach ($channel in $shippedBands.Keys) {
    foreach ($band in $shippedBands[$channel]) {
        $expected = "release/$channel.$band"
        if (-not $chain.Contains($expected)) {
            Write-Warning "$expected shipped in the latest $channel release but is not in github-merge-flow.jsonc."
        }
    }
}

if ($AsJson) {
    ConvertTo-Json -InputObject @($result)
}
else {
    $result
}
