# MobileConnector Driver Bank

This folder is the Android USB/ADB driver bank for MobileConnector.

## v1 coverage

Tier 1 targets the common families first:
- Samsung Galaxy S / A / M / Note / Z
- Xiaomi / Redmi / POCO
- Google Pixel
- Motorola Moto G / Edge / Razr
- Huawei P / Mate / Nova
- OPPO Reno / Find / A

Tier 2 expands to OnePlus, realme, vivo, Sony, ZTE, LG and HTC.

## Matching order

1. Exact Windows PnP hardware ID (`VID` + `PID` + interface when available).
2. Known OEM vendor ID.
3. A suitable driver already present in Windows Driver Store.
4. A verified signed OEM package bundled in the bank.
5. Windows Update or the official OEM source as the final fallback.

Qualcomm and MediaTek chipset VIDs are fallback-only and never override a known OEM match.

## Detection catalog

Driver Bank v1.2.0 adds `detection-catalog.json`. It is generated from the Apache-2.0 `android_winusb.inf` in the pinned UniversalAdbDriver source tree. Only VID/PID/interface metadata is used; the old driver binaries are not bundled or installed.

The catalog normalizes revision-specific IDs into stable match keys such as:

`USB\VID_04E8&PID_6860&MI_03`

This gives MobileConnector a much larger exact-ID recognition set while keeping unsafe legacy driver binaries out of the product. Every generated catalog records the source commit and SHA-256 in `bank.lock.json`.

## Security rule

A driver binary is accepted into the offline bank only when all of these are true:
- its INF references one or more catalog files;
- every referenced CAT has a `Valid` Windows Authenticode signature;
- its exact file SHA-256 inventory is recorded;
- USB hardware IDs are parsed from the actual INF files;
- redistribution approval/evidence has been reviewed explicitly.

`Import-SignedDriverPackage.ps1` enforces these checks when a new OEM package is added. `Validate-Bank.ps1` repeats the signature and hash checks for every bundled package before a bank archive is produced.

## Universal ADB evaluation

The open-source ClockworkMod/Koush UniversalAdbDriver was evaluated as a possible offline fallback. Its license is Apache-2.0, but both its source package and the published v1.0.0 MSI expose CAT files that Windows Server 2025 reports as `NotSigned`. For that reason its **driver binaries are not shipped** by MobileConnector. Its INF remains useful as open-source historical detection metadata.

We do not disable Windows driver-signature enforcement and we do not install a custom trusted root certificate to force old drivers onto a machine.

## OEM packages

`oem-sources.json` tracks the Tier 1 official sources and current redistribution status. Samsung and Google stay metadata-only because their current terms do not grant general redistribution rights. Motorola, Xiaomi, Huawei and OPPO stay metadata-only until a current signed package and redistribution permission are verified.

This means the bank can already identify many common devices safely, while actual driver binaries are added only when they pass both technical and redistribution checks.

## Build

On Windows run:

`./DriverBank/Validate-Bank.ps1`

then:

`./DriverBank/Build-OfflineBank.ps1`

The build creates:

`MobileConnector-DriverBank-v1.2.0.zip`

The archive contains the manifest, OEM source registry, generated detection catalog, validation/import tools, `bank.lock.json`, and every OEM package that has passed the signed-package importer. As more approved drivers are added, no matching-engine redesign is required.
