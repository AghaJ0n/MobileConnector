# Driver Bank v1.6.0

MobileConnector uses USB VID/PID metadata to detect Android devices and selects only verified OEM repair paths.

## Runtime elevation model

The Windows Setup runs once with administrator privileges and installs `MobileConnectorDriverBroker` as a restricted LocalSystem service. The desktop application itself remains non-elevated. For known Google, Samsung, and Xiaomi phones, the application sends only a predefined repair control to the broker; it cannot pass an arbitrary command, URL, executable, or file path to SYSTEM.

This removes the second UAC prompt during normal driver repair. Google and Xiaomi are installed from pinned signed INF packages through Windows Driver Store. Samsung's pinned official NSIS package is verified and run silently by the broker, so its OEM wizard is not shown to the desktop user.

## Safety rules

Every direct package is pinned by SHA-256 and must pass Windows signature validation before installation. Unknown, modified, unsigned, generic chipset, Qualcomm EDL, MediaTek preloader, flashing, diagnostic, modem, and other non-ADB drivers are never auto-installed.

The broad vendor catalog remains detection/support-routing metadata. Brands without an approved direct package are routed to their official support source instead of receiving a guessed driver.

## Updating the bank

When adding a new OEM package, record its official source, SHA-256, Windows signature publisher, supported hardware IDs, installation method, and redistribution status. Prefer signed INF installation. A GUI installer may be accepted only when it has a documented/reliable silent mode and is executed by the broker after package verification.
