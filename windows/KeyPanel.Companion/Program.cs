using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;

internal static class Program
{
    private const int Port = 8765;
    private static string _pin = "";
    private static HttpListener? _listener;
    private static NotifyIcon? _tray;
    private static ToolStripMenuItem? _statusItem;
    private static CancellationTokenSource _shutdown = new();

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        _pin = Environment.GetEnvironmentVariable("KEYPANEL_PIN");
        if (string.IsNullOrWhiteSpace(_pin)) _pin = Random.Shared.Next(100000, 999999).ToString();

        var menu = new ContextMenuStrip();
        _statusItem = new ToolStripMenuItem("Status: Starting…") { Enabled = false };
        var showPin = new ToolStripMenuItem("Show pairing PIN", null, (_, _) => ShowPin());
        var copyPin = new ToolStripMenuItem("Copy pairing PIN", null, (_, _) => { Clipboard.SetText(_pin); _tray!.ShowBalloonTip(1800, "KeyPanel", "Pairing PIN copied.", ToolTipIcon.Info); });
        var openFirewall = new ToolStripMenuItem("Connection help", null, (_, _) => MessageBox.Show(
            "1. Connect your phone and PC to the same private Wi-Fi network.\\n2. Enter the PC IPv4 address and the pairing PIN in KeyPanel.\\n3. Allow KeyPanel through Windows Firewall on Private networks only.\\n\\nReceiver port: " + Port,
            "KeyPanel connection help", MessageBoxButtons.OK, MessageBoxIcon.Information));
        var lockPc = new ToolStripMenuItem("Lock Windows", null, (_, _) => Native.Lock());
        var taskManager = new ToolStripMenuItem("Open Task Manager", null, (_, _) => Native.Launch("taskmgr.exe"));
        var explorer = new ToolStripMenuItem("Open File Explorer", null, (_, _) => Native.Launch("explorer.exe"));
        var notepad = new ToolStripMenuItem("Open Notepad", null, (_, _) => Native.Launch("notepad.exe"));
        var calculator = new ToolStripMenuItem("Open Calculator", null, (_, _) => Native.Launch("calc.exe"));
        var exit = new ToolStripMenuItem("Exit KeyPanel Companion", null, (_, _) => ExitApp());
        menu.Items.AddRange(new ToolStripItem[] { _statusItem, new ToolStripSeparator(), showPin, copyPin, openFirewall, new ToolStripSeparator(), lockPc, taskManager, explorer, notepad, calculator, new ToolStripSeparator(), exit });

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "KeyPanel Companion — starting",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => ShowPin();
        Application.ApplicationExit += (_, _) => StopReceiver();
        StartReceiver();
        Application.Run();
    }

    private static void ShowPin() => MessageBox.Show(
        "Pair your Android KeyPanel app using this six-digit PIN:\\n\\n" + _pin + "\\n\\nKeep this PIN private. Use KeyPanel only on your trusted local network.",
        "KeyPanel pairing PIN", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private static void SetStatus(string message)
    {
        if (_tray is null) return;
        if (_tray.ContextMenuStrip is { InvokeRequired: true } menu)
        {
            try { menu.BeginInvoke((Action)(() => SetStatus(message))); } catch (InvalidOperationException) { }
            return;
        }
        _tray.Text = message.Length > 63 ? message[..63] : message;
        if (_statusItem is not null) _statusItem.Text = message;
    }

    private static void StartReceiver()
    {
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{Port}/keypanel/");
        try
        {
            _listener.Start();
            SetStatus($"KeyPanel Companion — listening on port {Port}");
            _tray!.ShowBalloonTip(2500, "KeyPanel Companion", "Running in the system tray. Right-click for pairing options.", ToolTipIcon.Info);
            _ = AcceptLoop();
        }
        catch (HttpListenerException ex)
        {
            SetStatus("KeyPanel Companion — receiver failed to start");
            var detail = ex.NativeErrorCode switch
            {
                5 => "Windows denied permission to register the HTTP listener. Close KeyPanel Companion, then right-click Install-KeyPanel-Receiver.ps1 and choose Run with PowerShell (approve the administrator prompt). This creates the port reservation and a Private-network-only firewall rule.",
                183 or 10048 => "TCP port 8765 is already in use. Close the other KeyPanel Companion instance or identify and stop the program using port 8765, then restart this app.",
                _ => ex.Message + Environment.NewLine + "Run Install-KeyPanel-Receiver.ps1 as administrator, and check whether another program is using TCP port 8765."
            };
            MessageBox.Show(
                "The KeyPanel network receiver could not start." + Environment.NewLine + Environment.NewLine +
                detail + Environment.NewLine + Environment.NewLine +
                "Windows error code: " + ex.NativeErrorCode + Environment.NewLine +
                "The tray app will remain open, but Android cannot connect until the receiver starts.",
                "KeyPanel receiver error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static async Task AcceptLoop()
    {
        while (_listener?.IsListening == true && !_shutdown.IsCancellationRequested)
        {
            try
            {
                var context = await _listener.GetContextAsync();
                if (!context.Request.IsWebSocketRequest) { context.Response.StatusCode = 400; context.Response.Close(); continue; }
                _ = Handle(context, _pin);
            }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
        }
    }

    private static async Task Handle(HttpListenerContext context, string pin)
    {
        WebSocket socket;
        try { socket = (await context.AcceptWebSocketAsync(null)).WebSocket; }
        catch { context.Response.Abort(); return; }
        using (socket)
        {
            var buffer = new byte[8192];
            var authenticated = false;
            while (socket.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buffer, 0, result.Count);
                    if (ms.Length > 65536) { await socket.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Message too large", CancellationToken.None); return; }
                } while (!result.EndOfMessage);
                try
                {
                    using var doc = JsonDocument.Parse(ms.ToArray());
                    var root = doc.RootElement;
                    var type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
                    if (!authenticated)
                    {
                        authenticated = type == "auth" && root.TryGetProperty("pin", out var p) && p.GetString() == pin;
                        await Send(socket, new { type = authenticated ? "auth.ok" : "auth.error", message = authenticated ? "Paired" : "Invalid PIN" });
                        if (!authenticated) return;
                        SetStatus("KeyPanel Companion — connected to phone");
                        continue;
                    }
                    if (type == "pc.lock") { Native.Lock(); await Send(socket, new { type = "ok" }); }
                    else if (type == "pc.taskManager") { Native.Launch("taskmgr.exe"); await Send(socket, new { type = "ok" }); }
                    else if (type == "pc.explorer") { Native.Launch("explorer.exe"); await Send(socket, new { type = "ok" }); }
                    else if (type == "app.launch")
                    {
                        var app = root.GetProperty("app").GetString() ?? "";
                        var executable = app switch { "notepad" => "notepad.exe", "calculator" => "calc.exe", "paint" => "mspaint.exe", "settings" => "ms-settings:", _ => "" };
                        if (executable.Length == 0) { await Send(socket, new { type = "error", message = "App is not on the approved launch list" }); continue; }
                        Native.Launch(executable); await Send(socket, new { type = "ok" });
                    }
                    else if (type == "monitor.get")
                    {
                        var memory = Native.Memory();
                        await Send(socket, new { type = "monitor", cpu = Native.Cpu(), ramUsedMb = memory.used, ramTotalMb = memory.total, gpu = (double?)null, gpuAvailable = false, host = Environment.MachineName });
                    }
                    else if (type == "key.tap")
                    {
                        var key = root.GetProperty("key").GetString() ?? "";
                        if (key.Length > 32 || !Native.Key(key)) { await Send(socket, new { type = "error", message = "Unsupported key" }); continue; }
                        await Send(socket, new { type = "ok" });
                    }
                    else if (type == "mouse.move") { Native.Move(root.GetProperty("dx").GetInt32(), root.GetProperty("dy").GetInt32()); await Send(socket, new { type = "ok" }); }
                    else if (type == "mouse.click") { Native.Click(root.TryGetProperty("button", out var b) ? b.GetString() : "left"); await Send(socket, new { type = "ok" }); }
                    else if (type == "mouse.scroll") { Native.Scroll(root.GetProperty("delta").GetInt32()); await Send(socket, new { type = "ok" }); }
                    else if (type == "media")
                    {
                        var action = root.GetProperty("action").GetString() ?? "";
                        var vk = action switch { "playPause" => 0xB3, "next" => 0xB0, "previous" => 0xB1, "volumeUp" => 0xAF, "volumeDown" => 0xAE, "mute" => 0xAD, _ => 0 };
                        if (vk == 0) { await Send(socket, new { type = "error", message = "Unsupported media action" }); continue; }
                        Native.Media(vk); await Send(socket, new { type = "ok" });
                    }
                    else await Send(socket, new { type = "error", message = "Unknown command" });
                }
                catch (Exception ex) { await Send(socket, new { type = "error", message = ex.Message }); }
            }
            SetStatus("KeyPanel Companion — listening for phone");
        }
    }

    private static Task Send(WebSocket socket, object value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static void ExitApp()
    {
        StopReceiver();
        Application.Exit();
    }

    private static void StopReceiver()
    {
        _shutdown.Cancel();
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
    }
}

static class Native {
    [DllImport("user32.dll", SetLastError=true)] static extern bool LockWorkStation();
    public static void Lock() => LockWorkStation();
    public static void Launch(string target) { var allowed = new[] { "taskmgr.exe", "explorer.exe", "notepad.exe", "calc.exe", "mspaint.exe", "ms-settings:" }; if (!allowed.Contains(target, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Launch target is not approved."); Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }

    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion U; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx,dy; public uint mouseData,dwFlags,time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk,wScan; public uint dwFlags,time; public IntPtr extra; }
    [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Auto)] struct MEMORYSTATUSEX { public uint dwLength,dwMemoryLoad; public ulong ullTotalPhys,ullAvailPhys,ullTotalPageFile,ullAvailPageFile,ullTotalVirtual,ullAvailVirtual,ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll", CharSet=CharSet.Auto, SetLastError=true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle,out FILETIME kernel,out FILETIME user);
    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint low,high; public ulong Value => ((ulong)high<<32)|low; }
    static ulong lastIdle,lastTotal;
    public static (long used,long total) Memory() { var s=new MEMORYSTATUSEX { dwLength=(uint)Marshal.SizeOf<MEMORYSTATUSEX>() }; GlobalMemoryStatusEx(ref s); return ((long)((s.ullTotalPhys-s.ullAvailPhys)/1048576),(long)(s.ullTotalPhys/1048576)); }
    public static double? Cpu() { if (!GetSystemTimes(out var i,out var k,out var u)) return null; var idle=i.Value; var total=k.Value+u.Value; var dTotal=total-lastTotal; var dIdle=idle-lastIdle; lastTotal=total; lastIdle=idle; return dTotal==0?null:Math.Round(100.0*(dTotal-dIdle)/dTotal,1); }
    static void KeyEvent(ushort vk,bool up=false) { var x=new INPUT { type=1, U=new InputUnion { ki=new KEYBDINPUT { wVk=vk,dwFlags=up?2u:0u } } }; SendInput(1,new[]{x},Marshal.SizeOf<INPUT>()); }
    public static bool Key(string key) { ushort vk=key.ToUpperInvariant() switch { "ENTER"=>0x0D,"BACKSPACE"=>0x08,"TAB"=>0x09,"ESC"=>0x1B,"SPACE"=>0x20,"UP"=>0x26,"DOWN"=>0x28,"LEFT"=>0x25,"RIGHT"=>0x27,"NUMLOCK"=>0x90,"+"=>0xBB,"-"=>0xBD,"*"=>0x6A,"/"=>0x6F,"."=>0x6E, _ when key.Length==1 && char.IsAsciiLetterOrDigit(key[0]) => (ushort)char.ToUpperInvariant(key[0]), _=> (ushort)0 }; if(vk==0)return false; KeyEvent(vk); KeyEvent(vk,true); return true; }
    public static void Media(int vk) { KeyEvent((ushort)vk); KeyEvent((ushort)vk,true); }
    public static void Move(int dx,int dy) { GetCursorPos(out var p); SetCursorPos(Math.Clamp(p.X+dx,-10000,10000),Math.Clamp(p.Y+dy,-10000,10000)); }
    static void Mouse(uint flag,int data=0) { var x=new INPUT { type=0,U=new InputUnion { mi=new MOUSEINPUT { dwFlags=flag,mouseData=(uint)data } } }; SendInput(1,new[]{x},Marshal.SizeOf<INPUT>()); }
    public static void Click(string? b) { var (down,up)=b=="right"?(8u,16u):(2u,4u); Mouse(down); Mouse(up); }
    public static void Scroll(int d) => Mouse(0x0800,d);
}
