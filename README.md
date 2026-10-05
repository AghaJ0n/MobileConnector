# MobileConnector

![Build](https://github.com/AghaJ0n/MobileConnector/actions/workflows/build.yml/badge.svg)

**MobileConnector** یک برنامه Windows برای اتصال، نمایش و کنترل دستگاه Android از طریق **USB** یا **Wi‑Fi** است و از **ADB** و **scrcpy** استفاده می‌کند.

نسخه فعلی سورس: **v4.8.3**

> این Repository سورس پروژه را نگه می‌دارد. خروجی Build، Cache، لاگ‌ها و باینری‌های دانلودشده‌ی scrcpy/ADB عمداً داخل Git نگهداری نمی‌شوند.

## قابلیت‌ها

- اتصال Android از طریق USB / ADB
- اتصال بی‌سیم و Wireless Debugging / Pairing
- نمایش و کنترل گوشی با scrcpy
- یادآوری آخرین دستگاه و Reconnect
- تنظیم Max Size، Bitrate و FPS
- Fullscreen و خروج از Fullscreen با `Esc`
- تنظیم Turn Screen Off، Stay Awake و Audio
- پروفایل‌های موس و کیبورد
- Diagnostics برای ADB، scrcpy و وضعیت دستگاه
- Launcher یک‌کلیکی برای آماده‌سازی و اجرای برنامه

## تکنولوژی

- C# / WinForms
- .NET 8 (`net8.0-windows`)
- Windows x64
- ADB
- scrcpy 4.1

## اجرای سورس

برای Build محلی، **.NET 8 SDK** لازم است. در PowerShell از ریشه Repository اجرا کنید:

```powershell
.\Build-Once.ps1
```

این اسکریپت در صورت نیاز Runtime رسمی scrcpy 4.1 را دانلود می‌کند، SHA-256 آن را بررسی می‌کند، Runtime لازم را داخل پروژه قرار می‌دهد و برنامه را در پوشه `App` Publish می‌کند.

خروجی معمولی:

```text
App/MobileConnector.exe
```

## ساخت نسخه Portable

برای ساخت نسخه self-contained ویندوز x64:

```powershell
.\Build-Release.ps1
```

خروجی در مسیر زیر ساخته می‌شود:

```text
Release/MobileConnector-v4.8.3-win-x64-portable.zip
```

نسخه Portable برای اجرای عادی به نصب .NET SDK نیاز ندارد.

## scrcpy / ADB Runtime

فایل‌های باینری Runtime در Git Commit نمی‌شوند. `Build-Once.ps1` فایل رسمی زیر را دریافت می‌کند:

```text
scrcpy-win64-v4.1.zip
```

و قبل از استفاده SHA-256 آن را با مقدار مورد انتظار بررسی می‌کند. فایل‌های Runtime هنگام Build به‌عنوان Embedded Resource داخل برنامه قرار می‌گیرند.

پوشه زیر در Repository فقط فایل راهنما دارد:

```text
Source/MobileConnector/Assets/scrcpy/
```

## ساختار Repository

```text
MobileConnector/
├─ .github/workflows/
│  ├─ build.yml
│  └─ release.yml
├─ Source/
│  ├─ MobileConnector.sln
│  └─ MobileConnector/
│     ├─ Services/
│     ├─ Assets/scrcpy/
│     ├─ MainForm.cs
│     ├─ AppDialog.cs
│     ├─ AppSettings.cs
│     ├─ Program.cs
│     └─ MobileConnector.csproj
├─ Launcher-Source/
├─ Build-Once.ps1
├─ Build-Release.ps1
├─ MAKE-PORTABLE.cmd
├─ MobileConnector.ico
└─ MobileConnector.png
```

## GitHub Actions

Workflow **Build** روی Push به `main`، Pull Request و اجرای دستی، نسخه Portable را روی Windows می‌سازد و ZIP خروجی را به‌عنوان Artifact ذخیره می‌کند.

Workflow **Release** با Push کردن Tag نسخه اجرا می‌شود. Tag باید با Version پروژه یکی باشد؛ برای نسخه فعلی:

```powershell
git tag v4.8.3
git push origin v4.8.3
```

پس از Build موفق، GitHub Release ساخته می‌شود و ZIP Portable به Release پیوست می‌شود.

## فایل‌هایی که نباید Commit شوند

`.gitignore` از ورود مواردی مثل `bin/`, `obj/`, `App/`, `Release/`, `.first-run/`, لاگ‌ها و Runtime دانلودشده‌ی scrcpy/ADB جلوگیری می‌کند.

## مستندات فارسی

راهنماها و گزارش‌های تکمیلی پروژه در فایل‌های `*-FA.txt` داخل ریشه Repository قرار دارند.
