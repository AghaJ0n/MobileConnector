param(
    [Parameter(Mandatory=$true)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$ReferenceRepo = 'https://github.com/koush/UniversalAdbDriver'
$ReferenceCommit = 'dd8acf4c1e62cc982d3fabaa380abf413640d4f1'
$Root = $PSScriptRoot
$ManifestPath = Join-Path $Root 'manifest.json'
$Work = Join-Path $env:TEMP "MobileConnector-Detection-$([guid]::NewGuid().ToString('N'))"

if (-not (Test-Path $ManifestPath -PathType Leaf)) { throw 'manifest.json is missing.' }
$manifest = Get-Content $ManifestPath -Raw | ConvertFrom-Json -Depth 20

$vidToVendor = @{}
foreach ($package in @($manifest.packages)) {
    if ($package.vendor -in @('Universal','Qualcomm','MediaTek')) { continue }
    foreach ($vendorId in @($package.usbVendorIds)) {
        if (-not $vidToVendor.ContainsKey($vendorId)) { $vidToVendor[$vendorId] = $package.vendor }
    }
}

try {
    New-Item -ItemType Directory -Force -Path $Work | Out-Null
    $zip = Join-Path $Work 'reference.zip'
    $url = "$ReferenceRepo/archive/$ReferenceCommit.zip"
    Write-Host "Downloading hardware-ID reference source $ReferenceCommit"
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing

    $src = Join-Path $Work 'src'
    Expand-Archive -Path $zip -DestinationPath $src -Force
    $repoRoot = Get-ChildItem $src -Directory | Select-Object -First 1
    if (-not $repoRoot) { throw 'Reference source archive is empty.' }

    $license = Join-Path $repoRoot.FullName 'LICENSE'
    $inf = Join-Path $repoRoot.FullName 'usb_driver\android_winusb.inf'
    if (-not (Test-Path $license -PathType Leaf)) { throw 'Reference source LICENSE is missing.' }
    if (-not (Test-Path $inf -PathType Leaf)) { throw 'Reference android_winusb.inf is missing.' }

    $licenseText = Get-Content $license -Raw
    if ($licenseText -notmatch 'Apache License, Version 2\.0') { throw 'Reference source license is not recognized as Apache-2.0.' }

    $entries = @{}
    $lines = Get-Content $inf
    foreach ($line in $lines) {
        $labelMatch = [regex]::Match($line, '^\s*(%[^%]+%)\s*=')
        $sourceLabel = if ($labelMatch.Success) { $labelMatch.Groups[1].Value.Trim('%') } else { $null }

        foreach ($m in [regex]::Matches($line, 'USB\\VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})(?:&REV_([0-9A-Fa-f]{4}))?(?:&MI_([0-9A-Fa-f]{2}))?')) {
            $vendorId = $m.Groups[1].Value.ToUpperInvariant()
            $productId = $m.Groups[2].Value.ToUpperInvariant()
            $rev = if ($m.Groups[3].Success) { $m.Groups[3].Value.ToUpperInvariant() } else { $null }
            $mi = if ($m.Groups[4].Success) { $m.Groups[4].Value.ToUpperInvariant() } else { $null }

            $matchKey = "USB\VID_${vendorId}&PID_${productId}"
            if ($mi) { $matchKey += "&MI_${mi}" }

            $vendor = if ($vidToVendor.ContainsKey($vendorId)) { [string]$vidToVendor[$vendorId] } else { $null }
            if (-not $vendor -and $sourceLabel) {
                if ($sourceLabel -match '^Samsung') { $vendor = 'Samsung' }
                elseif ($sourceLabel -match '^Google|Nexus') { $vendor = 'Google' }
                elseif ($sourceLabel -match '^Mot') { $vendor = 'Motorola' }
                elseif ($sourceLabel -match '^Huawei') { $vendor = 'Huawei' }
                elseif ($sourceLabel -match '^Xiaomi') { $vendor = 'Xiaomi' }
                elseif ($sourceLabel -match '^HTC') { $vendor = 'HTC' }
                elseif ($sourceLabel -match '^LG') { $vendor = 'LG' }
            }

            if (-not $entries.ContainsKey($matchKey)) {
                $entries[$matchKey] = [ordered]@{
                    matchKey = $matchKey
                    vid = $vendorId
                    pid = $productId
                    interface = $mi
                    vendor = $vendor
                    sourceLabel = $sourceLabel
                    revisions = @()
                }
            }
            if ($rev -and $rev -notin @($entries[$matchKey].revisions)) { $entries[$matchKey].revisions += $rev }
        }
    }

    if ($entries.Count -eq 0) { throw 'No VID/PID records were parsed from the reference INF.' }

    $vidFallbacks = @($manifest.packages | Where-Object { $_.vendor -ne 'Universal' } | ForEach-Object {
        [ordered]@{
            packageId = $_.id
            vendor = $_.vendor
            vendorIds = @($_.usbVendorIds)
            sourceType = $_.sourceType
            sourceUrl = $_.sourceUrl
            bundlePolicy = $_.bundlePolicy
        }
    })

    $catalog = [ordered]@{
        schemaVersion = 1
        bankVersion = $manifest.bankVersion
        generatedAtUtc = [DateTime]::UtcNow.ToString('o')
        purpose = 'device-detection-metadata-only'
        exactMatchCount = $entries.Count
        source = [ordered]@{
            repository = $ReferenceRepo
            commit = $ReferenceCommit
            file = 'usb_driver/android_winusb.inf'
            license = 'Apache-2.0'
            warning = 'Historical reference IDs are detection hints only. They are not proof that the referenced driver package is safe or suitable for installation on current Windows.'
        }
        exactMatches = @($entries.Values | Sort-Object matchKey)
        vendorFallbacks = $vidFallbacks
    }

    $parent = Split-Path -Parent $OutputPath
    if ($parent) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $catalog | ConvertTo-Json -Depth 12 | Set-Content $OutputPath -Encoding UTF8
    Copy-Item $license (Join-Path $parent 'DETECTION-SOURCE-LICENSE-APACHE-2.0.txt') -Force

    Write-Host "Detection catalog created: $OutputPath"
    Write-Host "Exact normalized VID/PID matches: $($entries.Count)"
}
finally {
    Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
}
