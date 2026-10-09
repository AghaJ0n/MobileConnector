param(
    [Parameter(Mandatory=$true)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$ReferenceRepo = 'https://github.com/koush/UniversalAdbDriver'
$ReferenceCommit = 'dd8acf4c1e62cc982d3fabaa380abf413640d4f1'
$Root = $PSScriptRoot
$ManifestPath = Join-Path $Root 'manifest.json'
$VendorMapPath = Join-Path $Root 'vendor-map.json'
$Work = Join-Path $env:TEMP "MobileConnector-Detection-$([guid]::NewGuid().ToString('N'))"

if (-not (Test-Path $ManifestPath -PathType Leaf)) { throw 'manifest.json is missing.' }
if (-not (Test-Path $VendorMapPath -PathType Leaf)) { throw 'vendor-map.json is missing.' }
$manifest = Get-Content $ManifestPath -Raw | ConvertFrom-Json -Depth 30
$vendorMap = Get-Content $VendorMapPath -Raw | ConvertFrom-Json -Depth 30

$vidToVendor = @{}
foreach ($row in @($vendorMap.vendors)) {
    foreach ($vendorId in @($row.vendorIds)) {
        $id = ([string]$vendorId).ToUpperInvariant()
        if (-not $vidToVendor.ContainsKey($id)) { $vidToVendor[$id] = [string]$row.vendor }
    }
}
foreach ($package in @($manifest.packages)) {
    foreach ($vendorId in @($package.usbVendorIds)) {
        $id = ([string]$vendorId).ToUpperInvariant()
        if (-not $vidToVendor.ContainsKey($id)) { $vidToVendor[$id] = [string]$package.vendor }
    }
}

function Resolve-LabelVendor([string]$label) {
    if ([string]::IsNullOrWhiteSpace($label)) { return $null }
    if ($label -match 'Samsung|Galaxy') { return 'Samsung' }
    if ($label -match 'Google|Nexus|Pixel') { return 'Google' }
    if ($label -match '^Mot|Motorola') { return 'Motorola' }
    if ($label -match 'Huawei|Honor') { return 'Huawei / Honor' }
    if ($label -match 'Xiaomi|Redmi|POCO') { return 'Xiaomi' }
    if ($label -match 'OnePlus') { return 'OnePlus' }
    if ($label -match 'OPPO|realme') { return 'OPPO / realme' }
    if ($label -match 'vivo|iQOO') { return 'vivo / iQOO' }
    if ($label -match 'Sony') { return 'Sony' }
    if ($label -match '^HTC') { return 'HTC' }
    if ($label -match '^LG') { return 'LG' }
    if ($label -match 'Asus') { return 'ASUS' }
    if ($label -match 'Lenovo') { return 'Lenovo' }
    if ($label -match 'ZTE') { return 'ZTE / nubia' }
    if ($label -match 'Meizu') { return 'Meizu' }
    if ($label -match 'Nokia|HMD') { return 'HMD / Nokia' }
    if ($label -match 'Spreadtrum|Unisoc|SPRD') { return 'Unisoc / Spreadtrum' }
    return $null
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
    foreach ($line in Get-Content $inf) {
        $labelMatch = [regex]::Match($line, '^\s*(%[^%]+%)\s*=')
        $sourceLabel = if ($labelMatch.Success) { $labelMatch.Groups[1].Value.Trim('%') } else { $null }

        foreach ($m in [regex]::Matches($line, 'USB\\VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})(?:&REV_([0-9A-Fa-f]{4}))?(?:&MI_([0-9A-Fa-f]{2}))?')) {
            $vendorId = $m.Groups[1].Value.ToUpperInvariant()
            $productId = $m.Groups[2].Value.ToUpperInvariant()
            $rev = if ($m.Groups[3].Success) { $m.Groups[3].Value.ToUpperInvariant() } else { $null }
            $mi = if ($m.Groups[4].Success) { $m.Groups[4].Value.ToUpperInvariant() } else { $null }

            $matchKey = "USB\VID_${vendorId}&PID_${productId}"
            if ($mi) { $matchKey += "&MI_${mi}" }

            $vendor = if ($vidToVendor.ContainsKey($vendorId)) { [string]$vidToVendor[$vendorId] } else { Resolve-LabelVendor $sourceLabel }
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

    $vidFallbacks = @($vendorMap.vendors | ForEach-Object {
        [ordered]@{
            vendor = [string]$_.vendor
            aliases = @($_.aliases)
            vendorIds = @($_.vendorIds | ForEach-Object { ([string]$_).ToUpperInvariant() })
        }
    })

    # Keep this catalog deterministic. Volatile build timestamps make an unchanged
    # Driver Bank look different and force needless incremental downloads.
    $catalog = [ordered]@{
        schemaVersion = 2
        bankVersion = $manifest.bankVersion
        purpose = 'broad-android-usb-detection-metadata'
        exactMatchCount = $entries.Count
        vendorFallbackCount = $vidFallbacks.Count
        source = [ordered]@{
            repository = $ReferenceRepo
            commit = $ReferenceCommit
            file = 'usb_driver/android_winusb.inf'
            license = 'Apache-2.0'
            vendorRegistry = 'DriverBank/vendor-map.json'
            warning = 'Hardware IDs and vendor IDs are detection hints. MobileConnector only installs separately verified signed packages.'
        }
        exactMatches = @($entries.Values | Sort-Object matchKey)
        vendorFallbacks = $vidFallbacks
    }

    $parent = Split-Path -Parent $OutputPath
    if ($parent) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $catalog | ConvertTo-Json -Depth 15 | Set-Content $OutputPath -Encoding UTF8
    Copy-Item $license (Join-Path $parent 'DETECTION-SOURCE-LICENSE-APACHE-2.0.txt') -Force

    Write-Host "Detection catalog created: $OutputPath"
    Write-Host "Exact normalized VID/PID matches: $($entries.Count)"
    Write-Host "Vendor fallbacks: $($vidFallbacks.Count)"
}
finally {
    Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
}
