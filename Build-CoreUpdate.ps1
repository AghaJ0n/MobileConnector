[CmdletBinding()]
param(
    [string]$Version = '4.8.20',
    [string]$BaselineVersion = '4.8.19'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_XMLDOC_MODE = 'skip'

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Project = Join-Path $Root 'Source\MobileConnector\MobileConnector.csproj'
$ReleaseDir = Join-Path $Root "Release\MobileConnector-v$Version-win-x64-portable"
$OutDir = Join-Path $Root 'IncrementalOutput'
$BaselinePath = Join-Path $Root "IncrementalBaseline-v$BaselineVersion.json"
$BaselineUrl = "https://github.com/AghaJ0n/MobileConnector-Releases/releases/download/v$BaselineVersion/MobileConnector-UpdateManifest-v$BaselineVersion.json"
$Packager = Join-Path $Root 'Build-IncrementalPackages.ps1'

function Get-DotnetExecutable {
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($env:DOTNET_ROOT) { $candidates.Add((Join-Path $env:DOTNET_ROOT 'dotnet.exe')) }
    try {
        $command = Get-Command dotnet.exe -ErrorAction Stop
        if ($command.Source) { $candidates.Add($command.Source) }
    } catch { }
    if ($env:ProgramFiles) { $candidates.Add((Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')) }
    $pf86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
    if ($pf86) { $candidates.Add((Join-Path $pf86 'dotnet\dotnet.exe')) }

    $probe = $Root
    for ($i = 0; $i -lt 6 -and $probe; $i++) {
        $candidates.Add((Join-Path $probe 'Tools\dotnet\dotnet.exe'))
        $candidates.Add((Join-Path $probe '.dotnet\dotnet.exe'))
        $parent = Split-Path -Parent $probe
        if ($parent -eq $probe) { break }
        $probe = $parent
    }

    $seen = @{}
    foreach ($candidate in $candidates) {
        if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
        try { $full = [IO.Path]::GetFullPath($candidate) } catch { $full = $candidate }
        if ($seen[$full]) { continue }
        $seen[$full] = $true
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { continue }
        try {
            $sdks = @(& $full --list-sdks 2>$null)
            if ($LASTEXITCODE -ne 0 -or -not ($sdks | Where-Object { $_ -match '^8\.0\.' })) { continue }
            $dotnetRoot = Split-Path -Parent $full
            $env:DOTNET_ROOT = $dotnetRoot
            if (($env:PATH -split ';') -notcontains $dotnetRoot) { $env:PATH = "$dotnetRoot;$env:PATH" }
            return $full
        } catch { }
    }

    throw @'
.NET 8 SDK پیدا نشد.
برای ساخت Core Update باید .NET 8 SDK نصب باشد (فقط Runtime کافی نیست).
پس از نصب دوباره BUILD-CORE-UPDATE.cmd را اجرا کنید.
'@
}

if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'این Build باید روی Windows 10/11 یا Windows Server اجرا شود.'
}
if (-not (Test-Path -LiteralPath $Project -PathType Leaf)) { throw "Project not found: $Project" }
if (-not (Test-Path -LiteralPath $Packager -PathType Leaf)) { throw "Packager not found: $Packager" }

[xml]$projectXml = Get-Content -LiteralPath $Project -Raw
$projectVersion = [string]$projectXml.Project.PropertyGroup.Version
if ($projectVersion -ne $Version) {
    throw "Project version mismatch. Expected $Version but project contains '$projectVersion'."
}

$dotnet = Get-DotnetExecutable
Write-Host "MobileConnector $Version — Core-only update build" -ForegroundColor Cyan
Write-Host "dotnet: $dotnet"
Write-Host "Baseline: $BaselineVersion"

if (Test-Path -LiteralPath $ReleaseDir) { Remove-Item -LiteralPath $ReleaseDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $ReleaseDir | Out-Null
if (Test-Path -LiteralPath $OutDir) { Remove-Item -LiteralPath $OutDir -Recurse -Force }

# Compile exactly the Windows x64 self-contained application layout used by the
# normal release. We intentionally do NOT fetch/copy scrcpy or Driver Bank here:
# the incremental manifest reuses their already-verified 4.8.19 packages.
$restoreArgs = @(
    'restore', $Project,
    '-r', 'win-x64',
    '--ignore-failed-sources',
    '-p:NuGetAudit=false',
    '-p:RestoreIgnoreFailedSources=true',
    '-p:SelfContained=true'
)
& $dotnet @restoreArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE" }

$publishArgs = @(
    'publish', $Project,
    '-c', 'Release',
    '-r', 'win-x64',
    '--no-restore',
    '-o', $ReleaseDir,
    '--self-contained', 'true',
    '-p:PublishSingleFile=false',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-p:PublishReadyToRun=false'
)
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$coreNames = @(
    'MobileConnector.exe',
    'MobileConnector.dll',
    'MobileConnector.deps.json',
    'MobileConnector.runtimeconfig.json',
    'Apply-MobileConnectorUpdate.ps1'
)
foreach ($name in $coreNames) {
    if (-not (Test-Path -LiteralPath (Join-Path $ReleaseDir $name) -PathType Leaf)) {
        throw "Published core file is missing: $name"
    }
}

Write-Host "Downloading verified $BaselineVersion incremental manifest..."
Invoke-WebRequest -UseBasicParsing -Uri $BaselineUrl -OutFile $BaselinePath -Headers @{ 'User-Agent'='MobileConnector-CoreBuilder' }
$baseline = Get-Content -LiteralPath $BaselinePath -Raw | ConvertFrom-Json
if ([string]$baseline.version -ne $BaselineVersion -or @($baseline.components).Count -ne 4) {
    throw 'Downloaded baseline manifest is invalid.'
}

& $Packager -Version $Version -BaselineManifestPath $BaselinePath -ChangedComponents @('core')
if ($LASTEXITCODE -ne 0) { throw "Incremental packager failed with exit code $LASTEXITCODE" }

$coreZip = Join-Path $OutDir "MobileConnector-Core-v$Version.zip"
$manifestPath = Join-Path $OutDir "MobileConnector-UpdateManifest-v$Version.json"
if (-not (Test-Path -LiteralPath $coreZip -PathType Leaf)) { throw "Core ZIP not produced: $coreZip" }
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "Manifest not produced: $manifestPath" }

$current = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ([string]$current.version -ne $Version -or @($current.components).Count -ne 4) {
    throw 'Generated update manifest is invalid.'
}

$old = @{}
foreach ($component in @($baseline.components)) { $old[[string]$component.id] = $component }
$now = @{}
foreach ($component in @($current.components)) { $now[[string]$component.id] = $component }

if (-not $now.ContainsKey('core')) { throw 'Generated manifest is missing core.' }
if ([string]$now['core'].contentHash -eq [string]$old['core'].contentHash) {
    throw 'Core content did not change from the 4.8.19 baseline.'
}
if ([string]$now['core'].packageUrl -notmatch "/download/v$([regex]::Escape($Version))/") {
    throw 'Core package URL does not target the new version.'
}
foreach ($id in @('runtime','scrcpy','driverbank')) {
    if (-not $now.ContainsKey($id)) { throw "Generated manifest is missing $id." }
    foreach ($field in @('contentHash','packageUrl','packageSha256','size')) {
        if ([string]$now[$id].$field -ne [string]$old[$id].$field) {
            throw "Unexpected reused-component change: $id/$field"
        }
    }
}

$coreSha = (Get-FileHash -Algorithm SHA256 -LiteralPath $coreZip).Hash.ToLowerInvariant()
$coreShaPath = "$coreZip.sha256.txt"
$coreSha | Set-Content -LiteralPath $coreShaPath -Encoding ASCII

Write-Host ''
Write-Host 'Core-only update build completed successfully.' -ForegroundColor Green
Write-Host "Core ZIP : $coreZip"
Write-Host "Manifest : $manifestPath"
Write-Host "SHA-256  : $coreSha"
Write-Host ''
Write-Host 'این دو فایل برای انتشار آپدیت 4.8.20 کافی هستند؛ Runtime، scrcpy/ADB و Driver Bank از 4.8.19 دوباره استفاده می‌شوند.' -ForegroundColor Green
