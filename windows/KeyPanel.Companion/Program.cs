using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Net.NetworkInformation;
using System.Management;
using Windows.Media.Control;
using NAudio.Wave;

internal static class Program
{
    private const int Port = 8765;
    private const int WebPort = 18080;
    private static HttpListener? _webListener;
    private static string _webRoot = Path.Combine(AppContext.BaseDirectory, "web");
    private static string _pin = "";
    private static HttpListener? _listener;
    private static NotifyIcon? _tray;
    private static ToolStripMenuItem? _statusItem;
    private static CancellationTokenSource _shutdown = new();
    private static readonly Dictionary<string, string> _installedShortcuts = new(StringComparer.Ordinal);
    private sealed class AuthWindow { public int Failures; public DateTime LockedUntilUtc; public DateTime LastAttemptUtc; }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, AuthWindow> _authWindows = new();
    private static int _activeSockets;
    private const int MaxConcurrentSockets = 3;


    private static string LoadOrCreatePairingPin()
    {
        var configured = Environment.GetEnvironmentVariable("KEYPANEL_PIN");
        if (!string.IsNullOrWhiteSpace(configured) && System.Text.RegularExpressions.Regex.IsMatch(configured.Trim(), @"^\d{6}$"))
            return configured.Trim();

        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyPanel");
        var path = Path.Combine(directory, "pairing.pin");
        try
        {
            Directory.CreateDirectory(directory);
            if (File.Exists(path))
            {
                var saved = File.ReadAllText(path).Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(saved, @"^\d{6}$")) return saved;
            }
            var generated = Random.Shared.Next(100000, 999999).ToString();
            File.WriteAllText(path, generated);
            try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); } catch { }
            return generated;
        }
        catch
        {
            return Random.Shared.Next(100000, 999999).ToString();
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        // Restore the legacy LAN WebSocket transport (ws://) on TCP 8765.
        // This deliberately removes TLS certificate provisioning and the
        // administrator-only HTTP.sys URL reservation bootstrap.
        ApplicationConfiguration.Initialize();
        _pin = LoadOrCreatePairingPin();

        var menu = new ContextMenuStrip();
        var dashboard = new ToolStripMenuItem("Open Companion dashboard", null, (_, _) => ShowDashboard());
        _statusItem = new ToolStripMenuItem("Status: Starting…") { Enabled = false };
        var showPin = new ToolStripMenuItem("Show pairing PIN", null, (_, _) => ShowPin());
        var copyPin = new ToolStripMenuItem("Copy pairing PIN", null, (_, _) => { Clipboard.SetText(_pin); _tray!.ShowBalloonTip(1800, "KeyPanel", "Pairing PIN copied.", ToolTipIcon.Info); });
        var openFirewall = new ToolStripMenuItem("Connection help", null, (_, _) => MessageBox.Show(
            "1. Connect your phone and PC to the same trusted Wi-Fi network.\\n2. Enter the PC IPv4 address and six-digit pairing PIN in KeyPanel.\\n\\nLegacy receiver: ws://<PC-IP>:" + Port + "/keypanel/\\nKeep the Windows Companion running and allow it through Windows Firewall on Private networks.",
            "KeyPanel connection help", MessageBoxButtons.OK, MessageBoxIcon.Information));
        var lockPc = new ToolStripMenuItem("Lock Windows", null, (_, _) => Native.Lock());
        var taskManager = new ToolStripMenuItem("Open Task Manager", null, (_, _) => Native.Launch("taskmgr.exe"));
        var explorer = new ToolStripMenuItem("Open File Explorer", null, (_, _) => Native.Launch("explorer.exe"));
        var notepad = new ToolStripMenuItem("Open Notepad", null, (_, _) => Native.Launch("notepad.exe"));
        var calculator = new ToolStripMenuItem("Open Calculator", null, (_, _) => Native.Launch("calc.exe"));
        var exit = new ToolStripMenuItem("Exit KeyPanel Companion", null, (_, _) => ExitApp());
        menu.Items.AddRange(new ToolStripItem[] { _statusItem, dashboard, new ToolStripSeparator(), showPin, copyPin, openFirewall, new ToolStripSeparator(), lockPc, taskManager, explorer, notepad, calculator, new ToolStripSeparator(), exit });

        _tray = new NotifyIcon
        {
            Icon = CreateKeyPanelTrayIcon(),
            Text = "KeyPanel Companion — starting",
            ContextMenuStrip = menu,
            Visible = true
        };
        // A single left click opens the Companion dashboard. Right-click keeps the context menu.
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowDashboard(); };
        Application.ApplicationExit += (_, _) => StopReceiver();
        AudioSpectrum.Start();
        // The Web App and command receiver are one service: never leave a
        // dashboard running when the receiver failed to bind (or vice versa).
        if (!StartReceiver())
        {
            StopReceiver();
            return;
        }
        if (!StartWebAppServer())
        {
            StopReceiver();
            return;
        }
        Application.Run();
    }


    private static Icon CreateKeyPanelTrayIcon()
    {
        using var bitmap = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            using var path = new GraphicsPath();
            path.AddArc(2, 2, 28, 28, 180, 90);
            path.AddArc(2, 2, 28, 28, 270, 90);
            path.AddArc(2, 2, 28, 28, 0, 90);
            path.AddArc(2, 2, 28, 28, 90, 90);
            path.CloseFigure();
            using var background = new LinearGradientBrush(new Rectangle(2, 2, 28, 28),
                Color.FromArgb(105, 91, 255), Color.FromArgb(20, 174, 210), 45f);
            graphics.FillPath(background, path);
            using var inset = new Pen(Color.FromArgb(185, 255, 255, 255), 1.1f);
            graphics.DrawPath(inset, path);

            // Distinctive connected-key glyph, readable at notification-area size.
            using var glyph = new Pen(Color.White, 3.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            graphics.DrawLine(glyph, 10, 9, 10, 23);
            graphics.DrawLine(glyph, 10, 16, 21, 9);
            graphics.DrawLine(glyph, 14, 14, 22, 23);
            using var dot = new SolidBrush(Color.White);
            graphics.FillEllipse(dot, 6.7f, 6.7f, 3.2f, 3.2f);
        }
        var handle = bitmap.GetHicon();
        try { using var temporary = Icon.FromHandle(handle); return (Icon)temporary.Clone(); }
        finally { DestroyIcon(handle); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static Form? _dashboard;
    private static Label? _dashboardStatus;
    private static Label? _dashboardPin;
    private static void ShowDashboard()
    {
        if (_dashboard is not null && !_dashboard.IsDisposed) { _dashboard.Show(); _dashboard.WindowState = FormWindowState.Normal; _dashboard.Activate(); return; }
        var bg = Color.FromArgb(13, 16, 29);
        var panel = Color.FromArgb(24, 29, 48);
        var accent = Color.FromArgb(139, 124, 255);
        var form = new Form { Text = "KeyPanel Companion", Size = new Size(760, 560), MinimumSize = new Size(680, 500), StartPosition = FormStartPosition.CenterScreen, BackColor = bg, ForeColor = Color.FromArgb(235, 238, 250), Font = new Font("Segoe UI", 10), FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false };
        _dashboard = form;
        var title = new Label { Text = "KEYPANEL  /  WINDOWS COMPANION", ForeColor = Color.FromArgb(160, 169, 197), Font = new Font("Segoe UI", 9, FontStyle.Bold), Location = new Point(28, 24), AutoSize = true };
        var heading = new Label { Text = "Your desktop, connected.", ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 25), Location = new Point(26, 52), AutoSize = true };
        var subtitle = new Label { Text = "A tactile control surface for your phone and PC.", ForeColor = Color.FromArgb(160, 169, 197), Location = new Point(30, 102), AutoSize = true };
        var statusCard = new Panel { BackColor = panel, Location = new Point(28, 150), Size = new Size(690, 110) };
        _dashboardStatus = new Label { Text = "●  " + (_listener?.IsListening == true ? "LISTENING · PORT 8765" : "RECEIVER NOT RUNNING"), ForeColor = _listener?.IsListening == true ? Color.FromArgb(91, 224, 171) : Color.Salmon, Font = new Font("Segoe UI Semibold", 13), Location = new Point(20, 18), AutoSize = true };
        var statusHint = new Label { Text = "Keep this companion running in the system tray to accept Android commands.", ForeColor = Color.FromArgb(170, 179, 204), Location = new Point(22, 55), AutoSize = true };
        statusCard.Controls.Add(_dashboardStatus); statusCard.Controls.Add(statusHint);
        var pinCard = new Panel { BackColor = panel, Location = new Point(28, 278), Size = new Size(330, 125) };
        var pinTitle = new Label { Text = "PAIRING PIN", ForeColor = Color.FromArgb(160,169,197), Font = new Font("Segoe UI",9,FontStyle.Bold), Location = new Point(18,15), AutoSize = true };
        _dashboardPin = new Label { Text = _pin, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 29), Location = new Point(18, 42), AutoSize = true };
        var copy = new Button { Text = "Copy PIN", Location = new Point(205, 67), Size = new Size(105, 34), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(53, 48, 92), ForeColor = Color.White };
        copy.FlatAppearance.BorderColor = accent;
        copy.Click += (_, _) =>
        {
            Clipboard.SetText(_pin);
            copy.Text = "Copied ✓";
            OpenLocalWebApp();
        };
        pinCard.Controls.Add(pinTitle); pinCard.Controls.Add(_dashboardPin); pinCard.Controls.Add(copy);
        var tools = new Panel { BackColor = panel, Location = new Point(378, 278), Size = new Size(340, 125) };
        var toolsTitle = new Label { Text = "QUICK ACTIONS", ForeColor = Color.FromArgb(160,169,197), Font = new Font("Segoe UI",9,FontStyle.Bold), Location = new Point(18,15), AutoSize = true };
        tools.Controls.Add(toolsTitle);
        void ActionButton(string text, int x, Action action) { var b = new Button { Text = text, Location = new Point(x, 52), Size = new Size(94, 48), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(42, 48, 72), ForeColor = Color.White }; b.FlatAppearance.BorderColor = Color.FromArgb(68, 76, 108); b.Click += (_, _) => action(); tools.Controls.Add(b); }
        ActionButton("Explorer", 15, () => Native.Launch("explorer.exe")); ActionButton("Task Mgr", 119, () => Native.Launch("taskmgr.exe")); ActionButton("Lock PC", 223, () => Native.Lock());
        var footer = new Label { Text = "KEYPANEL  •  LOCAL NETWORK ONLY  •  TCP 8765", ForeColor = Color.FromArgb(112, 122, 151), Font = new Font("Segoe UI", 8), Location = new Point(30, 445), AutoSize = true };
        form.Controls.AddRange(new Control[] { title, heading, subtitle, statusCard, pinCard, tools, footer });
        form.FormClosed += (_, _) => { _dashboard = null; _dashboardStatus = null; _dashboardPin = null; };
        form.Show();
    }

    private static void OpenLocalWebApp()
    {
        const string webAppUrl = "http://localhost:18080/";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = webAppUrl,
                UseShellExecute = true
            });
            _tray?.ShowBalloonTip(1800, "KeyPanel", "Pairing PIN copied. Opening the local Web App…", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "The pairing PIN was copied, but KeyPanel could not open the local Web App.\r\n\r\n" +
                webAppUrl + "\r\n\r\n" + ex.Message,
                "KeyPanel Web App", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static void ShowPin() => MessageBox.Show(
        "Pair your Android KeyPanel app using this six-digit PIN:\\r\\n\\r\\n" + _pin +
        "\\r\\n\\nConnect over your trusted local Wi-Fi network using the PC IPv4 address.",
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

    private static bool StartWebAppServer()
    {
        // Always use the frontend embedded in THIS Companion build.
        // Do not trust an old adjacent web folder or a previous extraction.
        var assembly = typeof(Program).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("KeyPanel.Web.", StringComparison.Ordinal))
            .ToArray();

        var buildId = assembly.ManifestModule.ModuleVersionId.ToString("N");
        var webRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KeyPanel", "web", buildId);

        try
        {
            if (resources.Length > 0)
            {
                Directory.CreateDirectory(webRoot);
                foreach (var resourceName in resources)
                {
                    var fileName = resourceName["KeyPanel.Web.".Length..];
                    if (string.IsNullOrWhiteSpace(fileName)) continue;
                    using var input = assembly.GetManifestResourceStream(resourceName);
                    if (input is null) continue;
                    var destination = Path.Combine(webRoot, fileName);
                    using var output = File.Create(destination);
                    input.CopyTo(output);
                }
            }
            else
            {
                // Development fallback only; release builds must embed the Web App.
                webRoot = Path.Combine(AppContext.BaseDirectory, "web");
            }
        }
        catch (Exception ex)
        {
            SetStatus("KeyPanel Companion — Web UI extraction failed");
            MessageBox.Show("KeyPanel could not extract the Web App bundled with this Companion.\\r\\n\\r\\n" + ex.Message,
                "KeyPanel Web App", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        if (!Directory.Exists(webRoot) || !File.Exists(Path.Combine(webRoot, "index.html")))
        {
            MessageBox.Show(
                "This KeyPanel Companion build does not contain a complete Web App. Download the latest KeyPanel-Complete package.",
                "KeyPanel Web App unavailable", MessageBoxButtons.OK, MessageBoxIcon.Error);
            SetStatus("KeyPanel Companion — Web App files missing");
            return false;
        }

        _webRoot = webRoot;
        _webListener = new HttpListener();
        // Bind to all interfaces; request handling below limits access to trusted private LAN addresses.
        _webListener.Prefixes.Add($"http://+:{WebPort}/");
        try
        {
            _webListener.Start();
            _ = ServeWebAppLoop();
            SetStatus($"KeyPanel Companion — Web App :{WebPort} · receiver :{Port}");
            return true;
        }
        catch (HttpListenerException ex)
        {
            SetStatus("KeyPanel Companion — Web App failed to start");
            MessageBox.Show(
                "KeyPanel could not start its LAN Web App on port " + WebPort +
                ". Run Install-KeyPanel-Receiver.ps1 once as Administrator to register the Web App URL permission and Private-network firewall rules, then restart KeyPanel Companion.\\r\\n\\r\\n" + ex.Message,
                "KeyPanel Web App", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private static async Task ServeWebAppLoop()
    {
        while (_webListener?.IsListening == true && !_shutdown.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await _webListener.GetContextAsync(); }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
            _ = Task.Run(() => ServeWebAppRequest(context));
        }
    }

    private static async Task ServeWebAppRequest(HttpListenerContext context)
    {
        try
        {
            var request = context.Request;
            if (!IsTrustedLanAddress(request.RemoteEndPoint?.Address))
            {
                context.Response.StatusCode = 403;
                context.Response.Close();
                return;
            }

            var origin = request.Headers["Origin"];
            if (!IsAllowedOrigin(request))
            {
                context.Response.StatusCode = 403;
                context.Response.Close();
                return;
            }
            if (!string.IsNullOrWhiteSpace(origin))
            {
                context.Response.Headers["Access-Control-Allow-Origin"] = origin == "null" ? "*" : origin;
                context.Response.Headers["Vary"] = "Origin";
            }
            if (request.HttpMethod == "OPTIONS")
            {
                context.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, PUT, DELETE, OPTIONS";
                context.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-KeyPanel-PIN";
                context.Response.Headers["Access-Control-Max-Age"] = "600";
                context.Response.StatusCode = 204;
                context.Response.Close();
                return;
            }
            if (request.Url?.AbsolutePath.StartsWith("/api/standby", StringComparison.OrdinalIgnoreCase) == true)
            {
                await HandleStandbyApi(context);
                return;
            }

            var relative = Uri.UnescapeDataString(request.Url?.AbsolutePath.TrimStart('/') ?? "");
            if (string.IsNullOrWhiteSpace(relative)) relative = "index.html";
            if (relative.Contains('\\') || relative.Split('/').Any(part => part == ".."))
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                return;
            }

            var root = Path.GetFullPath(_webRoot);
            var file = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(file, Path.Combine(root, "index.html"), StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = 403;
                context.Response.Close();
                return;
            }
            if (!File.Exists(file))
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                return;
            }

            var extension = Path.GetExtension(file).ToLowerInvariant();
            context.Response.ContentType = extension switch
            {
                ".html" => "text/html; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".js" => "text/javascript; charset=utf-8",
                ".json" => "application/json; charset=utf-8",
                ".webmanifest" => "application/manifest+json",
                ".svg" => "image/svg+xml",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".webp" => "image/webp",
                ".ico" => "image/x-icon",
                _ => "application/octet-stream"
            };
            context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
            context.Response.Headers["Pragma"] = "no-cache";
            context.Response.Headers["Expires"] = "0";
            await using var stream = File.OpenRead(file);
            context.Response.ContentLength64 = stream.Length;
            await stream.CopyToAsync(context.Response.OutputStream);
            context.Response.OutputStream.Close();
        }
        catch
        {
            try { context.Response.StatusCode = 500; context.Response.Close(); } catch { }
        }
    }


    private sealed record StandbyItem(string Id, string Name, long Added, string Type, long Size);
    private static string StandbyRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyPanel", "standby-library");
    private static string StandbyMetaPath(string id) => Path.Combine(StandbyRoot, id + ".json");
    private static string StandbyBlobPath(string id) => Path.Combine(StandbyRoot, id + ".blob");

    private static async Task WriteStandbyJson(HttpListenerResponse response, int status, object value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    private static string? ReadSelectedStandbyId()
    {
        try
        {
            var path = Path.Combine(StandbyRoot, "selected.json");
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
        }
        catch { return null; }
    }

    private static async Task HandleStandbyApi(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;
        var remoteKey = request.RemoteEndPoint?.Address.ToString() ?? "unknown";
        var suppliedPin = request.Headers["X-KeyPanel-PIN"] ?? "";
        if (!TryAuthenticate(remoteKey, suppliedPin, _pin))
        {
            await WriteStandbyJson(response, 401, new { error = "Pairing PIN is missing, invalid, or temporarily locked." });
            return;
        }

        Directory.CreateDirectory(StandbyRoot);
        var path = request.Url?.AbsolutePath.TrimEnd('/') ?? "/api/standby";
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 3 && segments[2] == "library" && request.HttpMethod == "GET")
        {
            var items = Directory.GetFiles(StandbyRoot, "*.json")
                .Where(p => Path.GetFileName(p) != "selected.json")
                .Select(p => { try { return JsonSerializer.Deserialize<StandbyItem>(File.ReadAllText(p)); } catch { return null; } })
                .Where(x => x is not null && File.Exists(StandbyBlobPath(x.Id)))
                .OrderByDescending(x => x!.Added)
                .ToArray();
            await WriteStandbyJson(response, 200, new { items, selectedId = ReadSelectedStandbyId() });
            return;
        }

        if (segments.Length == 3 && segments[2] == "upload" && request.HttpMethod == "POST")
        {
            const long maxBytes = 12L * 1024 * 1024;
            if (request.ContentLength64 < 1 || request.ContentLength64 > maxBytes)
            {
                await WriteStandbyJson(response, 413, new { error = "Animation must be between 1 byte and 12 MB." });
                return;
            }
            var type = (request.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (type is not ("image/gif" or "image/webp" or "image/png" or "image/jpeg" or "video/mp4"))
            {
                await WriteStandbyJson(response, 415, new { error = "Only GIF, WebP, PNG, JPG and MP4 files are supported." });
                return;
            }
            var name = Path.GetFileName(request.QueryString["name"] ?? "standby-image");
            if (string.IsNullOrWhiteSpace(name)) name = "standby-image";
            if (name.Length > 120) name = name[..120];
            var id = Guid.NewGuid().ToString("N");
            var blobPath = StandbyBlobPath(id);
            await using (var output = File.Create(blobPath))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await request.InputStream.ReadAsync(buffer)) > 0)
                {
                    total += read;
                    if (total > maxBytes) { output.Close(); File.Delete(blobPath); await WriteStandbyJson(response, 413, new { error = "Animation exceeds the 12 MB limit." }); return; }
                    await output.WriteAsync(buffer.AsMemory(0, read));
                }
                if (total == 0) { output.Close(); File.Delete(blobPath); await WriteStandbyJson(response, 400, new { error = "The uploaded file was empty." }); return; }
                var item = new StandbyItem(id, name, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), type, total);
                await File.WriteAllTextAsync(StandbyMetaPath(id), JsonSerializer.Serialize(item));
            }
            await WriteStandbyJson(response, 201, new { id });
            return;
        }

        if (segments.Length == 4 && segments[2] == "item" && Guid.TryParseExact(segments[3], "N", out _) )
        {
            var id = segments[3];
            var metaPath = StandbyMetaPath(id);
            var blobPath = StandbyBlobPath(id);
            if (request.HttpMethod == "GET")
            {
                if (!File.Exists(metaPath) || !File.Exists(blobPath)) { await WriteStandbyJson(response, 404, new { error = "Animation not found." }); return; }
                var item = JsonSerializer.Deserialize<StandbyItem>(await File.ReadAllTextAsync(metaPath));
                response.ContentType = item?.Type ?? "application/octet-stream";
                response.Headers["Cache-Control"] = "no-store";
                response.ContentLength64 = new FileInfo(blobPath).Length;
                await using var stream = File.OpenRead(blobPath);
                await stream.CopyToAsync(response.OutputStream);
                response.Close();
                return;
            }
            if (request.HttpMethod == "DELETE")
            {
                if (File.Exists(metaPath)) File.Delete(metaPath);
                if (File.Exists(blobPath)) File.Delete(blobPath);
                if (ReadSelectedStandbyId() == id) await File.WriteAllTextAsync(Path.Combine(StandbyRoot, "selected.json"), "{\"id\":null}");
                await WriteStandbyJson(response, 200, new { deleted = id });
                return;
            }
        }

        if (segments.Length == 3 && segments[2] == "selection" && request.HttpMethod == "PUT")
        {
            using var doc = await JsonDocument.ParseAsync(request.InputStream);
            var id = doc.RootElement.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String ? idElement.GetString() : null;
            if (id is not null && (!Guid.TryParseExact(id, "N", out _) || !File.Exists(StandbyMetaPath(id)) || !File.Exists(StandbyBlobPath(id))))
            {
                await WriteStandbyJson(response, 404, new { error = "Selected animation does not exist in the shared library." });
                return;
            }
            await File.WriteAllTextAsync(Path.Combine(StandbyRoot, "selected.json"), JsonSerializer.Serialize(new { id }));
            await WriteStandbyJson(response, 200, new { selectedId = id });
            return;
        }

        await WriteStandbyJson(response, 404, new { error = "Unknown standby library endpoint." });
    }

    private static bool StartReceiver()
    {
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{Port}/keypanel/");
        try
        {
            _listener.Start();
            SetStatus($"KeyPanel Companion — listening on port {Port}");
            _tray!.ShowBalloonTip(2500, "KeyPanel Companion", "Running in the system tray. Right-click for pairing options.", ToolTipIcon.Info);
            _ = AcceptLoop();
            return true;
        }
        catch (HttpListenerException ex)
        {
            SetStatus("KeyPanel Companion — receiver failed to start");
            var detail = ex.NativeErrorCode switch
            {
                5 => "Windows denied permission to register the legacy HTTP listener. Close KeyPanel Companion, then run the optional Install-KeyPanel-Receiver.ps1 as Administrator once. It creates only the legacy ws:// port 8765 URL reservation and a Private-network-only firewall rule.",
                183 or 10048 => "TCP port 8765 is already in use. Close the other KeyPanel Companion instance or identify and stop the program using port 8765, then restart this app.",
                _ => ex.Message + Environment.NewLine + "If access is denied, run the optional Install-KeyPanel-Receiver.ps1 as Administrator. Check whether another program is using TCP port 8765."
            };
            MessageBox.Show(
                "The KeyPanel network receiver could not start." + Environment.NewLine + Environment.NewLine +
                detail + Environment.NewLine + Environment.NewLine +
                "Windows error code: " + ex.NativeErrorCode + Environment.NewLine +
                "KeyPanel Companion will close because its receiver could not start. Resolve the port or permission error, then launch it again.",
                "KeyPanel receiver error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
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
                if (!IsTrustedLanAddress(context.Request.RemoteEndPoint?.Address) || !IsAllowedOrigin(context.Request))
                { context.Response.StatusCode = 403; context.Response.Close(); continue; }
                if (Interlocked.Increment(ref _activeSockets) > MaxConcurrentSockets)
                { Interlocked.Decrement(ref _activeSockets); context.Response.StatusCode = 429; context.Response.Close(); continue; }
                _ = Handle(context, _pin);
            }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
        }
    }

    private static bool IsTrustedLanAddress(IPAddress? address)
    {
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        var b = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal;
    }

    private static bool IsAllowedOrigin(HttpListenerRequest request)
    {
        var origin = request.Headers["Origin"];
        // Native Android clients omit Origin. Browser clients may use HTTP or HTTPS.
        if (string.IsNullOrWhiteSpace(origin)) return true;
        // The packaged Android WebView loads the shared UI from app assets and
        // reports the opaque "null" origin. Pairing is still protected by the
        // six-digit PIN, LAN address check, and failed-login throttling.
        if (string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(origin, "https://appassets.androidplatform.net", StringComparison.OrdinalIgnoreCase))
            return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var parsed) &&
               (parsed.Scheme == "http" || parsed.Scheme == "https") &&
               string.Equals(parsed.Host, request.Url?.Host, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryAuthenticate(string remoteKey, string suppliedPin, string expectedPin)
    {
        var window = _authWindows.GetOrAdd(remoteKey, _ => new AuthWindow());
        lock (window)
        {
            var now = DateTime.UtcNow;
            if (window.LockedUntilUtc > now) return false;
            if ((now - window.LastAttemptUtc).TotalMinutes > 10) window.Failures = 0;
            window.LastAttemptUtc = now;
            var supplied = Encoding.UTF8.GetBytes(suppliedPin ?? "");
            var expected = Encoding.UTF8.GetBytes(expectedPin);
            var valid = supplied.Length == expected.Length && CryptographicOperations.FixedTimeEquals(supplied, expected);
            if (valid) { window.Failures = 0; window.LockedUntilUtc = DateTime.MinValue; return true; }
            if (++window.Failures >= 5) { window.LockedUntilUtc = now.AddMinutes(10); window.Failures = 0; }
            return false;
        }
    }

    private static async Task Handle(HttpListenerContext context, string pin)
    {
        WebSocket socket;
        try { socket = (await context.AcceptWebSocketAsync(null)).WebSocket; }
        catch { Interlocked.Decrement(ref _activeSockets); context.Response.Abort(); return; }
        using (socket)
        {
            try
            {
            var remoteKey = context.Request.RemoteEndPoint?.Address.ToString() ?? "unknown";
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
                string? requestId = null;
                try
                {
                    using var doc = JsonDocument.Parse(ms.ToArray());
                    var root = doc.RootElement;
                    var type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
                    requestId = root.TryGetProperty("requestId", out var requestIdValue) ? requestIdValue.GetString() : null;
                    if (!authenticated)
                    {
                        var suppliedPin = type == "auth" && root.TryGetProperty("pin", out var p) ? p.GetString() ?? "" : "";
                        authenticated = TryAuthenticate(remoteKey, suppliedPin, pin);
                        await Send(socket, new { type = authenticated ? "auth.ok" : "auth.error", message = authenticated ? "Paired" : "Invalid PIN or temporarily locked" });
                        if (!authenticated) return;
                        await Send(socket, new { type = "server.info", buildId = "2027.01.02-pomodoro-visualizer-1", processId = Environment.ProcessId, sessionId = Process.GetCurrentProcess().SessionId });
                        SetStatus("KeyPanel Companion — connected to phone");
                        continue;
                    }
                    if (type == "pc.lock") { Native.Lock(); await Send(socket, new { type = "ok", requestId }); }
                    else if (type == "pc.taskManager") { Native.Launch("taskmgr.exe"); await Send(socket, new { type = "ok", requestId }); }
                    else if (type == "pc.explorer") { Native.Launch("explorer.exe"); await Send(socket, new { type = "ok", requestId }); }
                    else if (type == "app.launch")
                    {
                        var app = root.GetProperty("app").GetString() ?? "";
                        var executable = app switch { "notepad" => "notepad.exe", "calculator" => "calc.exe", "paint" => "mspaint.exe", "photoshop" => "Photoshop.exe", "gimp" => "gimp-3.0.exe", "krita" => "krita.exe", "inkscape" => "inkscape.exe", "paintdotnet" => "paintdotnet.exe", "settings" => "ms-settings:", "terminal" => "wt.exe", _ => "" };
                        if (executable.Length == 0) { await Send(socket, new { type = "error", requestId, message = "App is not on the approved launch list" }); continue; }
                        Native.Launch(executable); await Send(socket, new { type = "ok", requestId });
                    }
                    else if (type == "hotkey")
                    {
                        var combo = root.TryGetProperty("combo", out var comboValue) ? comboValue.GetString() ?? "" : "";
                        if (combo.Length > 64 || !Native.Hotkey(combo)) { await Send(socket, new { type = "error", requestId, message = "Windows rejected shortcut " + combo + ". Win32 error " + Marshal.GetLastWin32Error() + "; Companion session " + Process.GetCurrentProcess().SessionId + "." }); continue; }
                        await Send(socket, new { type = "ok", requestId });
                    }
                    else if (type == "app.list")
                    {
                        var apps = GetInstalledShortcuts();
                        await Send(socket, new { type = "app.list", apps });
                    }
                    else if (type == "app.open")
                    {
                        var id = root.TryGetProperty("id", out var appId) ? appId.GetString() : null;
                        if (string.IsNullOrWhiteSpace(id) || !_installedShortcuts.TryGetValue(id, out var shortcut)) { await Send(socket, new { type = "error", requestId, message = "Shortcut not found. Refresh the installed-app list." }); continue; }
                        Native.LaunchShortcut(shortcut); await Send(socket, new { type = "ok", requestId, message = "Launching app" });
                    }
                    else if (type == "ping") { await Send(socket, new { type = "pong" }); }
                    else if (type == "monitor.get")
                    {
                        var memory = Native.Memory();
                        var gpu = Native.Gpu();
                        var network = Native.NetworkSpeeds();
                        var peripheralBatteries = Native.PeripheralBatteries();
                        await Send(socket, new {
                            type = "monitor", cpu = Native.Cpu(),
                            ramLoad = memory.load, ramUsedMb = memory.used, ramFreeMb = memory.free, ramTotalMb = memory.total,
                            gpuAvailable = gpu.available, gpuName = gpu.name, gpuCorePercent = gpu.corePercent,
                            gpuVramUsedMb = gpu.vramUsedMb, gpuVramTotalMb = gpu.vramTotalMb, gpuVramPercent = gpu.vramPercent,
                            gpuCoreSpeedMhz = gpu.coreSpeedMhz, gpuTemperatureC = gpu.temperatureC, gpuNote = gpu.note,
                            network, peripheralBatteries, laptopBattery = Native.LaptopBattery(), pcIdleSeconds = Native.IdleSeconds(), host = Environment.MachineName
                        });
                    }
                    else if (type == "key.tap")
                    {
                        var key = root.GetProperty("key").GetString() ?? "";
                        if (key.Length > 32 || !Native.Key(key)) { await Send(socket, new { type = "error", requestId, message = "Windows did not accept key input: " + (key.Length > 32 ? "invalid key name" : key) + ". Win32 error " + Marshal.GetLastWin32Error() + "; Companion Windows session " + Process.GetCurrentProcess().SessionId + ". An elevated target app or non-interactive session can block input." }); continue; }
                        await Send(socket, new { type = "ok", requestId });
                    }
                    else if (type == "mouse.move")
                    {
                        // Movement is acknowledged only on a throttled diagnostic frame to avoid flooding the phone.
                        if (!Native.Move(root.GetProperty("dx").GetInt32(), root.GetProperty("dy").GetInt32()))
                            await Send(socket, new { type = "error", requestId, message = "Windows rejected mouse movement. Win32 error " + Marshal.GetLastWin32Error() + "; Companion session " + Process.GetCurrentProcess().SessionId + "." });
                        else if (requestId is not null)
                            await Send(socket, new { type = "ok", requestId, message = "Windows accepted cursor movement." });
                    }
                    else if (type == "mouse.click")
                    {
                        if (!Native.Click(root.TryGetProperty("button", out var b) ? b.GetString() : "left")) { await Send(socket, new { type = "error", requestId, message = "Windows rejected the mouse click. Win32 error " + Marshal.GetLastWin32Error() + "; Companion session " + Process.GetCurrentProcess().SessionId + "." }); continue; }
                        await Send(socket, new { type = "ok", requestId });
                    }
                    else if (type == "mouse.scroll")
                    {
                        if (!Native.Scroll(root.GetProperty("delta").GetInt32(), root.TryGetProperty("control", out var control) && control.ValueKind == JsonValueKind.True)) { await Send(socket, new { type = "error", requestId, message = "Windows rejected the scroll input. Win32 error " + Marshal.GetLastWin32Error() + "; Companion session " + Process.GetCurrentProcess().SessionId + "." }); continue; }
                        await Send(socket, new { type = "ok", requestId });
                    }
                    else if (type == "media.get")
                    {
                        await Send(socket, await GetMediaState());
                    }
                    else if (type == "media.visualizer.get")
                    {
                        await Send(socket, new { type = "media.visualizer", bands = AudioSpectrum.GetBands() });
                    }
                    else if (type == "media")
                    {
                        var action = root.GetProperty("action").GetString() ?? "";
                        var ok = await ExecuteMediaAction(action);
                        if (!ok) { await Send(socket, new { type = "error", requestId, message = "Media control failed: no controllable Windows media session and the media-key fallback was rejected. Win32 error " + Marshal.GetLastWin32Error() + "." }); continue; }
                        await Send(socket, new { type = "ok", requestId });
                    }
                    else await Send(socket, new { type = "error", requestId, message = "Unknown command" });
                }
                catch (Exception ex) { await Send(socket, new { type = "error", requestId, message = ex.Message }); }
            }
            SetStatus("KeyPanel Companion — listening for phone");
            }
            finally { Interlocked.Decrement(ref _activeSockets); }
        }
    }

    private static async Task<bool> ExecuteMediaAction(string action)
    {
        try
        {
            var fallbackKey = action switch
            {
                "playPause" => 0xB3, // VK_MEDIA_PLAY_PAUSE
                "next" => 0xB0,      // VK_MEDIA_NEXT_TRACK
                "previous" => 0xB1,  // VK_MEDIA_PREV_TRACK
                "volumeUp" => 0xAF,
                "volumeDown" => 0xAE,
                "mute" => 0xAD,
                "stop" => 0xB2,      // VK_MEDIA_STOP
                _ => 0
            };
            if (fallbackKey == 0) return false;
            if (action is "volumeUp" or "volumeDown" or "mute")
                return Native.Media(fallbackKey);

            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var sessions = manager.GetSessions();
            var session = manager.GetCurrentSession()
                ?? sessions.FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                ?? sessions.FirstOrDefault();
            if (session is not null)
            {
                var playbackStatus = session.GetPlaybackInfo()?.PlaybackStatus;
                var succeeded = action switch
                {
                    "playPause" => playbackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                        ? await session.TryPauseAsync()
                        : await session.TryPlayAsync(),
                    "next" => await session.TrySkipNextAsync(),
                    "previous" => await session.TrySkipPreviousAsync(),
                    "stop" => await session.TryStopAsync(),
                    _ => false
                };
                if (succeeded) return true;
            }
            // Some media players expose global media keys but reject GSMTC transport requests.
            return Native.Media(fallbackKey);
        }
        catch
        {
            var fallbackKey = action switch { "playPause" => 0xB3, "next" => 0xB0, "previous" => 0xB1, "volumeUp" => 0xAF, "volumeDown" => 0xAE, "mute" => 0xAD, "stop" => 0xB2, _ => 0 };
            return fallbackKey != 0 && Native.Media(fallbackKey);
        }
    }

    private static async Task<object> GetMediaState()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var sessions = manager.GetSessions();
            var session = manager.GetCurrentSession()
                ?? sessions.FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                ?? sessions.FirstOrDefault();
            if (session == null) return new { type = "media.state", title = "", artist = "", album = "", playbackStatus = "Stopped", source = "NO ACTIVE MEDIA SESSION" };
            var properties = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            return new {
                type = "media.state",
                title = properties?.Title ?? "",
                artist = properties?.Artist ?? "",
                album = properties?.AlbumTitle ?? "",
                playbackStatus = playback?.PlaybackStatus.ToString() ?? "Unknown",
                source = session.SourceAppUserModelId ?? "WINDOWS MEDIA SESSION"
            };
        }
        catch
        {
            return new { type = "media.state", title = "", artist = "", album = "", playbackStatus = "Unknown", source = "MEDIA DETAILS UNAVAILABLE" };
        }
    }

    private static object[] GetInstalledShortcuts()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
        }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var found = new List<(string id, string name, string path)>();
        _installedShortcuts.Clear();
        foreach (var root in roots)
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    try
                    {
                        var full = Path.GetFullPath(path);
                        if (!full.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        var name = Path.GetFileNameWithoutExtension(full);
                        if (string.IsNullOrWhiteSpace(name) || name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..16].ToLowerInvariant();
                        if (_installedShortcuts.TryAdd(id, full)) found.Add((id, name, full));
                    }
                    catch { }
                }
            }
            catch { }
        }
        return found.OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase)
            .Select(x => (object)new { id = x.id, name = x.name }).ToArray();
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
        try { _webListener?.Stop(); _webListener?.Close(); } catch { }
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
    }
}

