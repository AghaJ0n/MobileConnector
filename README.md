# MobileConnector — Smart Connect

<p align="center">
  <img src="./MobileConnector.png" alt="MobileConnector project icon by AghaJ0n" width="112">
</p>

<p align="center"><strong>Android screen mirroring and control for Windows</strong><br>
Smart Connect · AghaJ0n | MRR</p>

<p align="center">
  <a href="https://github.com/AghaJ0n/MobileConnector/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/AghaJ0n/MobileConnector?style=for-the-badge&color=C54B39&label=Latest%20release"></a>
  <a href="https://github.com/AghaJ0n/MobileConnector/actions/workflows/build.yml"><img alt="Build status" src="https://github.com/AghaJ0n/MobileConnector/actions/workflows/build.yml/badge.svg"></a>
  <a href="https://github.com/AghaJ0n/MobileConnector/releases"><img alt="Release asset downloads" src="https://img.shields.io/github/downloads/AghaJ0n/MobileConnector/total?style=for-the-badge&color=F6BC65"></a>
  <a href="https://github.com/AghaJ0n"><img alt="Developer AghaJ0n MRR" src="https://img.shields.io/badge/AghaJ0n-MRR-9B3444?style=for-the-badge"></a>
</p>

<p align="center">
  <a href="#english-overview">English</a> ·
  <a href="#persian-overview">فارسی</a> ·
  <a href="https://github.com/AghaJ0n/MobileConnector/releases">Download / دانلود</a> ·
  <a href="https://github.com/AghaJ0n/MobileConnector/issues">Feedback / گزارش ایراد</a>
</p>

## English overview

**MobileConnector — Smart Connect** is a Windows desktop application by **AghaJ0n (MRR)** for connecting, mirroring and controlling Android phones using USB or Wi-Fi. Built with C#, Windows Forms and .NET 8, it brings ADB and scrcpy together in a graphical interface for managing Android device connections.

### Main features

- Android screen mirroring and mouse/keyboard control from a Windows PC.
- USB connection through ADB and wireless connection with Android Wireless Debugging and pairing.
- Remember the last connected device and reconnect.
- Configurable maximum image size, video bitrate, frame rate (FPS), fullscreen, audio and screen power options.
- Mouse and keyboard profiles, plus ADB and scrcpy connection diagnostics.
- One-click launcher and a Windows x64 portable build option.

### Download and build

- [Latest published release](https://github.com/AghaJ0n/MobileConnector/releases/latest) — see available release assets and version information.
- [All releases](https://github.com/AghaJ0n/MobileConnector/releases)
- Build from source using the .NET 8 SDK and the PowerShell scripts documented below.
- Android debugging must be authorized on your own or an authorized device; wireless pairing requires a compatible Android device.

**Official repository:** [AghaJ0n/MobileConnector](https://github.com/AghaJ0n/MobileConnector)  
**Developer:** [AghaJ0n | MRR](https://github.com/AghaJ0n)

MobileConnector is a separate application built around ADB and scrcpy, not the upstream scrcpy project. See the [official scrcpy project](https://github.com/Genymobile/scrcpy) for upstream documentation.

## Persian overview

<div dir="rtl" align="right">
<h3>موبایل کانکتور — Smart Connect</h3>
<p>نرم‌افزار اتصال گوشی اندروید به کامپیوتر ویندوز، نمایش صفحه گوشی روی مانیتور و کنترل آن با ماوس و کیبورد از طریق کابل USB یا اتصال بی‌سیم Wi-Fi.</p>
<p>توسعه‌دهنده: <a href="https://github.com/AghaJ0n">آقاجون | MRR</a></p>
<p><strong><a href="https://github.com/AghaJ0n/MobileConnector/releases">دریافت نسخه‌های منتشرشده</a> · <a href="https://github.com/AghaJ0n/MobileConnector/issues">گزارش ایراد و پیشنهاد قابلیت</a></strong></p>
</div>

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
