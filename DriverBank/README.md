# MobileConnector Driver Bank

Driver Bank v1.3.0 detects Android USB devices by VID/PID and keeps driver handling selective: it never preinstalls a pile of OEM drivers.

## v1.3.0

Samsung and Xiaomi/Redmi/POCO now have a verified **direct OEM acquisition** path.

- Samsung: official Android USB Driver v1.9.5.0. The package is downloaded from Samsung only after user approval, checked against a pinned SHA-256, checked for a valid Samsung Authenticode signature, then cached locally.
- Xiaomi: official Mi Unlock 7.6.727.43 archive. The archive SHA-256 is pinned; `MiUsbDriver.exe` is extracted, its SHA-256 is pinned, its Authenticode signature is validated, and only then it can be launched. The package is cached locally after the first download.
- Because redistribution rights for these OEM packages are restrictive or unclear, their binaries are **not embedded in MobileConnector Setup**. The user's machine obtains them directly from the OEM source. Once cached, later repair/reinstall can work without another download.

Verified on Windows Server 2025 CI on 2026-10-06:

- Samsung package SHA-256: `0ecc9e47d836a7cff7215ec9cdf33dc7f3e416a7d5ededad522b978b2eb84a20`
- Samsung signer: `Samsung Electronics CO., LTD.`
- Xiaomi archive SHA-256: `99a3cd6186a9135c319652556cfb8c176743844af1b63070b81f9f4919d064b0`
- Xiaomi `MiUsbDriver.exe` SHA-256: `c2e5ed7ddc85312608b3cd53fdf812fe11277718f3ea62a9d2ca9ba8c42309df`
- Xiaomi signer: `北京小米智能科技有限公司`

## Detection order

1. Exact Windows PnP hardware ID (`VID` + `PID` + interface when available).
2. Known OEM vendor ID.
3. Suitable driver already present in Windows Driver Store.
4. A redistribution-approved signed offline package, when available.
5. A previously verified OEM package already cached by the user.
6. A verified direct download from the official OEM source after explicit approval.
7. Windows Update / official OEM page fallback.

Qualcomm and MediaTek chipset VIDs are fallback-only and never override a known OEM match.

## Security rules

MobileConnector does not disable driver-signature enforcement, does not install a custom trusted root certificate, and does not accept the old unsigned Universal ADB package for shipping. Direct OEM downloads must match the pinned package/installer hashes and have a valid expected Authenticode signer before launch.

## Next expansion

Motorola, OPPO/OnePlus, Huawei, vivo/realme and Sony remain metadata-only until a current official acquisition path and signature policy are verified.
