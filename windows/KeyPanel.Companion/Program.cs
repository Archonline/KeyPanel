using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Diagnostics;

const int Port = 8765;
var pin = Environment.GetEnvironmentVariable("KEYPANEL_PIN");
if (string.IsNullOrWhiteSpace(pin)) pin = Random.Shared.Next(100000, 999999).ToString();
Console.Title = "KeyPanel Windows Companion";
Console.WriteLine("KEYPANEL WINDOWS COMPANION");
Console.WriteLine("--------------------------");
Console.WriteLine($"Pairing PIN: {pin}");
Console.WriteLine($"Listening on port {Port}. Keep this window open.");
Console.WriteLine("Allow KeyPanel through Windows Firewall on Private networks only.");
Console.WriteLine("Press Ctrl+C to stop.");

using var listener = new HttpListener();
listener.Prefixes.Add($"http://+:{Port}/keypanel/");
try { listener.Start(); }
catch (HttpListenerException ex) {
    Console.Error.WriteLine($"Could not start receiver: {ex.Message}");
    Console.Error.WriteLine("Try running the companion once as Administrator to register the HTTP URL reservation, or use the included setup script.");
    return;
}
while (listener.IsListening) {
    HttpListenerContext ctx;
    try { ctx = await listener.GetContextAsync(); } catch { break; }
    if (!ctx.Request.IsWebSocketRequest) { ctx.Response.StatusCode = 400; ctx.Response.Close(); continue; }
    _ = Handle(ctx, pin);
}

static async Task Handle(HttpListenerContext context, string pin) {
    WebSocket socket;
    try { socket = (await context.AcceptWebSocketAsync(null)).WebSocket; }
    catch { context.Response.Abort(); return; }
    using (socket) {
        var buffer = new byte[8192];
        var authenticated = false;
        while (socket.State == WebSocketState.Open) {
            WebSocketReceiveResult result;
            using var ms = new MemoryStream();
            do {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buffer, 0, result.Count);
                if (ms.Length > 65536) { await socket.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Message too large", CancellationToken.None); return; }
            } while (!result.EndOfMessage);
            try {
                using var doc = JsonDocument.Parse(ms.ToArray());
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
                if (!authenticated) {
                    authenticated = type == "auth" && root.TryGetProperty("pin", out var p) && p.GetString() == pin;
                    await Send(socket, new { type = authenticated ? "auth.ok" : "auth.error", message = authenticated ? "Paired" : "Invalid PIN" });
                    if (!authenticated) return;
                    continue;
                }
                if (type == "monitor.get") {
                    var memory = Native.Memory();
                    await Send(socket, new { type = "monitor", cpu = Native.Cpu(), ramUsedMb = memory.used, ramTotalMb = memory.total, gpu = (double?)null, gpuAvailable = false, host = Environment.MachineName });
                } else if (type == "key.tap") {
                    var key = root.GetProperty("key").GetString() ?? "";
                    if (key.Length > 32 || !Native.Key(key)) { await Send(socket, new { type = "error", message = "Unsupported key" }); continue; }
                    await Send(socket, new { type = "ok" });
                } else if (type == "mouse.move") {
                    Native.Move(root.GetProperty("dx").GetInt32(), root.GetProperty("dy").GetInt32());
                    await Send(socket, new { type = "ok" });
                } else if (type == "mouse.click") {
                    Native.Click(root.TryGetProperty("button", out var b) ? b.GetString() : "left");
                    await Send(socket, new { type = "ok" });
                } else if (type == "mouse.scroll") {
                    Native.Scroll(root.GetProperty("delta").GetInt32());
                    await Send(socket, new { type = "ok" });
                } else if (type == "media") {
                    var action = root.GetProperty("action").GetString() ?? "";
                    var vk = action switch { "playPause" => 0xB3, "next" => 0xB0, "previous" => 0xB1, "volumeUp" => 0xAF, "volumeDown" => 0xAE, "mute" => 0xAD, _ => 0 };
                    if (vk == 0) { await Send(socket, new { type = "error", message = "Unsupported media action" }); continue; }
                    Native.Media(vk); await Send(socket, new { type = "ok" });
                } else {
                    await Send(socket, new { type = "error", message = "Unknown command" });
                }
            } catch (Exception ex) { await Send(socket, new { type = "error", message = ex.Message }); }
        }
    }
}
static Task Send(WebSocket socket, object value) {
    var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
    return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
}

static class Native {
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
