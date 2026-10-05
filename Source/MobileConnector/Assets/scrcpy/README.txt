This directory is intentionally kept free of scrcpy/ADB binaries in Git.

Build-Once.ps1 downloads the official scrcpy Windows runtime, verifies its SHA-256,
and copies the runtime files here before publishing MobileConnector.

Do not commit adb.exe, scrcpy.exe, scrcpy-server, DLLs, ZIP archives, or other downloaded runtime files.
