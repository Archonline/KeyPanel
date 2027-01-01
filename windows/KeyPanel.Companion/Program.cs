using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Net.NetworkInformation;
using System.Management;
using Windows.Media.Control;

internal static class Program
{
    private const int Port = 8765;
    private const int WebPort = 8443;
    private static string _pin = "";
    private static HttpListener? _listener;
    private static HttpListener? _webListener;
    private static X509Certificate2? _tlsCertificate;
    private static string _tlsPin = "";
    private static NotifyIcon? _tray;
    private static ToolStripMenuItem? _statusItem;
    private static CancellationTokenSource _shutdown = new();
    private static readonly Dictionary<string, string> _installedShortcuts = new(StringComparer.Ordinal);
    private sealed class AuthWindow { public int Failures; public DateTime LockedUntilUtc; public DateTime LastAttemptUtc; }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, AuthWindow> _authWindows = new();
    private static int _activeSockets;
    private const int MaxConcurrentSockets = 3;

    private const string SetupRegistryPath = @"SOFTWARE\\Archonline\\KeyPanel";
    private const string SetupRegistryValue = "NetworkSetupVersion";
    private const string TlsThumbprintValue = "TlsCertificateThumbprint";
    private const int SetupVersion = 3;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--configure-network", StringComparer.OrdinalIgnoreCase))
        {
            ConfigureNetworkAndRelaunch();
            return;
        }

