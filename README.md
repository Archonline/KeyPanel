# KeyPanel 2.0

Android control deck with a portable Windows receiver.

## Build artifacts
GitHub Actions builds both the Android debug APK and the portable Windows companion on every push to main. Download `keypanel-debug-apk` and `keypanel-windows-companion` from the same successful workflow run.

## Connect
1. Start `KeyPanel.Companion.exe` on Windows. It prints a six-digit pairing PIN.
2. Find the PC's IPv4 address with `ipconfig`.
3. On Android, enter the IPv4 address and PIN in the connection panel and tap Connect.
4. Allow the app through Windows Firewall on Private networks only. Keep the companion running.

The receiver currently supports authenticated LAN keyboard input, mouse movement/click/scroll, media keys, and basic CPU/RAM telemetry. GPU readings are unavailable in this first implementation. Use only on a trusted private network; do not expose port 8765 to the internet. See `windows/README.md` for build details.
