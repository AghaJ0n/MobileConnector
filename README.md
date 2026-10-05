# MobileConnector

ابزار ویندوز برای اتصال، نمایش و کنترل گوشی Android از طریق **USB** یا **Wi‑Fi** با استفاده از **ADB** و **scrcpy**.

> این مخزن سورس پروژه را نگه می‌دارد. فایل‌های Runtime دانلودشده، خروجی Build، Cache و لاگ‌ها عمداً وارد Git نمی‌شوند.

## قابلیت‌ها

- اتصال Android با USB و ADB
- اتصال بی‌سیم و Pairing در Android 11+
- نمایش و کنترل گوشی با scrcpy
- اتصال مجدد به آخرین دستگاه
- تنظیم کیفیت تصویر، FPS و Bitrate
- پروفایل‌های کنترل موس و کیبورد
- Diagnostics برای ADB / scrcpy / دستگاه‌ها
- خروج از Fullscreen با `Esc`
- Launcher یک‌کلیکی برای آماده‌سازی و اجرای برنامه

## ساختار پروژه

```text
MobileConnector/
├─ Source/                 # سورس WinForms/.NET
├─ Launcher-Source/        # سورس لانچر Windows
├─ Build-Once.ps1          # آماده‌سازی اجرای محلی
├─ Build-Release.ps1       # ساخت Release
├─ MAKE-PORTABLE.cmd       # ساخت نسخه قابل‌حمل
├─ MobileConnector.ico
├─ MobileConnector.png
└─ README.md
```

## Runtime مربوط به scrcpy

فایل‌های باینری scrcpy و ADB داخل Git نگهداری نمی‌شوند. اسکریپت Build باید Runtime رسمی scrcpy را دریافت و بررسی کند و سپس برای Build/Release استفاده کند.

مسیر زیر در Git فقط باید فایل راهنما داشته باشد:

```text
Source/MobileConnector/Assets/scrcpy/
```

## Build

پروژه اصلی برای Windows و `.NET 8` است. پس از Import کامل سورس، جزئیات Build و Release در همین README تکمیل می‌شود.

## وضعیت Repository

Repository در حال آماده‌سازی اولیه و انتقال سورس از نسخه محلی پروژه است.
