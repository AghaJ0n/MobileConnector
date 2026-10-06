$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Root = Split-Path -Parent $PSScriptRoot
$BankVersion = '1.1.1'
$Out = Join-Path $Root 'DriverBankOutput'
$BankZip = Join-Path $Root "MobileConnector-DriverBank-v$BankVersion.zip"

Remove-Item $Out -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $BankZip -Force -ErrorAction SilentlyContinue
Remove-Item "$BankZip.sha256.txt" -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $Out | Out-Null

Write-Host 'Validating driver bank...'
& (Join-Path $PSScriptRoot 'Validate-Bank.ps1') | Tee-Object -FilePath (Join-Path $Out 'validation.json')
if ($LASTEXITCODE -ne 0) { throw "Driver bank validation failed with exit code $LASTEXITCODE." }

Copy-Item (Join-Path $PSScriptRoot 'manifest.json') $Out -Force
Copy-Item (Join-Path $PSScriptRoot 'manifest.schema.json') $Out -Force
Copy-Item (Join-Path $PSScriptRoot 'README.md') $Out -Force
Copy-Item (Join-Path $PSScriptRoot 'Import-SignedDriverPackage.ps1') $Out -Force
Copy-Item (Join-Path $PSScriptRoot 'Validate-Bank.ps1') $Out -Force

$packagesSource = Join-Path $PSScriptRoot 'packages'
if (Test-Path $packagesSource -PathType Container) {
    Copy-Item $packagesSource (Join-Path $Out 'packages') -Recurse -Force
}

$manifest = Get-Content (Join-Path $PSScriptRoot 'manifest.json') -Raw | ConvertFrom-Json -Depth 20
$descriptors = @()
if (Test-Path $packagesSource -PathType Container) {
    $descriptors = @(Get-ChildItem $packagesSource -Recurse -Filter 'package.json' -File | ForEach-Object {
        $p = Get-Content $_.FullName -Raw | ConvertFrom-Json -Depth 20
        [ordered]@{
            id = $p.id
            vendor = $p.vendor
            version = $p.version
            vendorIds = @($p.vendorIds)
            hardwareIdCount = @($p.hardwareIds).Count
            architectures = @($p.architectures)
            sourceUrl = $p.sourceUrl
            installCommand = $p.installCommand
        }
    })
}

$lock = [ordered]@{
    bankVersion = $BankVersion
    generatedAtUtc = [DateTime]::UtcNow.ToString('o')
    catalogEntries = @($manifest.packages).Count
    bundledSignedPackages = $descriptors.Count
    packages = $descriptors
    rejectedReferences = @($manifest.packages | Where-Object { $_.bundlePolicy -eq 'not-bundled-unsigned' } | ForEach-Object { $_.id })
}
$lock | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $Out 'bank.lock.json') -Encoding UTF8

@"
MobileConnector Driver Bank v$BankVersion

Safety rules:
- Only Windows driver packages with valid catalog signatures may be bundled.
- Every bundled package must have explicit redistribution approval metadata.
- Proprietary OEM packages with unclear/restrictive redistribution terms stay catalog-only.
- UniversalAdbDriver/ClockworkMod was evaluated but is not bundled because its CAT files are reported NotSigned on current Windows CI.

This archive is the bank catalog plus any OEM packages that have passed Import-SignedDriverPackage.ps1 and Validate-Bank.ps1.
"@ | Set-Content (Join-Path $Out 'BANK-NOTICE.txt') -Encoding UTF8

Compress-Archive -Path (Join-Path $Out '*') -DestinationPath $BankZip -CompressionLevel Optimal
$hash = (Get-FileHash $BankZip -Algorithm SHA256).Hash.ToLowerInvariant()
$hash | Set-Content "$BankZip.sha256.txt" -Encoding ASCII

Write-Host "Driver bank built: $BankZip"
Write-Host "Bundled signed packages: $($descriptors.Count)"
Write-Host "SHA-256: $hash"
