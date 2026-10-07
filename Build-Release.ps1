[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Version = '4.8.6'
$ReleaseBase = Join-Path $Root 'Release'
$ReleaseDir = Join-Path $ReleaseBase "MobileConnector-v$Version-win-x64-portable"
$ZipPath = Join-Path $ReleaseBase "MobileConnector-v$Version-win-x64-portable.zip"

New-Item -ItemType Directory -Force -Path $ReleaseBase | Out-Null
if (Test-Path $ReleaseDir) { Remove-Item -Recurse -Force $ReleaseDir }
New-Item -ItemType Directory -Force -Path $ReleaseDir | Out-Null

& (Join-Path $Root 'Build-Once.ps1') -SelfContained -OutputDirectory $ReleaseDir
if ($LASTEXITCODE -ne 0) { throw "Portable publish failed with exit code $LASTEXITCODE" }

Get-ChildItem -LiteralPath $ReleaseDir -Filter '.ready-*' -File -Force -ErrorAction SilentlyContinue | Remove-Item -Force
$exe = Join-Path $ReleaseDir 'MobileConnector.exe'
if (-not (Test-Path $exe -PathType Leaf)) { throw 'Portable executable was not produced.' }

$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash.ToLowerInvariant()
@"
MobileConnector $Version — Smart Connect - Windows x64 Portable

این خروجی self-contained است و برای اجرای عادی به .NET SDK یا Build Script نیاز ندارد.
scrcpy/ADB داخل خود برنامه Embed شده و در اولین اجرای برنامه در Cache محلی استخراج می‌شود.

SHA-256 MobileConnector.exe:
$hash
"@ | Set-Content -LiteralPath (Join-Path $ReleaseDir 'README-FA.txt') -Encoding UTF8
$hash | Set-Content -LiteralPath (Join-Path $ReleaseDir 'MobileConnector.exe.sha256.txt') -Encoding ASCII

if (Test-Path $ZipPath) { Remove-Item -Force $ZipPath }
Compress-Archive -Path (Join-Path $ReleaseDir '*') -DestinationPath $ZipPath -CompressionLevel Optimal
Write-Host "Portable release ready: $ZipPath" -ForegroundColor Green