        if (!IsNetworkSetupComplete())
        {
            try
            {
                var executable = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(executable))
                    throw new InvalidOperationException("Could not locate the KeyPanel Companion executable.");

                var elevated = new ProcessStartInfo(executable)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = AppContext.BaseDirectory
                };
                elevated.ArgumentList.Add("--configure-network");
                Process.Start(elevated);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "KeyPanel needs one-time administrator permission to configure its secure local network access (TLS and TCP ports 8443 and 8765).\\r\\n\\r\\n" +
                    ex.Message + "\\r\\n\\r\\nKeyPanel will close without changing your firewall settings.",
                    "KeyPanel network setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        ApplicationConfiguration.Initialize();
        _pin = Environment.GetEnvironmentVariable("KEYPANEL_PIN");
        if (string.IsNullOrWhiteSpace(_pin)) _pin = Random.Shared.Next(100000, 999999).ToString();
        try { LoadTlsCertificate(); } catch (Exception ex) { MessageBox.Show(ex.Message, "KeyPanel TLS setup", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

        var menu = new ContextMenuStrip();
        var dashboard = new ToolStripMenuItem("Open Companion dashboard", null, (_, _) => ShowDashboard());
        var openWeb = new ToolStripMenuItem("Open KeyPanel Web App", null, (_, _) => OpenWebApp());
        _statusItem = new ToolStripMenuItem("Status: Starting…") { Enabled = false };
        var showPin = new ToolStripMenuItem("Show pairing PIN", null, (_, _) => ShowPin());
        var copyPin = new ToolStripMenuItem("Copy pairing PIN", null, (_, _) => { Clipboard.SetText(_pin); _tray!.ShowBalloonTip(1800, "KeyPanel", "Pairing PIN copied.", ToolTipIcon.Info); });
        var copyTls = new ToolStripMenuItem("Copy TLS fingerprint", null, (_, _) => { Clipboard.SetText(_tlsPin); _tray!.ShowBalloonTip(1800, "KeyPanel", "TLS fingerprint copied.", ToolTipIcon.Info); });
        var exportTls = new ToolStripMenuItem("Export TLS certificate", null, (_, _) => ExportTlsCertificate());
        var openFirewall = new ToolStripMenuItem("Connection help", null, (_, _) => MessageBox.Show(
            "1. Connect your phone and PC to the same private Wi-Fi network.\\n2. Copy the TLS fingerprint from Show pairing PIN into the Android app.\\n3. Enter the PC IPv4 address and six-digit pairing PIN.\\n4. For the browser app, install the exported public certificate on the phone.\\n\\nSecure receiver: wss://<PC-IP>:" + Port + "/keypanel/\\nWeb app: https://<PC-IP>:" + WebPort,
            "KeyPanel connection help", MessageBoxButtons.OK, MessageBoxIcon.Information));
        var lockPc = new ToolStripMenuItem("Lock Windows", null, (_, _) => Native.Lock());
        var taskManager = new ToolStripMenuItem("Open Task Manager", null, (_, _) => Native.Launch("taskmgr.exe"));
        var explorer = new ToolStripMenuItem("Open File Explorer", null, (_, _) => Native.Launch("explorer.exe"));
        var notepad = new ToolStripMenuItem("Open Notepad", null, (_, _) => Native.Launch("notepad.exe"));
        var calculator = new ToolStripMenuItem("Open Calculator", null, (_, _) => Native.Launch("calc.exe"));
        var exit = new ToolStripMenuItem("Exit KeyPanel Companion", null, (_, _) => ExitApp());
        menu.Items.AddRange(new ToolStripItem[] { _statusItem, dashboard, openWeb, new ToolStripSeparator(), showPin, copyPin, copyTls, exportTls, openFirewall, new ToolStripSeparator(), lockPc, taskManager, explorer, notepad, calculator, new ToolStripSeparator(), exit });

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
        StartWebHost();
        Application.Run();
    }


    private static bool IsNetworkSetupComplete()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(SetupRegistryPath);
            return Convert.ToInt32(key?.GetValue(SetupRegistryValue, 0)) >= SetupVersion;
        }
        catch { return false; }
    }

    private static void ConfigureNetworkAndRelaunch()
    {
        try
        {
            ConfigureUrlReservation($"https://+:{Port}/keypanel/");
            ConfigureUrlReservation($"https://+:{WebPort}/");
            var certificate = EnsureTlsCertificate();
            var thumbprint = certificate.Thumbprint ?? throw new InvalidOperationException("TLS certificate thumbprint unavailable.");
            foreach (var tlsPort in new[] { Port, WebPort })
            {
                RunCommand("netsh.exe", $"http delete sslcert ipport=0.0.0.0:{tlsPort}", out _);
                RunElevatedCommand("netsh.exe", $"http add sslcert ipport=0.0.0.0:{tlsPort} certhash={thumbprint} appid={{6A6D0C5B-5F48-4F31-9A1E-3A1F53B2D98A}} certstorename=MY");
            }

            RunElevatedCommand("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command " +
                "\"$ErrorActionPreference='Stop'; " +
                "$rules=@(@{Name='KeyPanel Companion TCP 8765';Port=8765},@{Name='KeyPanel Web Host TCP 8443';Port=8443}); " +
                "foreach($r in $rules){$existing=Get-NetFirewallRule -DisplayName $r.Name -ErrorAction SilentlyContinue; " +
                "if($null -eq $existing){New-NetFirewallRule -DisplayName $r.Name -Direction Inbound -Action Allow -Protocol TCP -LocalPort $r.Port -Profile Private -ErrorAction Stop | Out-Null} " +
                "else{Set-NetFirewallRule -DisplayName $r.Name -Enabled True -Direction Inbound -Action Allow -Profile Private -ErrorAction Stop | Out-Null}}\"");

            using (var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(SetupRegistryPath))
            {
                key.SetValue(SetupRegistryValue, SetupVersion, Microsoft.Win32.RegistryValueKind.DWord);
                key.SetValue(TlsThumbprintValue, certificate.Thumbprint ?? "", Microsoft.Win32.RegistryValueKind.String);
            }

            var executable = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executable))
                Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory });

            MessageBox.Show(
                "KeyPanel secure network access is configured. The companion has been started.\\r\\n\\r\\n" +
                "Web app: https://<your-PC-IP>:8443\\r\\nSecure receiver: wss://<your-PC-IP>:8765/keypanel/\\r\\n\\r\\n" +
                "Use Show pairing PIN to copy the SHA-256 fingerprint into Android. Export TLS certificate for browser-based access.\\r\\n" +
                "Firewall access is limited to Private network profiles.",
                "KeyPanel setup complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "KeyPanel could not finish its one-time network setup.\\r\\n\\r\\n" + ex.Message +
                "\\r\\n\\r\\nNo setup-complete marker was written. You can run KeyPanel again to retry.",
                "KeyPanel setup failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }


    private static X509Certificate2 EnsureTlsCertificate()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        var now = DateTime.UtcNow;
        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest($"CN={Environment.MachineName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(Environment.MachineName);
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        foreach (var address in NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(x => x.Address)
            .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Distinct())
        {
            try { san.AddIpAddress(address); } catch { }
        }
        request.CertificateExtensions.Add(san.Build());
        using var generated = request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(5));
        store.Add(generated);
        using (var roots = new X509Store(StoreName.Root, StoreLocation.LocalMachine))
        {
            roots.Open(OpenFlags.ReadWrite);
            if (!roots.Certificates.Cast<X509Certificate2>().Any(x => string.Equals(x.Thumbprint, generated.Thumbprint, StringComparison.OrdinalIgnoreCase)))
                roots.Add(generated);
        }
        return store.Certificates.Find(X509FindType.FindByThumbprint, generated.Thumbprint, false)
            .OfType<X509Certificate2>().First();
    }

    private static string GetTlsPin(X509Certificate2 certificate) =>
        "sha256/" + Convert.ToBase64String(SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo()));

    private static void LoadTlsCertificate()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(SetupRegistryPath);
        var thumbprint = key?.GetValue(TlsThumbprintValue)?.ToString();
        if (string.IsNullOrWhiteSpace(thumbprint)) throw new InvalidOperationException("TLS certificate thumbprint is missing. Re-run the KeyPanel network setup.");
        using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly);
        _tlsCertificate = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, false)
            .OfType<X509Certificate2>().FirstOrDefault()
            ?? throw new InvalidOperationException("The KeyPanel TLS certificate is missing from the Windows certificate store. Re-run network setup.");
        _tlsPin = GetTlsPin(_tlsCertificate);
    }

    private static void ConfigureUrlReservation(string prefix)
    {
        // Query the complete URLACL table rather than the filtered netsh query.
        // On some Windows builds the filtered query returns no matching text even
        // though netsh add urlacl then fails with ERROR_ALREADY_EXISTS (183).
        string ListReservations() => RunCommand("netsh.exe", "http show urlacl", out var _);
        static bool HasExactReservation(string listing, string wanted)
        {
            foreach (var line in listing.Split(new[] { '\\r', '\\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = line.Trim();
                var separator = trimmed.IndexOf(':');
                if (separator < 0) continue;
                var value = trimmed[(separator + 1)..].Trim();
                if (string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        var listing = ListReservations();
        if (HasExactReservation(listing, prefix))
        {
            // This exact prefix is reserved for KeyPanel's own HTTP listener.
            // Replace only that exact URLACL so stale/incorrect permissions cannot
            // cause a repeat setup failure; unrelated reservations remain untouched.
            RunElevatedCommand("netsh.exe", $"http delete urlacl url={prefix}");
        }

        try
        {
            RunElevatedCommand("netsh.exe", $"http add urlacl url={prefix} sddl=D:(A;;GX;;;BU)");
        }
        catch (Exception addError)
        {
            // Another KeyPanel setup instance may have raced us. Re-enumerate the
            // full table; accept only the exact URL reservation, otherwise fail clearly.
            var afterAdd = ListReservations();
            if (HasExactReservation(afterAdd, prefix))
                return;

            throw new InvalidOperationException(
                $"Could not create the HTTP.sys URL reservation for {prefix}. " +
                $"Original error: {addError.Message}", addError);
        }
    }

    private static string RunElevatedCommand(string fileName, string arguments)
    {
        var output = RunCommand(fileName, arguments, out var exitCode);
        if (exitCode != 0)
            throw new InvalidOperationException($"{fileName} failed (exit code {exitCode}): {output}");
        return output;
    }

    private static string RunCommand(string fileName, string arguments, out int exitCode)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory
        }) ?? throw new InvalidOperationException($"Could not start {fileName}.");

        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        exitCode = process.ExitCode;
        return (stdout + Environment.NewLine + stderr).Trim();
    }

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
        copy.FlatAppearance.BorderColor = accent; copy.Click += (_, _) => { Clipboard.SetText(_pin); copy.Text = "Copied ✓"; };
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

    private static void OpenWebApp() => Process.Start(new ProcessStartInfo($"https://localhost:{WebPort}/") { UseShellExecute = true });

    private static void StartWebHost()
    {
        try
        {
            _webListener = new HttpListener();
            _webListener.Prefixes.Add($"https://+:{WebPort}/");
            _webListener.Start();
            _ = WebAcceptLoop();
            _tray?.ShowBalloonTip(2200, "KeyPanel Web", $"Web app is available at https://localhost:{WebPort}/ and on your local network.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            _webListener?.Close();
            _webListener = null;
            MessageBox.Show("The KeyPanel Web host could not start." + Environment.NewLine + Environment.NewLine + ex.Message + Environment.NewLine + Environment.NewLine + "Run Install-KeyPanel-Receiver.ps1 as administrator to configure TLS and ports 8765 and 8443, then restart the companion.", "KeyPanel Web host", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static async Task WebAcceptLoop()
    {
        while (_webListener?.IsListening == true && !_shutdown.IsCancellationRequested)
        {
            try
            {
                var context = await _webListener.GetContextAsync();
                _ = Task.Run(() => ServeWebFile(context));
            }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
        }
    }

    private static void ServeWebFile(HttpListenerContext context)
    {
        try
        {
            var path = Uri.UnescapeDataString(context.Request.Url?.AbsolutePath ?? "/").TrimStart('/');
            if (string.IsNullOrWhiteSpace(path)) path = "index.html";
            if (path.Contains("..", StringComparison.Ordinal) || path.Contains('\\') || path.StartsWith("/", StringComparison.Ordinal))
            { context.Response.StatusCode = 400; context.Response.Close(); return; }
            var resourceName = "KeyPanel.Web." + path.Replace('/', '.');
            using var stream = typeof(Program).Assembly.GetManifestResourceStream(resourceName);
            if (stream is null) { context.Response.StatusCode = 404; context.Response.Close(); return; }
            using var output = new MemoryStream();
            stream.CopyTo(output);
            var bytes = output.ToArray();
            var ext = Path.GetExtension(path).ToLowerInvariant();
            context.Response.ContentType = ext switch { ".html" => "text/html; charset=utf-8", ".css" => "text/css; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".json" or ".webmanifest" => "application/manifest+json", ".svg" => "image/svg+xml", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".ico" => "image/x-icon", _ => "application/octet-stream" };
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self' wss:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }
        catch { try { context.Response.Abort(); } catch { } }
    }

    private static void ExportTlsCertificate()
    {
        if (_tlsCertificate is null) { MessageBox.Show("TLS certificate is not loaded.", "KeyPanel", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "KeyPanel-Companion.cer");
        File.WriteAllBytes(path, _tlsCertificate.Export(X509ContentType.Cert));
        MessageBox.Show("Public TLS certificate exported to:\\n" + path + "\\n\\nInstall this certificate on Android only if you want to use the browser-based web app. The native Android app uses fingerprint pinning and does not need certificate installation.", "KeyPanel TLS certificate", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static void ShowPin() => MessageBox.Show(
        "Pair your Android KeyPanel app using this six-digit PIN:\r\n\r\n" + _pin + "\r\n\r\nTLS certificate fingerprint (paste into Android):\r\n" + _tlsPin + "\r\n\r\nUse Copy TLS fingerprint from the tray menu. The Android app verifies this certificate before sending the PIN.",
        "KeyPanel secure pairing", MessageBoxButtons.OK, MessageBoxIcon.Information);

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
        _listener.Prefixes.Add($"https://+:{Port}/keypanel/");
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
        // Browser WebSockets always send Origin and must match the TLS host.
        // Native Android OkHttp clients do not send Origin; they are protected by TLS pinning and PIN auth.
        if (string.IsNullOrWhiteSpace(origin)) return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var parsed) &&
               parsed.Scheme == "https" &&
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
                try
                {
                    using var doc = JsonDocument.Parse(ms.ToArray());
                    var root = doc.RootElement;
                    var type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
                    if (!authenticated)
                    {
                        var suppliedPin = type == "auth" && root.TryGetProperty("pin", out var p) ? p.GetString() ?? "" : "";
                        authenticated = TryAuthenticate(remoteKey, suppliedPin, pin);
                        await Send(socket, new { type = authenticated ? "auth.ok" : "auth.error", message = authenticated ? "Paired" : "Invalid PIN or temporarily locked" });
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
                    else if (type == "text.type")
                    {
                        var text = root.TryGetProperty("text", out var textValue) ? textValue.GetString() ?? "" : "";
                        if (text.Length == 0 || text.Length > 2000) { await Send(socket, new { type = "error", message = "Text must contain 1–2,000 characters" }); continue; }
                        Native.TypeText(text); await Send(socket, new { type = "ok", message = "Text entered" });
                    }
                    else if (type == "hotkey")
                    {
                        var combo = root.TryGetProperty("combo", out var comboValue) ? comboValue.GetString() ?? "" : "";
                        if (combo.Length > 64 || !Native.Hotkey(combo)) { await Send(socket, new { type = "error", message = "Unsupported keyboard shortcut" }); continue; }
                        await Send(socket, new { type = "ok" });
                    }
                    else if (type == "app.list")
                    {
                        var apps = GetInstalledShortcuts();
                        await Send(socket, new { type = "app.list", apps });
                    }
                    else if (type == "app.open")
                    {
                        var id = root.TryGetProperty("id", out var appId) ? appId.GetString() : null;
                        if (string.IsNullOrWhiteSpace(id) || !_installedShortcuts.TryGetValue(id, out var shortcut)) { await Send(socket, new { type = "error", message = "Shortcut not found. Refresh the installed-app list." }); continue; }
                        Native.LaunchShortcut(shortcut); await Send(socket, new { type = "ok", message = "Launching app" });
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
                        if (key.Length > 32 || !Native.Key(key)) { await Send(socket, new { type = "error", message = "Unsupported key" }); continue; }
                        await Send(socket, new { type = "ok" });
                    }
                    else if (type == "mouse.move") { Native.Move(root.GetProperty("dx").GetInt32(), root.GetProperty("dy").GetInt32()); }
                    else if (type == "mouse.click") { Native.Click(root.TryGetProperty("button", out var b) ? b.GetString() : "left"); await Send(socket, new { type = "ok" }); }
                    else if (type == "mouse.scroll") { Native.Scroll(root.GetProperty("delta").GetInt32()); }
                    else if (type == "media.get")
                    {
                        await Send(socket, await GetMediaState());
                    }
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
            finally { Interlocked.Decrement(ref _activeSockets); }
        }
    }

    private static async Task<object> GetMediaState()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager.GetCurrentSession();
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
    public static void Launch(string target) { var allowed = new[] { "taskmgr.exe", "explorer.exe", "notepad.exe", "calc.exe", "mspaint.exe", "ms-settings:" }; if (!allowed.Contains(target, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Launch target is not approved."); Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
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
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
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
    static void KeyEvent(ushort vk,bool up=false) { var x=new INPUT { type=1, U=new InputUnion { ki=new KEYBDINPUT { wVk=vk,dwFlags=up?2u:0u } } }; SendInput(1,new[]{x},Marshal.SizeOf<INPUT>()); }
    public static bool Key(string key) { ushort vk=key.ToUpperInvariant() switch { "ENTER"=>0x0D,"CLEAR"=>0x0C,"BACKSPACE"=>0x08,"TAB"=>0x09,"ESC"=>0x1B,"SPACE"=>0x20,"UP"=>0x26,"DOWN"=>0x28,"LEFT"=>0x25,"RIGHT"=>0x27,"PAGEUP"=>0x21,"PAGEDOWN"=>0x22,"NUMLOCK"=>0x90,"+"=>0xBB,"-"=>0xBD,"*"=>0x6A,"/"=>0x6F,"."=>0x6E, _ when key.Length==1 && char.IsAsciiLetterOrDigit(key[0]) => (ushort)char.ToUpperInvariant(key[0]), _=> (ushort)0 }; if(vk==0)return false; KeyEvent(vk); KeyEvent(vk,true); return true; }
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
        foreach (var mod in modifiers) KeyEvent(mod);
        KeyEvent(key); KeyEvent(key, true);
        foreach (var mod in modifiers.AsEnumerable().Reverse()) KeyEvent(mod, true);
        return true;
    }
    public static void TypeText(string text)
    {
        const uint KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;
        foreach (var ch in text)
        {
            if (ch == '\r') continue;
            if (ch == '\n') { KeyEvent(0x0D); KeyEvent(0x0D, true); continue; }
            if (ch == '\t') { KeyEvent(0x09); KeyEvent(0x09, true); continue; }
            var down = new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } };
            var up = new INPUT { type = 1, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } };
            SendInput(1, new[] { down }, Marshal.SizeOf<INPUT>());
            SendInput(1, new[] { up }, Marshal.SizeOf<INPUT>());
        }
    }
    public static void Media(int vk) { KeyEvent((ushort)vk); KeyEvent((ushort)vk,true); }
    public static void Move(int dx,int dy) { if(dx==0&&dy==0)return; var input=new INPUT { type=0,U=new InputUnion { mi=new MOUSEINPUT { dx=dx,dy=dy,dwFlags=0x0001 } } }; SendInput(1,new[]{input},Marshal.SizeOf<INPUT>()); }
    static void Mouse(uint flag,int data=0) { var x=new INPUT { type=0,U=new InputUnion { mi=new MOUSEINPUT { dwFlags=flag,mouseData=(uint)data } } }; SendInput(1,new[]{x},Marshal.SizeOf<INPUT>()); }
    public static void Click(string? b) { var (down,up)=b=="right"?(8u,16u):(2u,4u); Mouse(down); Mouse(up); }
    public static void Scroll(int d) => Mouse(0x0800,d);
}
