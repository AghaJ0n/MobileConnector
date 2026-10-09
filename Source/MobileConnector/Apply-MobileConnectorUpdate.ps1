param(
    [Parameter(Mandatory=$true)][string]$AppDir,
    [Parameter(Mandatory=$true)][string]$PayloadDir,
    [Parameter(Mandatory=$true)][int]$SourcePid,
    [Parameter(Mandatory=$true)][string]$ServiceName,
    [Parameter(Mandatory=$true)][string]$TargetVersion
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$root = Split-Path -Parent $PayloadDir
$backup = Join-Path $root 'backup'
New-Item -ItemType Directory -Force -Path $backup | Out-Null
$created = New-Object System.Collections.Generic.List[string]

$form = New-Object System.Windows.Forms.Form
$form.Text = 'MobileConnector | به‌روزرسانی'
$form.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterScreen
$form.ClientSize = New-Object System.Drawing.Size(610, 220)
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::FixedDialog
$form.MaximizeBox = $false
$form.MinimizeBox = $false
$form.ControlBox = $false
$form.TopMost = $true
$form.BackColor = [System.Drawing.Color]::White
$form.RightToLeft = [System.Windows.Forms.RightToLeft]::Yes

$title = New-Object System.Windows.Forms.Label
$title.Location = New-Object System.Drawing.Point(28, 20)
$title.Size = New-Object System.Drawing.Size(554, 38)
$title.Font = New-Object System.Drawing.Font('Segoe UI', 12, [System.Drawing.FontStyle]::Bold)
$title.TextAlign = [System.Drawing.ContentAlignment]::MiddleRight

$detail = New-Object System.Windows.Forms.Label
$detail.Location = New-Object System.Drawing.Point(28, 61)
$detail.Size = New-Object System.Drawing.Size(554, 48)
$detail.Font = New-Object System.Drawing.Font('Segoe UI', 9.5)
$detail.TextAlign = [System.Drawing.ContentAlignment]::MiddleRight

$bar = New-Object System.Windows.Forms.ProgressBar
$bar.Location = New-Object System.Drawing.Point(28, 121)
$bar.Size = New-Object System.Drawing.Size(554, 23)
$bar.Minimum = 0
$bar.Maximum = 100
$bar.Style = [System.Windows.Forms.ProgressBarStyle]::Continuous

$status = New-Object System.Windows.Forms.Label
$status.Location = New-Object System.Drawing.Point(28, 153)
$status.Size = New-Object System.Drawing.Size(554, 34)
$status.Font = New-Object System.Drawing.Font('Segoe UI', 9)
$status.TextAlign = [System.Drawing.ContentAlignment]::MiddleRight

$form.Controls.AddRange(@($title, $detail, $bar, $status))
$form.Show()

function Pump {
    [System.Windows.Forms.Application]::DoEvents()
}

function Stage([string]$TitleText, [string]$DetailText, [int]$Value) {
    $title.Text = $TitleText
    $detail.Text = $DetailText
    $bar.Style = [System.Windows.Forms.ProgressBarStyle]::Continuous
    $bar.Value = [Math]::Max(0, [Math]::Min(100, $Value))
    $status.Text = ($Value.ToString() + '%')
    Pump
}

function Relative-Path([string]$Base, [string]$Full) {
    $baseFull = [IO.Path]::GetFullPath($Base).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $fullPath = [IO.Path]::GetFullPath($Full)
    if (-not $fullPath.StartsWith($baseFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Unsafe update path.'
    }
    return $fullPath.Substring($baseFull.Length)
}

function Wait-ForSource {
    while (Get-Process -Id $SourcePid -ErrorAction SilentlyContinue) {
        Pump
        Start-Sleep -Milliseconds 120
    }
}

function Start-App([string]$Flag) {
    $exe = Join-Path $AppDir 'MobileConnector.exe'
    Start-Process -FilePath $exe -ArgumentList @($Flag, $TargetVersion) -WorkingDirectory $AppDir
}

try {
    Stage 'در حال نصب به‌روزرسانی…' 'در حال بستن نسخه فعلی MobileConnector.' 8
    Wait-ForSource

    Stage 'در حال نصب به‌روزرسانی…' 'در حال آماده‌سازی سرویس درایور.' 20
    try {
        $service = Get-Service -Name $ServiceName -ErrorAction Stop
        if ($service.Status -ne 'Stopped') {
            Stop-Service -Name $ServiceName -Force
            $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(15))
        }
    } catch { }

    $files = @(Get-ChildItem -LiteralPath $PayloadDir -Recurse -File)
    $count = [Math]::Max(1, $files.Count)
    $index = 0

    foreach ($file in $files) {
        $index++
        $value = 30 + [int](50 * $index / $count)
        Stage 'در حال نصب به‌روزرسانی…' ('در حال جایگزینی فایل‌ها — {0} از {1}' -f $index, $files.Count) $value

        $relative = Relative-Path $PayloadDir $file.FullName
        $destination = Join-Path $AppDir $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null

        if (Test-Path -LiteralPath $destination -PathType Leaf) {
            $backupFile = Join-Path $backup $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $backupFile) | Out-Null
            Copy-Item -LiteralPath $destination -Destination $backupFile -Force
        } else {
            $created.Add($destination)
        }

        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
        Pump
    }

    Stage 'در حال بررسی نهایی…' 'در حال بررسی فایل‌های اصلی و راه‌اندازی دوباره سرویس.' 90
    if (-not (Test-Path -LiteralPath (Join-Path $AppDir 'MobileConnector.exe') -PathType Leaf)) {
        throw 'MobileConnector.exe missing after update.'
    }
    if (-not (Test-Path -LiteralPath (Join-Path $AppDir 'components.json') -PathType Leaf)) {
        throw 'components.json missing after update.'
    }

    try { Start-Service -Name $ServiceName -ErrorAction SilentlyContinue } catch { }

    Stage 'به‌روزرسانی انجام شد' ('نسخه {0} نصب شد. MobileConnector دوباره اجرا می‌شود.' -f $TargetVersion) 100
    for ($i = 0; $i -lt 8; $i++) {
        Pump
        Start-Sleep -Milliseconds 100
    }

    $form.Close()
    Start-App '--update-complete'
    exit 0
}
catch {
    try {
        $title.Text = 'به‌روزرسانی کامل نشد'
        $detail.Text = 'در حال بازگردانی نسخه قبلی؛ برنامه را نبندید.'
        $bar.Style = [System.Windows.Forms.ProgressBarStyle]::Marquee
        $status.Text = 'در حال بازیابی…'
        Pump

        Get-ChildItem -LiteralPath $backup -Recurse -File | ForEach-Object {
            $relative = Relative-Path $backup $_.FullName
            $destination = Join-Path $AppDir $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
            Copy-Item -LiteralPath $_.FullName -Destination $destination -Force
            Pump
        }
        $created | ForEach-Object {
            Remove-Item -LiteralPath $_ -Force -ErrorAction SilentlyContinue
        }
    } catch { }

    try { Start-Service -Name $ServiceName -ErrorAction SilentlyContinue } catch { }

    $title.Text = 'به‌روزرسانی انجام نشد'
    $detail.Text = 'نسخه قبلی بازگردانی شد و دوباره اجرا می‌شود.'
    $bar.Style = [System.Windows.Forms.ProgressBarStyle]::Continuous
    $bar.Value = 100
    $status.Text = 'بازگشت به نسخه قبلی'
    for ($i = 0; $i -lt 10; $i++) {
        Pump
        Start-Sleep -Milliseconds 100
    }

    $form.Close()
    try {
        Start-App '--update-failed'
    } catch {
        [System.Windows.Forms.MessageBox]::Show(
            'به‌روزرسانی انجام نشد. لطفاً MobileConnector را دوباره اجرا کنید.',
            'MobileConnector') | Out-Null
    }
    exit 1
}
