[CmdletBinding()]
param(
    [string]$Version = '4.8.12'
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$ReleaseDir = Join-Path $Root "Release\MobileConnector-v$Version-win-x64-portable"
$OutDir = Join-Path $Root 'IncrementalOutput'
$PublicBase = "https://github.com/AghaJ0n/MobileConnector-Releases/releases/download/v$Version"

if (-not (Test-Path $ReleaseDir -PathType Container)) { throw "Release directory not found: $ReleaseDir" }
if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$coreNames = @(
    'MobileConnector.exe',
    'MobileConnector.dll',
    'MobileConnector.deps.json',
    'MobileConnector.runtimeconfig.json',
    'Apply-MobileConnectorUpdate.ps1'
)
foreach ($name in $coreNames) {
    if (-not (Test-Path (Join-Path $ReleaseDir $name) -PathType Leaf)) { throw "Core file missing: $name" }
}
if (-not (Test-Path (Join-Path $ReleaseDir 'scrcpy\scrcpy.exe') -PathType Leaf)) { throw 'scrcpy component is missing.' }
if (-not (Test-Path (Join-Path $ReleaseDir 'DriverBank\manifest.json') -PathType Leaf)) { throw 'Driver Bank component is missing.' }

function Get-Relative([string]$Base, [string]$Full) {
    return [IO.Path]::GetRelativePath([IO.Path]::GetFullPath($Base), [IO.Path]::GetFullPath($Full)).Replace('\','/')
}

function Get-ContentFingerprint([System.IO.FileInfo[]]$Files) {
    $builder = [Text.StringBuilder]::new()
    foreach ($file in ($Files | Sort-Object { Get-Relative $ReleaseDir $_.FullName })) {
        $rel = Get-Relative $ReleaseDir $file.FullName
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
        [void]$builder.Append($rel).Append("`n").Append($file.Length).Append("`n").Append($hash).Append("`n")
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($builder.ToString())
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [Convert]::ToHexString($sha.ComputeHash($bytes)).ToLowerInvariant() }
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

$components = @(
    New-ComponentPackage 'core' $coreFiles "MobileConnector-Core-v$Version.zip"
    New-ComponentPackage 'runtime' $runtimeFiles 'MobileConnector-DotNetRuntime-win-x64.zip'
    New-ComponentPackage 'scrcpy' $scrcpyFiles 'MobileConnector-Scrcpy-v4.1.zip'
    New-ComponentPackage 'driverbank' $driverFiles 'MobileConnector-DriverBank-v1.6.0.zip'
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
    Write-Host ("  {0,-10} {1,8:N1} MB  content={2}" -f $component.id, ($component.size / 1MB), $component.contentHash.Substring(0,12))
}
Write-Host "Manifest: $manifestPath"