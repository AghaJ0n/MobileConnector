$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Root = $PSScriptRoot
$ManifestPath = Join-Path $Root 'manifest.json'
$SchemaPath = Join-Path $Root 'manifest.schema.json'

if (-not (Test-Path $ManifestPath -PathType Leaf)) { throw 'manifest.json is missing.' }
if (-not (Test-Path $SchemaPath -PathType Leaf)) { throw 'manifest.schema.json is missing.' }

$manifestText = Get-Content $ManifestPath -Raw
if (-not ($manifestText | Test-Json -SchemaFile $SchemaPath)) { throw 'manifest.json does not match manifest.schema.json.' }
$manifest = $manifestText | ConvertFrom-Json -Depth 20

$badBundled = @($manifest.packages | Where-Object {
    $_.offlinePackage -ne $null -and $_.bundlePolicy -ne 'verified-redistributable'
})
if ($badBundled.Count -gt 0) {
    throw "Manifest contains offline packages without verified redistribution policy: $($badBundled.id -join ', ')"
}

$PackagesRoot = Join-Path $Root 'packages'
$descriptors = @()
if (Test-Path $PackagesRoot -PathType Container) {
    $descriptors = @(Get-ChildItem $PackagesRoot -Recurse -Filter 'package.json' -File)
}

foreach ($descriptorFile in $descriptors) {
    $packageRoot = $descriptorFile.Directory.FullName
    $p = Get-Content $descriptorFile.FullName -Raw | ConvertFrom-Json -Depth 20
    if (-not $p.redistributionApproved) { throw "Package $($p.id) has no redistribution approval." }
    if (-not $p.files -or @($p.files).Count -eq 0) { throw "Package $($p.id) has no file hash inventory." }
    if (-not $p.hardwareIds -or @($p.hardwareIds).Count -eq 0) { throw "Package $($p.id) has no hardware IDs." }
    if (-not $p.catalogs -or @($p.catalogs).Count -eq 0) { throw "Package $($p.id) has no validated catalogs." }

    foreach ($file in @($p.files)) {
        $path = Join-Path $packageRoot ($file.path -replace '/', '\\')
        if (-not (Test-Path $path -PathType Leaf)) { throw "Package file missing: $($p.id) / $($file.path)" }
        $actual = (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne ([string]$file.sha256).ToLowerInvariant()) {
            throw "Hash mismatch: $($p.id) / $($file.path)"
        }
    }

    foreach ($catalog in @($p.catalogs)) {
        $cat = Get-ChildItem $packageRoot -Recurse -Filter $catalog.file -File | Select-Object -First 1
        if (-not $cat) { throw "Catalog missing: $($p.id) / $($catalog.file)" }
        $sig = Get-AuthenticodeSignature $cat.FullName
        if ($sig.Status -ne 'Valid') { throw "Catalog is no longer valid: $($p.id) / $($catalog.file) => $($sig.Status)" }
    }

    $infs = @(Get-ChildItem $packageRoot -Recurse -Filter '*.inf' -File)
    if ($infs.Count -eq 0) { throw "Package $($p.id) contains no INF file." }
}

$result = [ordered]@{
    bankVersion = $manifest.bankVersion
    manifestPackages = @($manifest.packages).Count
    bundledSignedPackages = $descriptors.Count
    validatedAtUtc = [DateTime]::UtcNow.ToString('o')
    status = 'valid'
}
$result | ConvertTo-Json -Depth 5
