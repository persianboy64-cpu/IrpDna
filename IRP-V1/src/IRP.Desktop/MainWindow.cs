using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace AryaContractorManagement;

public sealed class MainWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ToolStripStatusLabel _status = new("در حال راه‌اندازی نسخه آفلاین آریا...");
    private readonly string _dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Data");
    private Process? _server;
    private bool _updateCheckRunning;
    private const string LocalUrl = "http://127.0.0.1:5187";
    private const string UpdateManifestUrl = "https://github.com/persianboy64-cpu/IrpDna/releases/latest/download/arya-update.json";
    private static readonly HttpClient UpdateHttp = new() { Timeout = TimeSpan.FromMinutes(30) };
    private readonly bool _lanMode = Environment.GetCommandLineArgs().Any(x => string.Equals(x, "--lan", StringComparison.OrdinalIgnoreCase));

    public MainWindow()
    {
        Text = "سامانه هوشمند مدیریت پیمانکار آریا";
        WindowState = FormWindowState.Maximized;
        MinimumSize = new Size(1024, 700);
        StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.No;
        BackColor = Color.FromArgb(16, 28, 51);
        Icon = SystemIcons.Application;

        var menu = new MenuStrip { BackColor = Color.FromArgb(235, 240, 248), RightToLeft = RightToLeft.Yes };
        var appMenu = new ToolStripMenuItem("برنامه");
        var updateItem = new ToolStripMenuItem("بررسی بروزرسانی");
        updateItem.Click += async (_, _) => await CheckForUpdatesAsync(showNoUpdate: true);
        appMenu.DropDownItems.Add(updateItem);
        menu.Items.Add(appMenu);

        var strip = new StatusStrip { SizingGrip = false, BackColor = Color.FromArgb(16, 28, 51), ForeColor = Color.White };
        _status.ForeColor = Color.White;
        strip.Items.Add(_status);
        Controls.Add(_web);
        Controls.Add(menu);
        Controls.Add(strip);
        strip.Dock = DockStyle.Bottom;
        menu.Dock = DockStyle.Top;

        Load += async (_, _) => await InitializeOfflineAsync();
        FormClosed += (_, _) => StopLocalServer();
    }

    private async Task InitializeOfflineAsync()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            var serverDirectory = Path.Combine(AppContext.BaseDirectory, "LocalServer");
            var serverExe = Path.Combine(serverDirectory, "IRP.Api.exe");
            if (!File.Exists(serverExe))
                throw new FileNotFoundException("فایل سرویس محلی در بسته نصب پیدا نشد.", serverExe);

            var databasePath = Path.Combine(_dataDirectory, "arya.db");
            var start = new ProcessStartInfo(serverExe)
            {
                WorkingDirectory = serverDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            start.Environment["ASPNETCORE_URLS"] = _lanMode ? "http://0.0.0.0:5187" : LocalUrl;
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["IRP_STORAGE"] = "sqlite";
            start.Environment["ConnectionStrings__Irp"] = "Data Source=" + databasePath;
            start.Environment["Jwt__Issuer"] = "Arya.Local";
            start.Environment["Jwt__Audience"] = "Arya.Desktop";
            start.Environment["Jwt__SigningKey"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(48));
            start.Environment["IRP_ADMIN_USERNAME"] = "admin";
            start.Environment["IRP_ADMIN_PASSWORD"] = "Arya@12345";
            start.Environment["Cors__Origins__0"] = LocalUrl;

            _server = Process.Start(start) ?? throw new InvalidOperationException("سرویس محلی اجرا نشد.");
            _status.Text = "در حال آماده‌سازی پایگاه‌داده محلی...";
            await WaitForServerAsync();

            var userData = Path.Combine(_dataDirectory, "WebView2");
            Directory.CreateDirectory(userData);
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
            await _web.EnsureCoreWebView2Async(environment);
            _web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            _web.CoreWebView2.Settings.IsZoomControlEnabled = true;
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
                    (uri.Scheme == Uri.UriSchemeMailto || uri.Scheme == "tel"))
                {
                    e.Cancel = true;
                    Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
                }
                else if (uri is not null && uri.Host != "127.0.0.1" && uri.Host != "localhost")
                {
                    e.Cancel = true;
                }
            };
            _web.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                _status.Text = e.IsSuccess
                    ? (_lanMode ? "میزبان شبکه آریا فعال است | پایگاه‌داده SQLite محلی" : "نسخه آفلاین فعال است | پایگاه‌داده محلی SQLite")
                    : "بارگذاری رابط آریا ناموفق بود.";
            };
            _web.Source = new Uri(LocalUrl);

            if (_lanMode)
            {
                var addresses = GetLanAddresses();
                var message = addresses.Count == 0
                    ? "نشانی IPv4 شبکه پیدا نشد."
                    : string.Join(Environment.NewLine, addresses.Select(x => "http://" + x + ":5187"));
                BeginInvoke(new Action(() => MessageBox.Show(this,
                    "میزبان شبکه آریا فعال شد. دستگاه‌های متصل به همین شبکه می‌توانند از نشانی زیر وارد شوند.\n\n"
                    + message + "\n\nپورت 5187 باید در فایروال مجاز باشد.",
                    "حالت شبکه محلی", MessageBoxButtons.OK, MessageBoxIcon.Information)));
            }

            // Check quietly at startup; users can also run the check from the Program menu.
            _ = CheckForUpdatesAsync(showNoUpdate: false);
        }
        catch (Exception ex)
        {
            _status.Text = "راه‌اندازی نسخه آفلاین ناموفق بود.";
            MessageBox.Show(
                "برنامه نتوانست سرویس و پایگاه‌داده محلی را راه‌اندازی کند.\n\n" + ex.Message,
                "سامانه آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task CheckForUpdatesAsync(bool showNoUpdate)
    {
        if (_updateCheckRunning) return;
        _updateCheckRunning = true;
        try
        {
            _status.Text = "در حال بررسی نسخه جدید...";
            using var response = await UpdateHttp.GetAsync(UpdateManifestUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var manifest = await response.Content.ReadFromJsonAsync<UpdateManifest>();
            if (manifest is null || !Version.TryParse(NormalizeVersion(manifest.Version), out var latest))
                throw new InvalidDataException("اطلاعات نسخه جدید معتبر نیست.");
            var current = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
            if (latest <= current)
            {
                _status.Text = "نسخه آریا به‌روز است.";
                if (showNoUpdate)
                    MessageBox.Show(this, "نسخه فعلی برنامه به‌روز است.\nنسخه: " + current.ToString(3),
                        "بررسی بروزرسانی", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var deltaBaseMatches =
                Version.TryParse(NormalizeVersion(manifest.DeltaFromVersion), out var deltaBaseVersion) &&
                deltaBaseVersion == current;
            var useDelta = manifest.IsDelta && deltaBaseMatches;
            var selectedUrl = useDelta
                ? manifest.DownloadUrl
                : (!string.IsNullOrWhiteSpace(manifest.FullDownloadUrl) ? manifest.FullDownloadUrl : manifest.DownloadUrl);
            var selectedHash = useDelta
                ? manifest.Sha256
                : (!string.IsNullOrWhiteSpace(manifest.FullSha256) ? manifest.FullSha256 : manifest.Sha256);
            var selectedSize = useDelta
                ? manifest.SizeBytes
                : (manifest.FullSizeBytes > 0 ? manifest.FullSizeBytes : manifest.SizeBytes);

            if (!Uri.TryCreate(selectedUrl, UriKind.Absolute, out var downloadUri) ||
                downloadUri.Scheme != Uri.UriSchemeHttps ||
                downloadUri.Host != "github.com" ||
                !IsSha256(selectedHash))
                throw new InvalidDataException("نشانی یا شناسه صحت فایل به‌روزرسانی معتبر نیست.");

            var notes = string.IsNullOrWhiteSpace(manifest.ReleaseNotes) ? "بهبودها و اصلاحات نسخه جدید." : manifest.ReleaseNotes;
            var updateKind = useDelta ? "به‌روزرسانی کم‌حجم (فقط فایل‌های تغییرکرده)" : "بسته کامل (برای نسخه‌های قدیمی‌تر)";
            var answer = MessageBox.Show(this,
                "نسخه جدید آریا منتشر شده است.\n\nنسخه فعلی: " + current.ToString(3)
                + "\nنسخه جدید: " + latest.ToString(3)
                + "\nروش دریافت: " + updateKind
                + (selectedSize > 0 ? "\nحجم دانلود: " + FormatBytes(selectedSize) : "")
                + "\n\nتغییرات:\n" + notes
                + "\n\nپس از دانلود، برنامه بسته و نسخه جدید نصب می‌شود. پایگاه‌داده و اطلاعات شما در مسیر جداگانه باقی می‌ماند.\n\nاکنون به‌روزرسانی شود؟",
                "به‌روزرسانی آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer != DialogResult.Yes)
            {
                _status.Text = "به‌روزرسانی به زمان دیگری موکول شد.";
                return;
            }

            await DownloadAndInstallUpdateAsync(downloadUri, selectedHash);
        }
        catch (HttpRequestException)
        {
            _status.Text = "بررسی به‌روزرسانی به اتصال اینترنت نیاز دارد.";
            if (showNoUpdate) MessageBox.Show(this, "برای بررسی نسخه جدید، اتصال اینترنت را بررسی کنید.",
                "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (TaskCanceledException)
        {
            _status.Text = "بررسی یا دانلود به‌روزرسانی لغو شد.";
        }
        catch (Exception ex)
        {
            _status.Text = "بررسی به‌روزرسانی ناموفق بود.";
            if (showNoUpdate) MessageBox.Show(this, "بررسی به‌روزرسانی انجام نشد.\n\n" + ex.Message,
                "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _updateCheckRunning = false;
        }
    }

    private async Task DownloadAndInstallUpdateAsync(Uri downloadUri, string expectedHash)
    {
        var updateDirectory = Path.Combine(_dataDirectory, "Updates");
        Directory.CreateDirectory(updateDirectory);
        var archivePath = Path.Combine(updateDirectory, "arya-update-" + Guid.NewGuid().ToString("N") + ".zip");
        using var progressDialog = new UpdateProgressDialog();
        progressDialog.Show(this);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, downloadUri);
            using var response = await UpdateHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, progressDialog.CancellationToken);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var input = await response.Content.ReadAsStreamAsync(progressDialog.CancellationToken);
            await using var output = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 128, useAsync: true);
            var buffer = new byte[1024 * 128];
            long received = 0;
            while (true)
            {
                var count = await input.ReadAsync(buffer, progressDialog.CancellationToken);
                if (count == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, count), progressDialog.CancellationToken);
                received += count;
                progressDialog.Report(received, total);
            }
            await output.FlushAsync(progressDialog.CancellationToken);
            progressDialog.Complete();
        }
        catch
        {
            try { if (File.Exists(archivePath)) File.Delete(archivePath); } catch { }
            throw;
        }

        await using (var file = File.OpenRead(archivePath))
        {
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(file));
            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actualHash), Convert.FromHexString(expectedHash)))
                throw new InvalidDataException("فایل دانلودشده با اطلاعات انتشار مطابقت ندارد؛ نصب متوقف شد.");
        }

        var helperDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AryaContractorManagement", "Updater");
        Directory.CreateDirectory(helperDirectory);
        var helperName = "AryaUpdater-" + Guid.NewGuid().ToString("N") + ".exe";
        var helperPath = Path.Combine(helperDirectory, helperName);
        using (var package = ZipFile.OpenRead(archivePath))
        {
            var updaterEntry = package.GetEntry("AryaUpdater.exe")
                ?? throw new InvalidDataException("ابزار نصب در بسته به‌روزرسانی پیدا نشد.");
            await using var updaterInput = updaterEntry.Open();
            await using var updaterOutput = new FileStream(helperPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await updaterInput.CopyToAsync(updaterOutput);
        }

        var start = new ProcessStartInfo(helperPath) { UseShellExecute = true, WorkingDirectory = helperDirectory };
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        start.ArgumentList.Add(archivePath);
        start.ArgumentList.Add(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        start.ArgumentList.Add(expectedHash);
        if (_lanMode) start.ArgumentList.Add("--lan");
        var updaterProcess = Process.Start(start) ?? throw new InvalidOperationException("ابزار نصب به‌روزرسانی اجرا نشد.");
        updaterProcess.Dispose();
        _status.Text = "به‌روزرسانی آماده نصب است؛ برنامه در حال بسته‌شدن...";
        Close();
    }

    private static string NormalizeVersion(string value)
    {
        var parts = (value ?? "").Split('.');
        return parts.Length == 3 ? value + ".0" : value;
    }

    private static bool IsSha256(string value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return size.ToString("0.0") + " " + units[unit];
    }

    private static List<string> GetLanAddresses()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
            .Select(a => a.Address.ToString()).Distinct().ToList();
    }

    private async Task WaitForServerAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        for (var attempt = 0; attempt < 60; attempt++)
        {
            if (_server is null || _server.HasExited)
                throw new InvalidOperationException("سرویس محلی متوقف شد. فایل‌های بسته نصب را دوباره استخراج کنید.");
            try
            {
                using var response = await client.GetAsync(LocalUrl + "/health");
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }
            await Task.Delay(500);
        }
        throw new TimeoutException("سرویس محلی در زمان مقرر آماده نشد.");
    }

    private void StopLocalServer()
    {
        try
        {
            if (_server is { HasExited: false }) _server.Kill(entireProcessTree: true);
            _server?.Dispose();
        }
        catch { }
    }

    private sealed class UpdateManifest
    {
        public string Version { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public string ReleaseNotes { get; set; } = "";
        public long SizeBytes { get; set; }
        public bool IsDelta { get; set; }
        public string DeltaFromVersion { get; set; } = "";
        public string FullDownloadUrl { get; set; } = "";
        public string FullSha256 { get; set; } = "";
        public long FullSizeBytes { get; set; }
    }

    private sealed class UpdateProgressDialog : Form
    {
        private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 24, Style = ProgressBarStyle.Marquee };
        private readonly Label _label = new() { Dock = DockStyle.Top, Height = 36, Text = "در حال دریافت فایل به‌روزرسانی...", TextAlign = ContentAlignment.MiddleCenter };
        private readonly Button _cancel = new() { Text = "لغو دانلود", Dock = DockStyle.Bottom, Height = 34 };
        private readonly CancellationTokenSource _cts = new();
        private bool _allowClose;
        public CancellationToken CancellationToken => _cts.Token;

        public UpdateProgressDialog()
        {
            Text = "دریافت به‌روزرسانی آریا";
            Width = 430;
            Height = 155;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            RightToLeft = RightToLeft.Yes;
            Controls.Add(_bar);
            Controls.Add(_label);
            Controls.Add(_cancel);
            _cancel.Click += (_, _) => _cts.Cancel();
            FormClosing += (_, e) =>
            {
                if (!_allowClose && !_cts.IsCancellationRequested)
                {
                    _cts.Cancel();
                    e.Cancel = true;
                }
            };
        }

        public void Complete()
        {
            _allowClose = true;
            if (!IsDisposed) Close();
        }

        public void Report(long received, long? total)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(() => Report(received, total))); return; }
            if (total is > 0)
            {
                _bar.Style = ProgressBarStyle.Continuous;
                _bar.Maximum = 1000;
                _bar.Value = (int)Math.Clamp(received * 1000 / total.Value, 0, 1000);
                _label.Text = $"دریافت {FormatBytes(received)} از {FormatBytes(total.Value)}";
            }
            else
            {
                _bar.Style = ProgressBarStyle.Marquee;
                _label.Text = "دریافت‌شده: " + FormatBytes(received);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _cts.Dispose();
            base.Dispose(disposing);
        }
    }
}
