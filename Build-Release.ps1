[CmdletBinding()]
param()

# 4.8.20 redesigns the manual-quality rows and removes the heavy selected-option underline.
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Version = '4.8.20'
$ReleaseBase = Join-Path $Root 'Release'
$ReleaseDir = Join-Path $ReleaseBase "MobileConnector-v$Version-win-x64-portable"
$ZipPath = Join-Path $ReleaseBase "MobileConnector-v$Version-win-x64-portable.zip"

New-Item -ItemType Directory -Force -Path $ReleaseBase | Out-Null
if (Test-Path $ReleaseDir) { Remove-Item -Recurse -Force $ReleaseDir }
New-Item -ItemType Directory -Force -Path $ReleaseDir | Out-Null

& (Join-Path $Root 'Build-Once.ps1') -SelfContained -OutputDirectory $ReleaseDir
if ($LASTEXITCODE -ne 0) { throw "Portable publish failed with exit code $LASTEXITCODE" }
if (-not (Test-Path (Join-Path $ReleaseDir 'MobileConnector.exe') -PathType Leaf)) { throw 'Portable executable was not produced.' }
if (-not (Test-Path (Join-Path $ReleaseDir 'scrcpy\scrcpy.exe') -PathType Leaf)) { throw 'External scrcpy component was not produced.' }

$exe = Join-Path $ReleaseDir 'MobileConnector.exe'
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash.ToLowerInvariant()
@"
MobileConnector $Version — Smart Connect - Windows x64 Portable

این خروجی self-contained است و برای اجرای عادی به .NET SDK نیاز ندارد.
از نسخه 4.8.10، هسته برنامه، Runtime دات‌نت و scrcpy/ADB به اجزای جدا تقسیم شده‌اند تا به‌روزرسانی‌های بعدی فقط بخش تغییرکرده را دانلود کنند.
از نسخه 4.8.11، مراحل دانلود، بررسی صحت، نصب و پایان به‌روزرسانی به‌صورت واضح به کاربر نمایش داده می‌شوند.
نسخه 4.8.13 قفل موقت فایل دانلودشده را قبل از بررسی SHA-256 برطرف می‌کند و برای قفل‌های کوتاه Windows/Antivirus نیز Retry دارد.
نسخه 4.8.14 آیکون پنجره و Taskbar را صریحاً از آیکون داخلی MobileConnector.exe می‌گیرد تا با EXE، Shortcut و Setup یکسان باشد.
نسخه 4.8.15 دکمه تنظیمات را مستقیماً به صفحه اصلی Smart Connect اضافه می‌کند تا تنظیمات بدون ورود به حالت پیشرفته در دسترس باشند.
نسخه 4.8.16 حالت کیفیت خودکار را برای اولویت‌دادن به روانی و پایداری اضافه می‌کند و سه حالت نمایش تمام‌صفحه حفظ تصویر، پرکردن بدون کشیدگی و کشیده را در دسترس می‌گذارد.
نسخه 4.8.17 صفحه تنظیمات را به کارت‌های مستقل و حرفه‌ای، انتخاب‌های تعاملی و سوییچ‌های مدرن بازطراحی می‌کند تا بخش‌ها سریع‌تر و واضح‌تر قابل فهم باشند.
نسخه 4.8.18 پنجره تنظیمات را قابل Minimize/Maximize می‌کند، گزینه انتخاب‌شده را با علامت واضح‌تر نشان می‌دهد و عنوان‌های کیفیت دستی را فارسی می‌کند.
نسخه 4.8.19 مرز کامل و Accent واضح برای انتخاب‌های چندحالته اضافه می‌کند و ورودی‌های عددی خام را با کنترل‌های حرفه‌ای −/＋ جایگزین می‌کند.
نسخه 4.8.20 خط پررنگ زیر انتخاب‌ها را حذف می‌کند و تنظیمات دستی کیفیت را به سه ردیف خوانا با عنوان کامل و کنترل عددی یکپارچه و بزرگ‌تر بازطراحی می‌کند.

SHA-256 MobileConnector.exe:
$hash
"@ | Set-Content -LiteralPath (Join-Path $ReleaseDir 'README-FA.txt') -Encoding UTF8
$hash | Set-Content -LiteralPath (Join-Path $ReleaseDir 'MobileConnector.exe.sha256.txt') -Encoding ASCII

if (Test-Path $ZipPath) { Remove-Item -Force $ZipPath }
Compress-Archive -Path (Join-Path $ReleaseDir '*') -DestinationPath $ZipPath -CompressionLevel Optimal
Write-Host "Portable release ready: $ZipPath" -ForegroundColor Green