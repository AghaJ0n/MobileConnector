param(
    [switch]$FromSetup
)

$ErrorActionPreference = 'SilentlyContinue'
$LogDir = Join-Path $env:LOCALAPPDATA 'MobileConnector'
$LogPath = Join-Path $LogDir 'driver-assistant.log'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null

function Write-Log([string]$Text) {
    ('[{0}] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Text) | Add-Content -Path $LogPath -Encoding UTF8
}

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Show-Info([string]$Text, [string]$Title = 'MobileConnector - USB Driver') {
    if ($FromSetup) { return }
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show($Text, $Title, 'OK', 'Information') | Out-Null
}

function Show-Warn([string]$Text, [string]$Title = 'MobileConnector - USB Driver') {
    if ($FromSetup) { return }
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show($Text, $Title, 'OK', 'Warning') | Out-Null
}

if (-not (Test-Administrator)) {
    if ($FromSetup) {
        Write-Log 'Driver Assistant was started without administrator privileges during setup.'
        exit 2
    }

    $args = '-NoProfile -ExecutionPolicy Bypass -File "{0}"' -f $PSCommandPath
    Start-Process -FilePath 'powershell.exe' -ArgumentList $args -Verb RunAs | Out-Null
    exit 0
}

Write-Log 'Driver Assistant started.'

$VendorMap = @{
    '18D1' = 'Google / Pixel'
    '04E8' = 'Samsung'
    '2717' = 'Xiaomi / Redmi / POCO'
    '2A70' = 'OnePlus'
    '22D9' = 'OPPO / realme'
    '12D1' = 'Huawei / Honor'
    '22B8' = 'Motorola'
    '0FCE' = 'Sony'
    '1004' = 'LG'
    '0B05' = 'ASUS'
    '0BB4' = 'HTC'
    '19D2' = 'ZTE'
    '17EF' = 'Lenovo'
}

function Get-AndroidUsbDevices {
    $items = Get-CimInstance Win32_PnPEntity | Where-Object {
        $_.DeviceID -like 'USB\VID_*' -and (
            $_.Name -match 'Android|ADB|MTP|Pixel|Samsung|Xiaomi|Redmi|POCO|OnePlus|OPPO|realme|vivo|Huawei|Honor|Motorola|Sony|LG|ASUS|HTC|ZTE|Lenovo' -or
            $_.Manufacturer -match 'Google|Samsung|Xiaomi|OnePlus|OPPO|realme|vivo|Huawei|Honor|Motorola|Sony|LG|ASUS|HTC|ZTE|Lenovo'
        )
    }

    foreach ($item in $items) {
        $vid = $null
        if ($item.DeviceID -match 'VID_([0-9A-Fa-f]{4})') { $vid = $matches[1].ToUpperInvariant() }
        [pscustomobject]@{
            Name = $item.Name
            Manufacturer = $item.Manufacturer
            DeviceID = $item.DeviceID
            Vid = $vid
            Brand = if ($vid -and $VendorMap.ContainsKey($vid)) { $VendorMap[$vid] } else { 'Android device' }
            ErrorCode = $item.ConfigManagerErrorCode
        }
    }
}

function Get-WorkingAdbInterface {
    Get-CimInstance Win32_PnPEntity | Where-Object {
        $_.Name -match 'ADB Interface|Android Composite ADB Interface|Android ADB Interface' -and
        $_.ConfigManagerErrorCode -eq 0
    } | Select-Object -First 1
}

# Ask Windows to refresh Plug-and-Play first.
& pnputil.exe /scan-devices | Out-Null
Start-Sleep -Milliseconds 700

$adb = Get-WorkingAdbInterface
if ($adb) {
    Write-Log ('Working ADB interface already exists: ' + $adb.Name)
    Show-Info "درایور ADB نصب است و ویندوز گوشی را شناسایی می‌کند.`r`n`r`n$($adb.Name)"
    exit 0
}

$devices = @(Get-AndroidUsbDevices)
if ($devices.Count -gt 0) {
    foreach ($d in $devices) {
        Write-Log ('Detected: {0}; VID={1}; Brand={2}; Error={3}' -f $d.Name, $d.Vid, $d.Brand, $d.ErrorCode)
    }
} else {
    Write-Log 'No connected Android USB device was detected.'
}

# Stage/install Google's signed driver package. PnPUtil only binds it when the
# hardware ID actually matches, so this is safe for non-Google phones too.
$googleInf = Join-Path $PSScriptRoot 'Drivers\Google\usb_driver\android_winusb.inf'
if (Test-Path $googleInf) {
    Write-Log ('Staging Google USB driver: ' + $googleInf)
    $pnputilOutput = & pnputil.exe /add-driver $googleInf /install 2>&1
    $pnputilOutput | ForEach-Object { Write-Log ([string]$_) }
} else {
    Write-Log 'Bundled Google USB driver INF was not found.'
}

& pnputil.exe /scan-devices | Out-Null
Start-Sleep -Seconds 1
$adb = Get-WorkingAdbInterface
if ($adb) {
    Write-Log ('ADB interface became ready: ' + $adb.Name)
    Show-Info "درایور USB/ADB با موفقیت آماده شد.`r`n`r`n$($adb.Name)"
    exit 0
}

if ($FromSetup) {
    Write-Log 'Setup driver pass completed. No working ADB interface is currently present.'
    exit 0
}

if ($devices.Count -eq 0) {
    Show-Warn "گوشی اندرویدی از طریق USB پیدا نشد.`r`n`r`nگوشی را با کابل وصل کن، USB debugging را روشن کن و دوباره «USB Driver Assistant» را اجرا کن."
    exit 1
}

$brands = ($devices | Select-Object -ExpandProperty Brand -Unique) -join ' / '
$message = "گوشی شناسایی شد: $brands`r`n`r`nدرایور عمومی Google بررسی شد، اما ADB هنوز آماده نیست. برای این برند باید درایور OEM خود سازنده نصب شود.`r`n`r`nصفحه رسمی Android برای درایورهای OEM باز می‌شود."
Show-Warn $message
Write-Log ('OEM driver is recommended for: ' + $brands)
Start-Process 'https://developer.android.com/studio/run/oem-usb' | Out-Null
exit 1
