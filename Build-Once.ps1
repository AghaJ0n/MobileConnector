[CmdletBinding()]
param(
    [switch]$SelfContained,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_XMLDOC_MODE = 'skip'

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Project = Join-Path $Root 'Source\MobileConnector\MobileConnector.csproj'
$Assets = Join-Path $Root 'Source\MobileConnector\Assets\scrcpy'
$BuildRoot = Join-Path $Root '.first-run'
$DownloadDir = Join-Path $BuildRoot 'downloads'
$Out = if ([string]::IsNullOrWhiteSpace($OutputDirectory)) { Join-Path $Root 'App' } else { [IO.Path]::GetFullPath($OutputDirectory) }
$AppVersion = '4.8.12'
$ScrcpyVersion = '4.1'
$ScrcpyUrl = 'https://github.com/Genymobile/scrcpy/releases/download/v4.1/scrcpy-win64-v4.1.zip'
$ScrcpySha256 = '5b12172b3264b2889f4583ee64752ce832e29bc8b1089dca81093459697165db'

function Get-DotnetExecutable {
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($env:DOTNET_ROOT) { $candidates.Add((Join-Path $env:DOTNET_ROOT 'dotnet.exe')) }
    try {
        $p = Get-Command dotnet.exe -ErrorAction Stop
        if ($p.Source) { $candidates.Add($p.Source) }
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
        if ($seen[$full]) { continue }; $seen[$full] = $true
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
    throw '.NET 8 SDK پیدا نشد. .NET 8 SDK را نصب کنید یا یک SDK پرتابل را در پوشه Tools\dotnet کنار پروژه قرار دهید.'
}

function Test-ScrcpyRuntime([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return $false }
    foreach ($f in @('adb.exe','scrcpy.exe','scrcpy-server','AdbWinApi.dll','AdbWinUsbApi.dll','libusb-1.0.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Path $f) -PathType Leaf)) { return $false }
    }
    foreach ($p in @('SDL*.dll','avcodec-*.dll','avformat-*.dll','avutil-*.dll','swresample-*.dll')) {
        if (-not (Get-ChildItem -LiteralPath $Path -Filter $p -File -ErrorAction SilentlyContinue | Select-Object -First 1)) { return $false }
    }
    return $true
}

function Ensure-ScrcpyRuntime {
    if (Test-ScrcpyRuntime $Assets) { return }
    New-Item -ItemType Directory -Force -Path $DownloadDir | Out-Null
    $zip = Join-Path $DownloadDir "scrcpy-win64-v$ScrcpyVersion.zip"
    $good = $false
    if (Test-Path $zip) {
        $h = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
        $good = ($h -eq $ScrcpySha256)
        if (-not $good) { Remove-Item -Force $zip }
    }
    if (-not $good) {
        Invoke-WebRequest -UseBasicParsing -Uri $ScrcpyUrl -OutFile $zip
        $h = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
        if ($h -ne $ScrcpySha256) {
            Remove-Item -Force $zip -ErrorAction SilentlyContinue
            throw 'SHA-256 فایل scrcpy معتبر نیست.'
        }
    }
    $extract = Join-Path $BuildRoot 'scrcpy'
    if (Test-Path $extract) { Remove-Item -Recurse -Force $extract }
    New-Item -ItemType Directory -Force -Path $extract | Out-Null
    Expand-Archive -LiteralPath $zip -DestinationPath $extract -Force
    $src = Join-Path $extract "scrcpy-win64-v$ScrcpyVersion"
    if (-not (Test-ScrcpyRuntime $src)) { throw 'Runtime رسمی scrcpy ناقص است.' }
    if (Test-Path $Assets) { Remove-Item -Recurse -Force $Assets }
    New-Item -ItemType Directory -Force -Path $Assets | Out-Null
    Copy-Item -Path (Join-Path $src '*') -Destination $Assets -Recurse -Force
}

if (-not (Test-Path -LiteralPath $Project -PathType Leaf)) { throw "Project not found: $Project" }
$dotnet = Get-DotnetExecutable
Ensure-ScrcpyRuntime

if (Test-Path $Out) {
    Get-ChildItem -LiteralPath $Out -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
} else {
    New-Item -ItemType Directory -Force -Path $Out | Out-Null
}

# Keep the publish multi-file and self-contained. The .NET runtime and scrcpy are
# separate components so normal application updates only need the small app core.
$restoreArgs = @('restore', $Project, '-r', 'win-x64', '--ignore-failed-sources', '-p:NuGetAudit=false', '-p:RestoreIgnoreFailedSources=true')
if ($SelfContained) { $restoreArgs += '-p:SelfContained=true' }
& $dotnet @restoreArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE" }

$publishArgs = @(
    'publish', $Project,
    '-c', 'Release',
    '-r', 'win-x64',
    '--no-restore',
    '-o', $Out,
    '-p:PublishSingleFile=false',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-p:PublishReadyToRun=false'
)
if ($SelfContained) {
    $publishArgs += @('--self-contained', 'true')
} else {
    $publishArgs += @('--self-contained', 'false')
}

& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$exe = Join-Path $Out 'MobileConnector.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Expected output not found: $exe" }

# scrcpy/ADB is deliberately external from 4.8.10 onward. This keeps the core app
# small enough for incremental updates while the large, unchanged runtime is reused.
$scrcpyOut = Join-Path $Out 'scrcpy'
if (Test-Path $scrcpyOut) { Remove-Item -Recurse -Force $scrcpyOut }
New-Item -ItemType Directory -Force -Path $scrcpyOut | Out-Null
Copy-Item -Path (Join-Path $Assets '*') -Destination $scrcpyOut -Recurse -Force
if (-not (Test-ScrcpyRuntime $scrcpyOut)) { throw 'Published scrcpy runtime is incomplete.' }

Get-ChildItem -LiteralPath $Out -Filter '.ready-*' -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
"ready $AppVersion $(Get-Date -Format o)" | Set-Content -LiteralPath (Join-Path $Out ".ready-$AppVersion") -Encoding ASCII
