# KeyPanel Windows Companion

A portable Windows system-tray receiver. It runs without a desktop window and exposes its commands to the Android KeyPanel app over your trusted private Wi-Fi network.

## System tray
Launch `KeyPanel.Companion.exe`. The KeyPanel icon appears in the Windows notification area (click the ^ hidden-icons arrow if it is not visible). Right-click it for:
- **Show pairing PIN** — display the six-digit PIN.
- **Copy pairing PIN** — copy it to the clipboard.
- **Connection help** — view connection instructions.
- **Exit KeyPanel Companion** — stop the receiver.

Double-click the tray icon to show the pairing PIN. Keep the process running while connected.

## Fixing receiver startup errors

If Windows reports **Access is denied** when the receiver starts, close KeyPanel Companion, then right-click `KeyPanel.Companion\\Install-KeyPanel-Receiver.ps1` and choose **Run with PowerShell**. Approve the administrator prompt. The script creates the HTTP URL reservation for port 8765 and a Windows Firewall rule restricted to the **Private** network profile. Restart `KeyPanel.Companion.exe` afterward.

If the error says the address or port is already in use, close any other KeyPanel Companion instance first. To identify the process using the port, run this in PowerShell:

```powershell
Get-NetTCPConnection -LocalPort 8765 -State Listen | Select-Object LocalAddress,LocalPort,OwningProcess
Get-Process -Id (Get-NetTCPConnection -LocalPort 8765 -State Listen).OwningProcess
```

Do not expose port 8765 to the public internet.

## Pairing
1. Connect the Windows PC and Android phone to the same private Wi-Fi network.
2. Start the companion and use the tray menu to show its PIN.
3. Find the PC's IPv4 address using `ipconfig`.
4. Enter the IP address and PIN in KeyPanel on Android.
5. Allow the app through Windows Firewall on Private networks only.

The receiver listens on TCP port 8765 using WebSocket. Do not expose this port to the public internet. The initial version supports keyboard input, mouse movement/click/scroll, media keys, and CPU/RAM telemetry. GPU readings, automatic PC discovery, and encrypted TLS transport remain future work.

## Build
GitHub Actions publishes the portable executable as the `keypanel-windows-companion` artifact. To build locally, install .NET 8 SDK and run:

```powershell
dotnet publish .\KeyPanel.Companion\KeyPanel.Companion.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

