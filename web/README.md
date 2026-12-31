# KeyPanel Web

Responsive browser control deck for the existing KeyPanel Windows Companion protocol.

## Current features

- Responsive portrait and landscape layouts with touch-first navigation.
- Macro deck for Explorer, Task Manager, Notepad, Calculator, Paint, media and lock actions.
- PIN pairing to the Windows Companion over WebSocket.
- Virtual numpad, touchpad mouse, mouse buttons and scroll.
- Live CPU/RAM telemetry.
- Local macro tile order persistence.
- Web app manifest and service worker foundation.

## Run with Windows Companion (recommended)

The Windows Companion now bundles the web client and starts its HTTP host automatically when the companion launches. No separate Python command or static server is needed.

1. Run `Install-KeyPanel-Receiver.ps1` once as administrator to reserve the listener URLs and add Private-network firewall rules for TCP 8765 (control receiver) and TCP 8080 (web app).
2. Open `KeyPanel.Companion.exe`.
3. On the PC, open `http://localhost:8080`, or choose **Open KeyPanel Web App** from the companion tray menu.
4. On your phone on the same trusted local network, open `http://<WINDOWS-PC-IP>:8080`.
5. In KeyPanel Web, enter the Windows PC IPv4 address and the six-digit PIN shown by the companion.

The companion serves the bundled web files on TCP 8080 and accepts authenticated control commands on TCP 8765. Both services stop when the companion exits.

## Development-only alternative

To preview web changes without rebuilding the companion, run `py -m http.server 8080 --directory web` from the repository root. Stop the standalone server before launching the companion to avoid a port conflict.

In KeyPanel Web, enter the Windows PC's IPv4 address and the six-digit PIN shown by KeyPanel Companion. The browser connects directly to `ws://<host>:8765/keypanel/` and uses the existing `auth`, `pc.*`, `app.launch`, `media`, `key.tap`, `mouse.*`, and `monitor.get` message types.

## Important limitations

- This first web client uses the existing plain WebSocket receiver. Use it only on a trusted private LAN. Do not expose port 8765 to the internet.
- Browsers block insecure `ws://` connections from HTTPS pages. Serve this initial client over local HTTP, not GitHub Pages/HTTPS. A public HTTPS deployment needs a secure WSS endpoint and stronger transport security.
- The current companion receiver accepts WebSocket upgrades only; this web folder is served separately by a static HTTP server. A later integration can host the web files from the Windows Companion.
- PWA installation/service-worker behavior on other devices requires a secure context (HTTPS or localhost). The manifest and service worker are included as a foundation, but remote-LAN HTTP is not treated as a secure context by most browsers.
- The receiver currently reports CPU and RAM; GPU telemetry is not available in this protocol implementation.

## Development notes

No framework or build step is required. The client is plain HTML, CSS and JavaScript and reuses the existing KeyPanel receiver protocol.
