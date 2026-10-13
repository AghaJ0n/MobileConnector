[CmdletBinding()]
param(
    [string]$Version = '4.8.20',
    [string]$BaselineManifestPath,
    [string[]]$ChangedComponents = @('core','runtime','scrcpy','driverbank')
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$ReleaseDir = Join-Path $Root "Release\MobileConnector-v$Version-win-x64-portable"
$OutDir = Join-Path $Root 'IncrementalOutput'
$PublicBase = "https://github.com/AghaJ0n/MobileConnector-Releases/releases/download/v$Version"
$AllowedIds = @('core','runtime','scrcpy','driverbank')

if (-not (Test-Path $ReleaseDir -PathType Container)) { throw "Release directory not found: $ReleaseDir" }
if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

foreach ($id in $ChangedComponents) {
    if ($id -notin $AllowedIds) { throw "Unknown changed component: $id" }
}
$needsBaseline = @($AllowedIds | Where-Object { $_ -notin $ChangedComponents }).Count -gt 0
$baseline = $null
if ($needsBaseline) {
    if ([string]::IsNullOrWhiteSpace($BaselineManifestPath) -or -not (Test-Path $BaselineManifestPath -PathType Leaf)) {
        throw 'A baseline manifest is required when unchanged components are reused.'
    }
    $baseline = Get-Content -LiteralPath $BaselineManifestPath -Raw | ConvertFrom-Json
    if (@($baseline.components).Count -lt 4) { throw 'Baseline manifest is incomplete.' }
}

$coreNames = @(
    'MobileConnector.exe',
    'MobileConnector.dll',
    'MobileConnector.deps.json',
    'MobileConnector.runtimeconfig.json',
    'Apply-MobileConnectorUpdate.ps1'
)

# Core-only updates deliberately do not need the unchanged scrcpy/ADB or Driver Bank
# payloads to be present locally. Those components are copied from the verified
# baseline manifest instead of being rebuilt or re-fingerprinted.
if ('core' -in $ChangedComponents) {
    foreach ($name in $coreNames) {
        if (-not (Test-Path (Join-Path $ReleaseDir $name) -PathType Leaf)) { throw "Core file missing: $name" }
    }
}
if ('scrcpy' -in $ChangedComponents -and -not (Test-Path (Join-Path $ReleaseDir 'scrcpy\scrcpy.exe') -PathType Leaf)) {
    throw 'scrcpy component is missing.'
}
if ('driverbank' -in $ChangedComponents -and -not (Test-Path (Join-Path $ReleaseDir 'DriverBank\manifest.json') -PathType Leaf)) {
    throw 'Driver Bank component is missing.'
}

function Get-Relative([string]$Base, [string]$Full) {
    # Keep this compatible with Windows PowerShell 5.1 as well as pwsh 7.
    $baseFull = [IO.Path]::GetFullPath($Base).TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
    $fullPath = [IO.Path]::GetFullPath($Full)
    if (-not $fullPath.StartsWith($baseFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is outside release directory: $fullPath"
    }
    return $fullPath.Substring($baseFull.Length).Replace('\','/')
}

function Get-ContentFingerprint([System.IO.FileInfo[]]$Files) {
    $builder = New-Object Text.StringBuilder
    foreach ($file in ($Files | Sort-Object { Get-Relative $ReleaseDir $_.FullName })) {
        $rel = Get-Relative $ReleaseDir $file.FullName
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
        [void]$builder.Append($rel).Append("`n").Append($file.Length).Append("`n").Append($hash).Append("`n")
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($builder.ToString())
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $digest = $sha.ComputeHash($bytes)
        return ([BitConverter]::ToString($digest)).Replace('-','').ToLowerInvariant()
    }
    finally { $sha.Dispose() }
}

function Copy-PackageFiles([System.IO.FileInfo[]]$Files, [string]$Stage) {
    foreach ($file in $Files) {
        $rel = (Get-Relative $ReleaseDir $file.FullName).Replace('/', [IO.Path]::DirectorySeparatorChar)
        $dest = Join-Path $Stage $rel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
    }
}

function New-ComponentPackage(
    [string]$Id,
    [System.IO.FileInfo[]]$Files,
    [string]$AssetName
) {
    if ($Files.Count -eq 0) { throw "Component '$Id' has no files." }
    $stage = Join-Path $OutDir ("stage-" + $Id)
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-PackageFiles $Files $stage

    $zip = Join-Path $OutDir $AssetName
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
    Remove-Item -Recurse -Force $stage

    $contentHash = Get-ContentFingerprint $Files
    $packageHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
    $size = (Get-Item -LiteralPath $zip).Length
    return [pscustomobject]@{
        id = $Id
        contentHash = $contentHash
        packageUrl = "$PublicBase/$AssetName"
        packageSha256 = $packageHash
        size = $size
        asset = $AssetName
        reused = $false
    }
}

function Get-ReusedComponent([string]$Id) {
    $component = @($baseline.components | Where-Object id -eq $Id)
    if ($component.Count -ne 1) { throw "Baseline component missing or duplicated: $Id" }
    $c = $component[0]
    $contentHash = ([string]$c.contentHash).ToLowerInvariant()
    $packageHash = ([string]$c.packageSha256).ToLowerInvariant()
    $packageUrl = [string]$c.packageUrl
    if ($contentHash -notmatch '^[0-9a-f]{64}$') { throw "Baseline content hash invalid: $Id" }
    if ($packageHash -notmatch '^[0-9a-f]{64}$') { throw "Baseline package hash invalid: $Id" }
    if ($packageUrl -notmatch '^https://github\.com/AghaJ0n/MobileConnector-Releases/releases/download/v[0-9]+\.[0-9]+\.[0-9]+/') {
        throw "Baseline package URL is not approved: $Id"
    }
    return [pscustomobject]@{
        id = $Id
        contentHash = $contentHash
        packageUrl = $packageUrl
        packageSha256 = $packageHash
        size = [int64]$c.size
        asset = $null
        reused = $true
    }
}

$allFiles = @(Get-ChildItem -LiteralPath $ReleaseDir -Recurse -File)
$coreFiles = @($allFiles | Where-Object { (Get-Relative $ReleaseDir $_.FullName) -in $coreNames })
$scrcpyFiles = @($allFiles | Where-Object { (Get-Relative $ReleaseDir $_.FullName).StartsWith('scrcpy/', [StringComparison]::OrdinalIgnoreCase) })
$driverFiles = @($allFiles | Where-Object { (Get-Relative $ReleaseDir $_.FullName).StartsWith('DriverBank/', [StringComparison]::OrdinalIgnoreCase) })
$ignoredRoot = @('README-FA.txt','MobileConnector.exe.sha256.txt','components.json')
$runtimeFiles = @($allFiles | Where-Object {
    $rel = Get-Relative $ReleaseDir $_.FullName
    ($rel -notin $coreNames) -and
    ($rel -notin $ignoredRoot) -and
    (-not $rel.StartsWith('scrcpy/', [StringComparison]::OrdinalIgnoreCase)) -and
    (-not $rel.StartsWith('DriverBank/', [StringComparison]::OrdinalIgnoreCase)) -and
    (-not $rel.StartsWith('.ready-', [StringComparison]::OrdinalIgnoreCase))
})

$definitions = @(
    [pscustomobject]@{ id='core';       files=$coreFiles;    asset="MobileConnector-Core-v$Version.zip" },
    [pscustomobject]@{ id='runtime';    files=$runtimeFiles; asset='MobileConnector-DotNetRuntime-win-x64.zip' },
    [pscustomobject]@{ id='scrcpy';     files=$scrcpyFiles;  asset='MobileConnector-Scrcpy-v4.1.zip' },
    [pscustomobject]@{ id='driverbank'; files=$driverFiles;  asset='MobileConnector-DriverBank-v1.6.0.zip' }
)

$components = @(
    foreach ($definition in $definitions) {
        if ($definition.id -in $ChangedComponents) {
            New-ComponentPackage $definition.id $definition.files $definition.asset
        } else {
            Get-ReusedComponent $definition.id
        }
    }
)

$manifest = [ordered]@{
    schema = 1
    version = $Version
    components = @($components | ForEach-Object {
        [ordered]@{
            id = $_.id
            contentHash = $_.contentHash
            packageUrl = $_.packageUrl
            packageSha256 = $_.packageSha256
            size = $_.size
        }
    })
}
$manifestPath = Join-Path $OutDir "MobileConnector-UpdateManifest-v$Version.json"
$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath -Encoding UTF8

$stateComponents = [ordered]@{}
foreach ($component in $components) { $stateComponents[$component.id] = $component.contentHash }
$state = [ordered]@{
    schema = 1
    version = $Version
    components = $stateComponents
}
$state | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $ReleaseDir 'components.json') -Encoding UTF8

Write-Host "Incremental packages ready for MobileConnector $Version" -ForegroundColor Green
foreach ($component in $components) {
    if ($component.reused) {
        Write-Host ("  {0,-10} REUSE        content={1}" -f $component.id, $component.contentHash.Substring(0,12))
    } else {
        Write-Host ("  {0,-10} {1,8:N1} MB  content={2}" -f $component.id, ($component.size / 1MB), $component.contentHash.Substring(0,12))
    }
}
Write-Host "Manifest: $manifestPath"