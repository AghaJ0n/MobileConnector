# MobileConnector Driver Bank

This folder contains the offline Android USB/ADB driver catalog for MobileConnector.

## v1 goal

Cover the common phones first, then expand gradually without changing the matching engine.

Tier 1:
- Samsung Galaxy S / A / M / Note / Z
- Xiaomi / Redmi / POCO
- Google Pixel
- Motorola Moto G / Edge / Razr
- Huawei P / Mate / Nova
- OPPO Reno / Find / A

Tier 2:
- OnePlus numbered / Nord
- realme GT / Number / C
- vivo V / Y / X
- Sony Xperia
- ZTE / nubia
- LG and HTC legacy Android devices

## How matching works

1. Exact Windows PnP hardware ID (`VID` + `PID` + interface when available).
2. Known OEM vendor ID.
3. A suitable driver already present in the Windows Driver Store.
4. A verified bundled OEM package when redistribution is permitted.
5. The verified bundled Universal ADB fallback.
6. Windows Update / manual OEM package as the final fallback.

Qualcomm and MediaTek chipset VIDs are fallback-only and never override a known OEM match.

## Offline fallback package

Driver Bank v1.1.0 builds an offline fallback from the open-source **UniversalAdbDriver** project by Koushik Dutta / ClockworkMod, pinned to commit:

`dd8acf4c1e62cc982d3fabaa380abf413640d4f1`

The project is licensed under Apache-2.0. The bank builder copies the driver's `usb_driver` package, parses the exact supported hardware IDs from `android_winusb.inf`, validates the Windows catalog signatures, generates per-file SHA-256 hashes, and creates a lock file. If the catalog signature check fails, the bank build fails instead of shipping the driver.

Run on Windows:

`./DriverBank/Build-OfflineBank.ps1`

Output:

`MobileConnector-DriverBank-v1.1.0.zip`

The generated bank contains `bank.lock.json`, `hardware-ids.json`, signature metadata, SHA-256 metadata, the Apache license, and the offline driver files.

## OEM packages

The manifest also tracks official OEM sources. An OEM binary is **not** bundled unless redistribution terms are clearly compatible with shipping it inside MobileConnector. For example, the Google SDK license restricts redistribution, and Samsung's developer EULA grants limited end-user use rather than a general redistribution right. Those entries remain metadata-only for now.

This keeps the first offline bank useful without silently bundling proprietary driver installers whose redistribution rights are unclear.
