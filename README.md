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


## Recent Web App features

- **Music visualizer:** choose Winamp bars, mirror spectrum, pulse rings, or waveform animation in Media Center. The visualizer activates when Windows reports active playback; it is a visual playback-state animation, not a captured audio-frequency spectrum.
- **Custom animation library:** in Connection Settings → Display, import GIF, WebP, PNG, or JPG files up to 12 MB, then select **Use** to make one the standby background. Files are stored in that browser's IndexedDB library.
- **Device dashboard:** System Monitor now begins with a live summary of the paired Windows host, CPU load, RAM use, reported peripheral battery devices, and active network adapters.

The browser animation library is local to each browser profile. It does not yet synchronize files between the Windows Companion and the native Android app.
