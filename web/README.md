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

## Run locally

From the repository root, start a static server:

```powershell
py -m http.server 8080 --directory web
```

Open `http://localhost:8080` on the Windows PC. On another device on the same trusted Wi-Fi, open `http://<WINDOWS-PC-IP>:8080`. Allow TCP 8080 through Windows Firewall on Private networks if prompted. Keep KeyPanel Companion running on TCP 8765.

In KeyPanel Web, enter the Windows PC's IPv4 address and the six-digit PIN shown by KeyPanel Companion. The browser connects directly to `ws://<host>:8765/keypanel/` and uses the existing `auth`, `pc.*`, `app.launch`, `media`, `key.tap`, `mouse.*`, and `monitor.get` message types.

## Important limitations

- This first web client uses the existing plain WebSocket receiver. Use it only on a trusted private LAN. Do not expose port 8765 to the internet.
- Browsers block insecure `ws://` connections from HTTPS pages. Serve this initial client over local HTTP, not GitHub Pages/HTTPS. A public HTTPS deployment needs a secure WSS endpoint and stronger transport security.
- The current companion receiver accepts WebSocket upgrades only; this web folder is served separately by a static HTTP server. A later integration can host the web files from the Windows Companion.
- PWA installation/service-worker behavior on other devices requires a secure context (HTTPS or localhost). The manifest and service worker are included as a foundation, but remote-LAN HTTP is not treated as a secure context by most browsers.
- The receiver currently reports CPU and RAM; GPU telemetry is not available in this protocol implementation.

## Development notes

No framework or build step is required. The client is plain HTML, CSS and JavaScript and reuses the existing KeyPanel receiver protocol.
