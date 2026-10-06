param(
    [Parameter(Mandatory=$true)][string]$PackageId,
    [Parameter(Mandatory=$true)][string]$Vendor,
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][string]$SourcePath,
    [Parameter(Mandatory=$true)][string]$SourceUrl,
    [Parameter(Mandatory=$true)][string]$LicenseEvidence,
    [string[]]$Architectures = @('x64'),
    [switch]$RedistributionApproved
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($PackageId -notmatch '^[a-z0-9-]+$') { throw 'PackageId must contain lowercase letters, digits and hyphens only.' }
if (-not (Test-Path $SourcePath -PathType Container)) { throw "SourcePath must be an extracted driver directory: $SourcePath" }
if (-not $RedistributionApproved) { throw 'Refusing to import: -RedistributionApproved is required after redistribution rights have been reviewed.' }
if (-not (Test-Path $LicenseEvidence -PathType Leaf)) { throw "LicenseEvidence file not found: $LicenseEvidence" }

$Root = $PSScriptRoot
$PackageRoot = Join-Path $Root "packages\$PackageId\$Version"
if (Test-Path $PackageRoot) { throw "Package already exists: $PackageRoot" }

$infs = Get-ChildItem $SourcePath -Recurse -Filter '*.inf' -File
if (-not $infs) { throw 'No INF files found in the driver package.' }

$hardwareIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$vendorIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$catalogResults = @()
$catalogNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

foreach ($inf in $infs) {
    $text = Get-Content $inf.FullName -Raw
    foreach ($m in [regex]::Matches($text, '(?im)^\s*CatalogFile(?:\.[^=]+)?\s*=\s*([^;\r\n]+)')) {
        [void]$catalogNames.Add($m.Groups[1].Value.Trim())
    }
    foreach ($m in [regex]::Matches($text, 'USB\\VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})(?:&MI_([0-9A-Fa-f]{2}))?')) {
        $vid = $m.Groups[1].Value.ToUpperInvariant()
        $pid = $m.Groups[2].Value.ToUpperInvariant()
        $id = "USB\VID_${vid}&PID_${pid}"
        if ($m.Groups[3].Success) { $id += "&MI_$($m.Groups[3].Value.ToUpperInvariant())" }
        [void]$hardwareIds.Add($id)
        [void]$vendorIds.Add($vid)
    }
}

if ($hardwareIds.Count -eq 0) { throw 'No Android-style USB VID/PID hardware IDs were found in the INF files.' }
if ($catalogNames.Count -eq 0) { throw 'No CatalogFile entries were found in the INF files.' }

foreach ($catalogName in $catalogNames) {
    $cat = Get-ChildItem $SourcePath -Recurse -Filter $catalogName -File | Select-Object -First 1
    if (-not $cat) { throw "Referenced catalog file is missing: $catalogName" }
    $sig = Get-AuthenticodeSignature $cat.FullName
    if ($sig.Status -ne 'Valid') { throw "Catalog signature is not valid: $catalogName => $($sig.Status)" }
    $catalogResults += [ordered]@{
        file = $cat.Name
        status = [string]$sig.Status
        subject = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { $null }
        issuer = if ($sig.SignerCertificate) { $sig.SignerCertificate.Issuer } else { $null }
        thumbprint = if ($sig.SignerCertificate) { $sig.SignerCertificate.Thumbprint } else { $null }
        notAfter = if ($sig.SignerCertificate) { $sig.SignerCertificate.NotAfter.ToUniversalTime().ToString('o') } else { $null }
    }
}

New-Item -ItemType Directory -Force -Path $PackageRoot | Out-Null
Copy-Item (Join-Path $SourcePath '*') $PackageRoot -Recurse -Force
Copy-Item $LicenseEvidence (Join-Path $PackageRoot 'REDISTRIBUTION-EVIDENCE.txt') -Force

$files = Get-ChildItem $PackageRoot -File -Recurse | ForEach-Object {
    [ordered]@{
        path = $_.FullName.Substring($PackageRoot.Length + 1).Replace('\\','/')
        bytes = $_.Length
        sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

$descriptor = [ordered]@{
    schemaVersion = 1
    id = $PackageId
    vendor = $Vendor
    version = $Version
    importedAtUtc = [DateTime]::UtcNow.ToString('o')
    sourceUrl = $SourceUrl
    redistributionApproved = $true
    architectures = @($Architectures)
    vendorIds = @($vendorIds | Sort-Object)
    hardwareIds = @($hardwareIds | Sort-Object)
    infFiles = @($infs | ForEach-Object { $_.Name } | Sort-Object -Unique)
    catalogs = $catalogResults
    files = @($files)
    installCommand = 'pnputil /add-driver "{package}\*.inf" /subdirs /install'
}
$descriptor | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $PackageRoot 'package.json') -Encoding UTF8

Write-Host "Imported signed driver package: $PackageId $Version"
Write-Host "Vendor IDs: $(@($vendorIds | Sort-Object) -join ', ')"
Write-Host "Hardware IDs: $($hardwareIds.Count)"
Write-Host "Catalogs validated: $($catalogResults.Count)"
