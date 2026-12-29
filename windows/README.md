# KeyPanel Windows Companion

A portable .NET 8 console receiver (no installer or desktop UI). It receives commands from the Android app over the same private Wi-Fi network.

## Build
Install the .NET 8 SDK and run:

```powershell
dotnet publish .\KeyPanel.Companion\KeyPanel.Companion.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

GitHub Actions also builds this executable and publishes it as the `keypanel-windows-companion` artifact.

## Run and pair
1. Run `KeyPanel.Companion.exe`. It prints a six-digit PIN.
2. Find the PC's private IPv4 address using `ipconfig`.
3. Enter the IP and PIN in the Android app's connection panel.
4. Allow the receiver through Windows Firewall on Private networks only.
5. Keep the receiver running.

The receiver uses WebSocket on TCP port 8765 and PIN challenge authentication. Use only on a trusted private LAN; do not forward the port to the internet. This initial version supports keyboard input, mouse movement/click/scroll, media keys, and CPU/RAM telemetry on the receiver side. GPU readings, Android live telemetry display, automatic discovery, and encrypted TLS transport remain follow-up work.
