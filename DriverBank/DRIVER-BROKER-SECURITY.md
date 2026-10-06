# Driver Broker Security Model

`MobileConnectorDriverBroker` is installed once by the elevated Windows Setup and runs as LocalSystem. Normal MobileConnector UI processes do not run elevated.

The broker accepts only four predefined service controls: auto repair, Google, Samsung, and Xiaomi. It does not accept command strings, arbitrary URLs, arbitrary executable paths, user-supplied INF paths, or generic chipset installation requests.

Before installing, the broker checks that the corresponding known USB vendor ID is physically present. It then reads the pinned package record shipped in Program Files, verifies the package SHA-256, verifies the signed CAT or Authenticode publisher, and uses only the approved installation mode.

This design removes runtime UAC prompts without turning the desktop app into a general privileged execution channel.
