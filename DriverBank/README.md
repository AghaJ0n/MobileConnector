# MobileConnector Driver Bank

This folder is the offline-driver catalog for MobileConnector.

## Goal

Detect the connected Android device from Windows PnP hardware IDs, choose the most specific matching OEM driver package, and install only that package when ADB is unavailable because the Windows USB driver is missing or incorrect.

## v1 coverage strategy

The first release intentionally targets common devices instead of trying to cover every Android model.

Tier 1:
- Samsung Galaxy S / A / M / Note / Z
- Xiaomi / Redmi / POCO
- Google Pixel
- Motorola Moto G / Edge / Razr
- Huawei P / Mate / Nova
- OPPO Reno / Find / A

Tier 2 expansion:
- OnePlus numbered / Nord
- realme GT / Number / C
- vivo V / Y / X
- Sony Xperia
- ZTE / nubia
- LG and HTC legacy Android devices

New OEM packages and exact model mappings can be added later without changing the matching engine.

## Matching order

1. Exact hardware ID match (`VID` + `PID`) when present.
2. OEM USB Vendor ID (`VID`).
3. Existing Windows Driver Store package.
4. Windows Update fallback.
5. Manual OEM package only when MobileConnector has a verified package entry.

Chipset VIDs such as Qualcomm and MediaTek are fallback-only and must never override a known OEM match.

## Offline package layout

When a package is legally redistributable and has been verified, place it under:

`DriverBank/packages/<package-id>/<version>/`

Each bundled package must have:

- original signed driver files or original signed OEM installer;
- SHA-256 recorded in `manifest.json`;
- publisher/signature metadata;
- supported Windows architectures;
- license/redistribution evidence;
- silent-install command only if officially supported.

## Important rule

Do **not** copy arbitrary driver downloads into the product. A package is eligible for offline bundling only after its source, signature, hash, and redistribution terms are verified. Entries marked `review-required`, `source-and-license-pending`, or `not-bundled-license-restriction` are catalog entries only and must not be shipped as binaries.

## Initial VID catalog

The initial vendor IDs are based on Android/AOSP's historical ADB USB vendor table and OEM links from Android's OEM USB-driver documentation. This catalog is intentionally conservative; exact PID/device mappings will be added from signed INF files as packages are verified.