static class Native {
    [DllImport("user32.dll", SetLastError=true)] static extern bool LockWorkStation();
    public static void Lock() => LockWorkStation();
    public static void Launch(string target) { var allowed = new[] { "taskmgr.exe", "explorer.exe", "notepad.exe", "calc.exe", "mspaint.exe", "Photoshop.exe", "gimp-3.0.exe", "gimp-2.10.exe", "krita.exe", "inkscape.exe", "paintdotnet.exe", "ms-settings:" }; if (!allowed.Contains(target, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Launch target is not approved."); Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
    public static void LaunchShortcut(string shortcut)
    {
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) }.Where(Directory.Exists);
        var full = Path.GetFullPath(shortcut);
        var valid = roots.Any(root => full.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (!valid || !File.Exists(full) || !string.Equals(Path.GetExtension(full), ".lnk", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only installed Start Menu shortcuts can be launched.");
        Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
    }

    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion U; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx,dy; public uint mouseData,dwFlags,time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk,wScan; public uint dwFlags,time; public IntPtr extra; }
    [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll", SetLastError=true)] static extern bool SetCursorPos(int x,int y);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Auto)] struct MEMORYSTATUSEX { public uint dwLength,dwMemoryLoad; public ulong ullTotalPhys,ullAvailPhys,ullTotalPageFile,ullAvailPageFile,ullTotalVirtual,ullAvailVirtual,ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll", CharSet=CharSet.Auto, SetLastError=true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle,out FILETIME kernel,out FILETIME user);
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [StructLayout(LayoutKind.Sequential)] struct SYSTEM_POWER_STATUS { public byte ACLineStatus,BatteryFlag,BatteryLifePercent,SystemStatusFlag; public uint BatteryLifeTime,BatteryFullLifeTime; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    public static double IdleSeconds() { var info=new LASTINPUTINFO { cbSize=(uint)Marshal.SizeOf<LASTINPUTINFO>() }; return GetLastInputInfo(ref info)?Math.Max(0,(uint)Environment.TickCount-info.dwTime)/1000.0:0; }
    public static object LaptopBattery() { if(!GetSystemPowerStatus(out var s) || s.BatteryLifePercent==255 || (s.BatteryFlag&128)!=0) return new { name="Laptop battery", levelPercent=(int?)null, status="Not reported" }; return new { name="Laptop battery", levelPercent=(int?)s.BatteryLifePercent, status=(s.BatteryFlag&8)!=0?"Charging":(s.ACLineStatus==1?"On AC":"Discharging") }; }
    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint low,high; public ulong Value => ((ulong)high<<32)|low; }
    static ulong lastIdle,lastTotal;
    public static (long used,long free,long total,double load) Memory() { var s=new MEMORYSTATUSEX { dwLength=(uint)Marshal.SizeOf<MEMORYSTATUSEX>() }; if(!GlobalMemoryStatusEx(ref s)) return (0,0,0,0); return ((long)((s.ullTotalPhys-s.ullAvailPhys)/1048576),(long)(s.ullAvailPhys/1048576),(long)(s.ullTotalPhys/1048576),s.dwMemoryLoad); }

    private static readonly Dictionary<string,(long sent,long received,DateTime time)> _networkSamples = new(StringComparer.OrdinalIgnoreCase);
    public static object[] NetworkSpeeds()
    {
        var now=DateTime.UtcNow; var rows=new List<object>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(nic.OperationalStatus!=OperationalStatus.Up || nic.NetworkInterfaceType==NetworkInterfaceType.Loopback) continue;
            var name=nic.Name; var description=nic.Description;
            var kind=(name.Contains("wi-fi",StringComparison.OrdinalIgnoreCase)||name.Contains("wifi",StringComparison.OrdinalIgnoreCase)||description.Contains("wireless",StringComparison.OrdinalIgnoreCase)||description.Contains("wi-fi",StringComparison.OrdinalIgnoreCase))?"Wi-Fi":
                (nic.NetworkInterfaceType==NetworkInterfaceType.Ethernet?"Ethernet":"Other");
            if(kind=="Other") continue;
            var stats=nic.GetIPv4Statistics(); var sent=(long)stats.BytesSent; var received=(long)stats.BytesReceived;
            double? up=null,down=null;
            if(_networkSamples.TryGetValue(name,out var previous))
            {
                var seconds=(now-previous.time).TotalSeconds;
                if(seconds>0.05){up=Math.Max(0,(sent-previous.sent)*8.0/seconds/1_000_000);down=Math.Max(0,(received-previous.received)*8.0/seconds/1_000_000);}
            }
            _networkSamples[name]=(sent,received,now);
            rows.Add(new { name,kind,uploadMbps=up,downloadMbps=down });
        }
        return rows.ToArray();
    }

    public static dynamic Gpu()
    {
        try
        {
            double? core=null,used=null,total=null;
            string? name=null;
            using(var search=new ManagementObjectSearcher(@"root\cimv2", "SELECT Name FROM Win32_VideoController"))
            using(var results=search.Get())
                foreach(ManagementObject item in results){name ??= item["Name"]?.ToString();}
            try
            {
                using var engines=new ManagementObjectSearcher(@"root\cimv2", "SELECT UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
                using var rows=engines.Get(); double sum=0; bool found=false;
                foreach(ManagementObject row in rows){if(double.TryParse(row["UtilizationPercentage"]?.ToString(),out var v)){sum+=v;found=true;}}
                if(found) core=Math.Round(Math.Clamp(sum,0,100),1);
            } catch {}
            try
            {
                using var memory=new ManagementObjectSearcher(@"root\cimv2", "SELECT DedicatedUsage,DedicatedLimit FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory");
                using var rows=memory.Get(); long u=0,t=0; bool found=false;
                foreach(ManagementObject row in rows)
                {
                    if(long.TryParse(row["DedicatedUsage"]?.ToString(),out var a) && long.TryParse(row["DedicatedLimit"]?.ToString(),out var b)){u+=a;t+=b;found=true;}
                }
                if(found){used=u/1048576.0;total=t/1048576.0;}
            } catch {}
            var percent=used.HasValue&&total.HasValue&&total.Value>0?Math.Round(used.Value/total.Value*100,1):(double?)null;
            return new { available=core.HasValue||used.HasValue,name,corePercent=core,vramUsedMb=used,vramTotalMb=total,vramPercent=percent,coreSpeedMhz=(double?)null,temperatureC=(double?)null,note="GPU utilization and dedicated VRAM are reported when the Windows graphics driver exposes them. Core clock and GPU temperature require vendor-specific driver telemetry and are not reported by this standard Windows interface." };
        } catch(Exception ex){return new { available=false,name=(string?)null,corePercent=(double?)null,vramUsedMb=(double?)null,vramTotalMb=(double?)null,vramPercent=(double?)null,coreSpeedMhz=(double?)null,temperatureC=(double?)null,note="GPU telemetry unavailable: "+ex.Message};}
    }

    public static object[] PeripheralBatteries()
    {
        // Report only battery percentages that Windows exposes with a matching full-charge capacity.
        var found = new List<object>();
        try
        {
            var deviceNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var devices = new ManagementObjectSearcher("SELECT Name, DeviceID FROM Win32_PnPEntity"))
            using (var rows = devices.Get())
                foreach (ManagementObject row in rows)
                {
                    var id = row["DeviceID"]?.ToString() ?? "";
                    var name = row["Name"]?.ToString() ?? "";
                    if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                        deviceNames[id] = name;
                }

            var full = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            using (var search = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName,FullChargedCapacity FROM BatteryFullChargedCapacity"))
            using (var rows = search.Get())
                foreach (ManagementObject row in rows)
                {
                    var id = row["InstanceName"]?.ToString() ?? "";
                    if (double.TryParse(row["FullChargedCapacity"]?.ToString(), out var capacity) && capacity > 0)
                        full[id] = capacity;
                }

            using (var search = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName,RemainingCapacity FROM BatteryStatus"))
            using (var rows = search.Get())
                foreach (ManagementObject row in rows)
                {
                    var id = row["InstanceName"]?.ToString() ?? "";
                    if (!double.TryParse(row["RemainingCapacity"]?.ToString(), out var remaining)) continue;
                    var match = full.FirstOrDefault(x => id.StartsWith(x.Key, StringComparison.OrdinalIgnoreCase) || x.Key.StartsWith(id, StringComparison.OrdinalIgnoreCase));
                    if (string.IsNullOrEmpty(match.Key) || match.Value <= 0) continue;

                    var device = deviceNames.FirstOrDefault(x => id.Contains(x.Key, StringComparison.OrdinalIgnoreCase) || x.Key.Contains(id, StringComparison.OrdinalIgnoreCase));
                    var name = string.IsNullOrWhiteSpace(device.Value) ? id : device.Value;
                    var peripheral = id.Contains("BTH", StringComparison.OrdinalIgnoreCase) ||
                                     id.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) ||
                                     id.Contains("HID", StringComparison.OrdinalIgnoreCase) ||
                                     id.Contains("USB", StringComparison.OrdinalIgnoreCase) ||
                                     !string.IsNullOrWhiteSpace(device.Value);
                    if (!peripheral) continue;

                    var percent = (int)Math.Clamp(Math.Round(remaining / match.Value * 100), 0, 100);
                    found.Add(new { id, name, levelPercent = percent, source = "Windows battery endpoint" });
                }
        }
        catch { }
        return found.ToArray();
    }

    public static double? Cpu() { if (!GetSystemTimes(out var i,out var k,out var u)) return null; var idle=i.Value; var total=k.Value+u.Value; var dTotal=total-lastTotal; var dIdle=idle-lastIdle; lastTotal=total; lastIdle=idle; return dTotal==0?null:Math.Round(100.0*(dTotal-dIdle)/dTotal,1); }
    static bool KeyEvent(ushort vk, bool up = false, bool extended = false)
    {
        const uint KeyUp = 0x0002, ExtendedKey = 0x0001;
        var flags = (up ? KeyUp : 0u) | (extended ? ExtendedKey : 0u);
        var input = new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } } };
        return SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 1;
    }
    public static bool Key(string key)
    {
        var name = key.Trim().ToUpperInvariant();
        ushort vk = name switch
        {
            "ENTER" or "NUMPADENTER" => 0x0D, "CLEAR" => 0x2E, "BACKSPACE" => 0x08, "TAB" => 0x09, "ESC" or "ESCAPE" => 0x1B,
            "SPACE" => 0x20, "UP" => 0x26, "DOWN" => 0x28, "LEFT" => 0x25, "RIGHT" => 0x27,
            "PAGEUP" => 0x21, "PAGEDOWN" => 0x22, "NUMLOCK" => 0x90,
            "+" or "ADD" => 0x6B, "-" or "SUBTRACT" => 0x6D, "*" or "MULTIPLY" => 0x6A,
            "/" or "DIVIDE" => 0x6F, "." or "DECIMAL" => 0x6E,
            "0" or "NUMPAD0" => 0x60, "1" or "NUMPAD1" => 0x61, "2" or "NUMPAD2" => 0x62,
            "3" or "NUMPAD3" => 0x63, "4" or "NUMPAD4" => 0x64, "5" or "NUMPAD5" => 0x65,
            "6" or "NUMPAD6" => 0x66, "7" or "NUMPAD7" => 0x67, "8" or "NUMPAD8" => 0x68, "9" or "NUMPAD9" => 0x69,
            _ => (ushort)0
        };
        if (vk == 0) return false;
        var extended = name is "NUMLOCK" or "PAGEUP" or "PAGEDOWN" or "NUMPADENTER" or "/" or "DIVIDE";
        return KeyEvent(vk, false, extended) && KeyEvent(vk, true, extended);
    }
    public static bool Hotkey(string combo)
    {
        var parts = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Length > 5) return false;
        var modifiers = new List<ushort>();
        foreach (var part in parts.Take(parts.Length - 1))
        {
            ushort mod = part.ToLowerInvariant() switch { "ctrl" or "control" => 0x11, "shift" => 0x10, "alt" => 0x12, "win" or "windows" => 0x5B, _ => 0 };
            if (mod == 0 || modifiers.Contains(mod)) return false;
            modifiers.Add(mod);
        }
        var name = parts[^1].ToUpperInvariant();
        ushort key = name switch { "ENTER" => 0x0D, "ESC" or "ESCAPE" => 0x1B, "SPACE" => 0x20, "TAB" => 0x09, "DELETE" or "DEL" => 0x2E, "HOME" => 0x24, "END" => 0x23, "UP" => 0x26, "DOWN" => 0x28, "LEFT" => 0x25, "RIGHT" => 0x27, "F1" => 0x70, "F2" => 0x71, "F3" => 0x72, "F4" => 0x73, "F5" => 0x74, "F6" => 0x75, "F7" => 0x76, "F8" => 0x77, "F9" => 0x78, "F10" => 0x79, "F11" => 0x7A, "F12" => 0x7B, _ when name.Length == 1 && char.IsAsciiLetterOrDigit(name[0]) => (ushort)char.ToUpperInvariant(name[0]), _ => 0 };
        if (key == 0) return false;
        var succeeded = true;
        foreach (var mod in modifiers) succeeded = KeyEvent(mod) && succeeded;
        succeeded = KeyEvent(key) && succeeded;
        succeeded = KeyEvent(key, true) && succeeded;
        foreach (var mod in modifiers.AsEnumerable().Reverse()) succeeded = KeyEvent(mod, true) && succeeded;
        return succeeded;
    }
    // Windows multimedia virtual keys are extended keys (E0-prefixed).
    public static bool Media(int vk) => KeyEvent((ushort)vk, false, true) && KeyEvent((ushort)vk, true, true);
    public static bool Move(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return true;
        // Use one relative SendInput call per coalesced Web App movement batch.
        // Avoid querying and resetting the cursor position for every small movement.
        var input = new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = 0x0001 } } };
        return SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 1;
    }
    static bool Mouse(uint flag, int data = 0)
    {
        var input = new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flag, mouseData = unchecked((uint)data) } } };
        return SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 1;
    }
    public static bool Click(string? button)
    {
        var (down, up) = button == "right" ? (8u, 16u) : (2u, 4u);
        var inputs = new[]
        {
            new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = down } } },
            new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = up } } }
        };
        return SendInput(2, inputs, Marshal.SizeOf<INPUT>()) == 2;
    }
    public static bool Scroll(int delta, bool control = false)
    {
        if (!control) return Mouse(0x0800, delta);
        if (!KeyEvent(0x11)) return false;
        var sent = Mouse(0x0800, delta);
        var released = KeyEvent(0x11, true);
        return sent && released;
    }
}

