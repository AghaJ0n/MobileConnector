$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$BankVersion = '1.1.0'
$UniversalVersion = '1.0.0'
$UniversalCommit = 'dd8acf4c1e62cc982d3fabaa380abf413640d4f1'
$UniversalRepo = 'https://github.com/koush/UniversalAdbDriver'
$UniversalMsiUrl = 'https://github.com/koush/adb.clockworkmod.com/releases/download/v1.0.0/UniversalAdbDriverSetup.msi'
$Root = Split-Path -Parent $PSScriptRoot
$Out = Join-Path $Root 'DriverBankOutput'
$Work = Join-Path $env:TEMP "MobileConnector-DriverBank-$([guid]::NewGuid().ToString('N'))"

New-Item -ItemType Directory -Force -Path $Out, $Work | Out-Null
Remove-Item (Join-Path $Out '*') -Recurse -Force -ErrorAction SilentlyContinue

try {
    # Get the pinned source only for license evidence.
    $sourceZip = Join-Path $Work 'UniversalAdbDriver-source.zip'
    $sourceUrl = "https://github.com/koush/UniversalAdbDriver/archive/$UniversalCommit.zip"
    Write-Host "Downloading pinned UniversalAdbDriver source: $UniversalCommit"
    Invoke-WebRequest -Uri $sourceUrl -OutFile $sourceZip -UseBasicParsing
    $src = Join-Path $Work 'src'
    Expand-Archive -Path $sourceZip -DestinationPath $src -Force
    $repoRoot = Get-ChildItem $src -Directory | Select-Object -First 1
    if (-not $repoRoot) { throw 'UniversalAdbDriver source archive did not contain a root directory.' }
    $license = Join-Path $repoRoot.FullName 'LICENSE'
    if (-not (Test-Path $license -PathType Leaf)) { throw 'UniversalAdbDriver LICENSE is missing.' }
    $licenseText = Get-Content $license -Raw
    if ($licenseText -notmatch 'Apache License, Version 2\.0') { throw 'UniversalAdbDriver license was not recognized as Apache-2.0.' }

    # Use the published release package rather than unsigned catalog placeholders from source.
    $msi = Join-Path $Work 'UniversalAdbDriverSetup.msi'
    Write-Host "Downloading UniversalAdbDriver release v$UniversalVersion"
    Invoke-WebRequest -Uri $UniversalMsiUrl -OutFile $msi -UseBasicParsing
    if ((Get-Item $msi).Length -lt 1000000) { throw 'Downloaded UniversalAdbDriver MSI is unexpectedly small.' }

    $extract = Join-Path $Work 'msi'
    New-Item -ItemType Directory -Force -Path $extract | Out-Null
    $args = @('/a', "`"$msi`"", '/qn', "TARGETDIR=`"$extract`"")
    $p = Start-Process -FilePath 'msiexec.exe' -ArgumentList $args -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "MSI administrative extraction failed with exit code $($p.ExitCode)." }

    $inf = Get-ChildItem $extract -Recurse -Filter 'android_winusb.inf' -File | Select-Object -First 1
    if (-not $inf) { throw 'android_winusb.inf was not found in the release MSI.' }
    $driverDir = $inf.Directory.FullName

    $cats = Get-ChildItem $driverDir -Filter '*.cat' -File
    if (-not $cats) { throw 'No catalog files were found in the release driver package.' }
    $signatureRows = @()
    foreach ($cat in $cats) {
        $sig = Get-AuthenticodeSignature $cat.FullName
        $signatureRows += [ordered]@{
            file = $cat.Name
            status = [string]$sig.Status
            subject = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { $null }
            thumbprint = if ($sig.SignerCertificate) { $sig.SignerCertificate.Thumbprint } else { $null }
        }
        if ($sig.Status -ne 'Valid') { throw "Catalog signature is not valid: $($cat.Name) => $($sig.Status)" }
    }

    $hardwareIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $vids = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $text = Get-Content $inf.FullName -Raw
    $matches = [regex]::Matches($text, 'USB\\VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})(?:&MI_([0-9A-Fa-f]{2}))?')
    foreach ($m in $matches) {
        $id = "USB\VID_$($m.Groups[1].Value.ToUpperInvariant())&PID_$($m.Groups[2].Value.ToUpperInvariant())"
        if ($m.Groups[3].Success) { $id += "&MI_$($m.Groups[3].Value.ToUpperInvariant())" }
        [void]$hardwareIds.Add($id)
        [void]$vids.Add($m.Groups[1].Value.ToUpperInvariant())
    }
    if ($hardwareIds.Count -eq 0) { throw 'No USB hardware IDs were parsed from android_winusb.inf.' }

    $packageRoot = Join-Path $Out "packages\universal-adb-clockworkmod\$UniversalVersion"
    New-Item -ItemType Directory -Force -Path $packageRoot | Out-Null
    Copy-Item $driverDir (Join-Path $packageRoot 'usb_driver') -Recurse -Force
    Copy-Item $license (Join-Path $packageRoot 'LICENSE-APACHE-2.0.txt') -Force

    $coverage = [ordered]@{
        packageId = 'universal-adb-clockworkmod'
        sourceCommit = $UniversalCommit
        releaseUrl = $UniversalMsiUrl
        hardwareIdCount = $hardwareIds.Count
        vendorIds = @($vids | Sort-Object)
        hardwareIds = @($hardwareIds | Sort-Object)
    }
    $coverage | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $packageRoot 'hardware-ids.json') -Encoding UTF8
    $signatureRows | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $packageRoot 'signatures.json') -Encoding UTF8

    $fileHashes = Get-ChildItem $packageRoot -File -Recurse | ForEach-Object {
        [ordered]@{
            path = $_.FullName.Substring($packageRoot.Length + 1).Replace('\\','/')
            sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            bytes = $_.Length
        }
    }
    $fileHashes | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $packageRoot 'files.sha256.json') -Encoding UTF8

    $packageZip = Join-Path $Out "universal-adb-clockworkmod-$UniversalVersion.zip"
    Compress-Archive -Path (Join-Path $packageRoot '*') -DestinationPath $packageZip -CompressionLevel Optimal -Force
    $packageHash = (Get-FileHash $packageZip -Algorithm SHA256).Hash.ToLowerInvariant()
    $msiHash = (Get-FileHash $msi -Algorithm SHA256).Hash.ToLowerInvariant()

    Copy-Item (Join-Path $PSScriptRoot 'manifest.json') (Join-Path $Out 'manifest.json') -Force
    Copy-Item (Join-Path $PSScriptRoot 'manifest.schema.json') (Join-Path $Out 'manifest.schema.json') -Force
    Copy-Item (Join-Path $PSScriptRoot 'README.md') (Join-Path $Out 'README.md') -Force

    $lock = [ordered]@{
        bankVersion = $BankVersion
        generatedAtUtc = [DateTime]::UtcNow.ToString('o')
        packages = @(
            [ordered]@{
                id = 'universal-adb-clockworkmod'
                version = $UniversalVersion
                source = $UniversalRepo
                sourceCommit = $UniversalCommit
                releaseUrl = $UniversalMsiUrl
                releaseMsiSha256 = $msiHash
                license = 'Apache-2.0'
                relativePath = "universal-adb-clockworkmod-$UniversalVersion.zip"
                sha256 = $packageHash
                architectures = @('x64','x86')
                installCommand = 'pnputil /add-driver "{extract}\usb_driver\android_winusb.inf" /install'
                signatureStatus = 'Valid'
                hardwareIdCount = $hardwareIds.Count
            }
        )
    }
    $lock | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $Out 'bank.lock.json') -Encoding UTF8

    @"
MobileConnector Driver Bank $BankVersion

Bundled fallback package:
- UniversalAdbDriver by Koushik Dutta / ClockworkMod
- Source: $UniversalRepo
- Commit: $UniversalCommit
- Published installer: $UniversalMsiUrl
- License: Apache-2.0

OEM packages listed in manifest.json are metadata-only unless their bundlePolicy is verified-redistributable.
"@ | Set-Content (Join-Path $Out 'THIRD_PARTY_NOTICES.txt') -Encoding UTF8

    $bankZip = Join-Path $Root "MobileConnector-DriverBank-v$BankVersion.zip"
    if (Test-Path $bankZip) { Remove-Item $bankZip -Force }
    Compress-Archive -Path (Join-Path $Out '*') -DestinationPath $bankZip -CompressionLevel Optimal
    $bankHash = (Get-FileHash $bankZip -Algorithm SHA256).Hash.ToLowerInvariant()
    $bankHash | Set-Content "$bankZip.sha256.txt" -Encoding ASCII

    Write-Host "Driver bank built: $bankZip"
    Write-Host "SHA-256: $bankHash"
    Write-Host "Parsed hardware IDs: $($hardwareIds.Count)"
}
finally {
    Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
}
