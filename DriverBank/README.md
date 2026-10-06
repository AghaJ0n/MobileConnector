# MobileConnector Driver Bank v1.2.0

This bank is used by MobileConnector to identify Android USB devices from Windows PnP VID/PID information and to select only a matching approved driver package.

Tier 1 targets Samsung Galaxy, Xiaomi/Redmi/POCO, Google Pixel, Motorola Moto/Edge/Razr, Huawei P/Mate/Nova and OPPO Reno/Find/A. Additional vendors can be added later without changing the matching engine.

Only driver packages with valid Windows signatures and explicit redistribution approval may be placed under `DriverBank/packages`. Restricted OEM drivers remain metadata-only. MobileConnector never disables Windows driver-signature enforcement and never installs unsigned driver packages.

The generated `detection-catalog.json` contains historical hardware-ID hints for device recognition only. Those IDs are not themselves a driver package and are not proof that an old reference driver is suitable for current Windows.