internal static class AudioSpectrum
{
    private const int SampleCount = 512;
    private static readonly float[] Samples = new float[SampleCount];
    private static readonly object Gate = new();
    private static readonly object CaptureGate = new();
    private static int _write;
    private static WasapiLoopbackCapture? _capture;

    public static void Start()
    {
        lock (CaptureGate)
        {
            if (_capture is not null) return;
            WasapiLoopbackCapture? capture = null;
            try
            {
                capture = new WasapiLoopbackCapture();
                _capture = capture;
                capture.DataAvailable += (_, e) =>
                {
                    var format = capture.WaveFormat;
                    var bytesPerSample = Math.Max(1, format.BitsPerSample / 8);
                    var frameSize = bytesPerSample * Math.Max(1, format.Channels);
                    lock (Gate)
                    {
                        for (var offset = 0; offset + frameSize <= e.BytesRecorded; offset += frameSize)
                        {
                            double mono = 0;
                            for (var channel = 0; channel < format.Channels; channel++)
                            {
                                var sampleOffset = offset + channel * bytesPerSample;
                                float value = format.BitsPerSample switch
                                {
                                    32 => BitConverter.ToSingle(e.Buffer, sampleOffset),
                                    16 => BitConverter.ToInt16(e.Buffer, sampleOffset) / 32768f,
                                    24 => ReadInt24(e.Buffer, sampleOffset) / 8388608f,
                                    _ => 0f
                                };
                                mono += float.IsFinite(value) ? value : 0f;
                            }
                            Samples[_write] = (float)(mono / Math.Max(1, format.Channels));
                            _write = (_write + 1) % SampleCount;
                        }
                    }
                };
                capture.RecordingStopped += (_, _) =>
                {
                    lock (CaptureGate)
                    {
                        if (ReferenceEquals(_capture, capture)) _capture = null;
                    }
                    try { capture.Dispose(); } catch { }
                };
                capture.StartRecording();
            }
            catch
            {
                _capture = null;
                try { capture?.Dispose(); } catch { }
            }
        }
    }

    private static int ReadInt24(byte[] buffer, int offset)
    {
        var value = buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16);
        return (value & 0x800000) != 0 ? value | unchecked((int)0xFF000000) : value;
    }

    public static float[] GetBands()
    {
        if (_capture is null) Start();
        var data = new float[SampleCount];
        lock (Gate)
        {
            for (var i = 0; i < SampleCount; i++) data[i] = Samples[(_write + i) % SampleCount];
        }
        const int bandCount = 32;
        var result = new float[bandCount];
        for (var band = 0; band < bandCount; band++)
        {
            var frequencyBin = (int)Math.Round(Math.Pow(180, (double)band / (bandCount - 1)));
            double real = 0, imaginary = 0;
            for (var n = 0; n < SampleCount; n++)
            {
                var window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * n / (SampleCount - 1));
                var angle = 2 * Math.PI * frequencyBin * n / SampleCount;
                var sample = data[n] * window;
                real += sample * Math.Cos(angle);
                imaginary -= sample * Math.Sin(angle);
            }
            result[band] = (float)Math.Clamp(Math.Sqrt(real * real + imaginary * imaginary) / SampleCount * 12, 0, 1);
        }
        return result;
    }
}
