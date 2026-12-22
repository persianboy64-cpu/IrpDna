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
using System.Drawing.Imaging;
using System.Text;
using System.IO.Pipes;

namespace AryaContractorManagement;

public sealed class MainWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ToolStripStatusLabel _status = new("در حال راه‌اندازی نسخه آفلاین آریا...") { Spring = true };
    private readonly ToolStripStatusLabel _updateDetails = new("") { AutoSize = true };
    private readonly ToolStripButton _cancelUpdate = new("✕") { ToolTipText = "لغو دانلود به‌روزرسانی", Visible = false };
    private readonly ToolStripButton _stopUpdate = new("■") { ToolTipText = "توقف دریافت به‌روزرسانی", Visible = false };
    private readonly ToolStripButton _rollbackUpdate = new("بازگشت به نسخه پایدار قبلی") { ToolTipText = "بازگردانی نسخه قبلی آریا به‌صورت آفلاین", Visible = false };
    private readonly ToolStripButton _diagnosticsButton = new("خطایابی آنلاین") { ToolTipText = "مشاهده و خروجی گزارش خطایابی" };
    private readonly ToolStripButton _uiTestButton = new("تست خودکار رابط") { ToolTipText = "ثبت و ارسال تصاویر کم‌حجم صفحات برنامه" };
    private int _uiTestRunning;
    private CancellationTokenSource? _updateDownloadCts;
    private string _downloadingVersion = "";
    private readonly ToolStripProgressBar _updateProgress = new() { AutoSize = false, Width = 125, Minimum = 0, Maximum = 1000, Height = 7, Visible = false };
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 30000 };
    private UpdatePreferences _updatePreferences = new();
    private DateTime _nextAutomaticCheckAt = DateTime.MinValue;
    private bool _pendingUpdateReady;
    private TaskCompletionSource<bool>? _updatePreparationCompletion;
    private int _updatePreparationRunning;
    private const string UpdatePreparationPipeName = "Arya.Update.Prepare";
    private readonly string _dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Data");
    private Process? _server;
    private bool _updateCheckRunning;
    private string _declinedAutomaticUpdateVersion = "";
    private int _webRecoveryAttempts;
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
        RightToLeft = RightToLeft.Yes;
        BackColor = Color.FromArgb(16, 28, 51);
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;

        var strip = new StatusStrip { SizingGrip = false, BackColor = Color.FromArgb(16, 28, 51), ForeColor = Color.White, RightToLeft = RightToLeft.Yes };
        _status.ForeColor = Color.White;
        strip.Items.Add(_status);
        strip.Items.Add(_updateProgress);
        strip.Items.Add(_updateDetails);
        strip.Items.Add(_rollbackUpdate);
        strip.Items.Add(_diagnosticsButton);
        _diagnosticsButton.Click += (_, _) => ShowDiagnostics();
        strip.Items.Add(_uiTestButton);
        _uiTestButton.Click += async (_, _) => await RunUiScreenshotTestAsync();
        strip.Items.Add(_stopUpdate);
        strip.Items.Add(_cancelUpdate);
        _cancelUpdate.Click += (_, _) => CancelUpdateDownload();
        _stopUpdate.Click += (_, _) => CancelUpdateDownload();
        _rollbackUpdate.Click += (_, _) => RollbackToPreviousVersion();
        Controls.Add(_web);
        Controls.Add(strip);
        strip.Dock = DockStyle.Bottom;

        _updateTimer.Tick += async (_, _) => await RunScheduledUpdateCheckAsync();
        Load += async (_, _) => { DiagnosticService.Record("window.load"); await InitializeOfflineAsync(); };
        FormClosed += (_, _) => { _updateTimer.Stop(); StopLocalServer(); };
        _ = ListenForUpdatePreparationAsync();
    }

    private async Task InitializeOfflineAsync()
    {
        try
        {
            DiagnosticService.Record("startup.begin", new { baseDirectory = AppContext.BaseDirectory, lanMode = _lanMode });
            Directory.CreateDirectory(_dataDirectory);
            UpdateRollbackButton();
            if (Directory.Exists(RollbackDirectory)) PrepareRollbackLauncher();
            _updatePreferences = LoadUpdatePreferences();
            _nextAutomaticCheckAt = DateTime.Now.AddSeconds(15);
            var serverDirectory = Path.Combine(AppContext.BaseDirectory, "LocalServer");
            var serverExe = Path.Combine(serverDirectory, "IRP.Api.exe");
            if (!File.Exists(serverExe))
                throw new FileNotFoundException("فایل سرویس محلی در بسته نصب پیدا نشد.", serverExe);

            var databaseConfigPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "AryaContractorManagement", "database.json");
            if (!File.Exists(databaseConfigPath))
                throw new FileNotFoundException("تنظیمات پایگاه‌داده PostgreSQL نصب نشده است.", databaseConfigPath);
            using var databaseConfig = JsonDocument.Parse(await File.ReadAllTextAsync(databaseConfigPath));
            var databaseConnection = databaseConfig.RootElement.GetProperty("connectionString").GetString();
            if (string.IsNullOrWhiteSpace(databaseConnection))
                throw new InvalidDataException("رشته اتصال PostgreSQL معتبر نیست.");

            var start = new ProcessStartInfo(serverExe)
            {
                WorkingDirectory = serverDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var lanAddresses = _lanMode ? GetLanAddresses() : [];
            var listenUrls = _lanMode
                ? string.Join(";", new[] { LocalUrl }.Concat(lanAddresses.Select(address => "http://" + address + ":5187")))
                : LocalUrl;
            start.Environment["ASPNETCORE_URLS"] = listenUrls;
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            // Windows builds must always use real per-user authentication. Preview bypass is reserved for the isolated hosted preview.
            start.Environment["IRP_PREVIEW_AUTH_BYPASS"] = "false";
            start.Environment["ConnectionStrings__Irp"] = databaseConnection;
            start.Environment["Jwt__Issuer"] = "Arya.Local";
            start.Environment["Jwt__Audience"] = "Arya.Desktop";
            start.Environment["Jwt__SigningKey"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(48));
            start.Environment["IRP_ADMIN_USERNAME"] = "admin";
            start.Environment["IRP_ADMIN_PASSWORD"] = "Arya@12345";
            start.Environment["Cors__Origins__0"] = LocalUrl;

            _server = Process.Start(start) ?? throw new InvalidOperationException("سرویس محلی اجرا نشد.");
            _server.OutputDataReceived += (_, e) => CaptureLocalServerLog(e.Data, "stdout");
            _server.ErrorDataReceived += (_, e) => CaptureLocalServerLog(e.Data, "stderr");
            _server.BeginOutputReadLine();
            _server.BeginErrorReadLine();
            DiagnosticService.Record("local-server.started", new { processId = _server.Id });
            _status.Text = "در حال آماده‌سازی پایگاه‌داده محلی...";
            await WaitForServerAsync();
            // Remove the abandoned SQLite store only after PostgreSQL reports healthy.
            foreach (var legacyFile in new[] { "arya.db", "arya.db-wal", "arya.db-shm" })
            {
                var legacyPath = Path.Combine(_dataDirectory, legacyFile);
                if (File.Exists(legacyPath)) File.Delete(legacyPath);
            }

            await EnsureWebView2RuntimeAsync();

            var userData = Path.Combine(_dataDirectory, "WebView2");
            Directory.CreateDirectory(userData);
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
            await _web.EnsureCoreWebView2Async(environment);
            _web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            _web.CoreWebView2.Settings.IsZoomControlEnabled = true;
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.ScriptDialogOpening += (_, e) =>
            {
                const string caption = "سامانه آریا";
                if (e.Kind == CoreWebView2ScriptDialogKind.Alert)
                {
                    FormMessageBox.Show(this, e.Message, caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    e.Accept();
                }
                else if (e.Kind == CoreWebView2ScriptDialogKind.Confirm)
                {
                    if (FormMessageBox.Show(this, e.Message, caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        e.Accept();
                }
                else if (e.Kind == CoreWebView2ScriptDialogKind.Prompt)
                {
                    if (FormMessageBox.Prompt(this, e.Message, caption, e.DefaultText, out var value))
                    {
                        e.ResultText = value;
                        e.Accept();
                    }
                }
            };
            await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(DiagnosticScript);
            DiagnosticService.Record("webview.initialized", new { runtime = _web.CoreWebView2.Environment.BrowserVersionString });
            _web.CoreWebView2.WebMessageReceived += (_, e) => HandleWebMessage(e.WebMessageAsJson);
            _web.CoreWebView2.NavigationStarting += (_, e) =>
            {
                DiagnosticService.Record("webview.navigation.start", new { uri = new Uri(e.Uri).GetLeftPart(UriPartial.Path) });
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
                DiagnosticService.Record("webview.navigation.completed", new { success = e.IsSuccess, webError = e.WebErrorStatus.ToString() }, e.IsSuccess ? "info" : "error");
                if (!e.IsSuccess && _webRecoveryAttempts < 1)
                {
                    _webRecoveryAttempts++;
                    DiagnosticService.Record("recovery.webview.reload", new { attempt = _webRecoveryAttempts }, "warning");
                    BeginInvoke(new Action(() => _web.CoreWebView2?.Reload()));
                }
                else if (e.IsSuccess) _webRecoveryAttempts = 0;
                _status.Text = e.IsSuccess
                    ? (_lanMode ? "میزبان شبکه آریا فعال است | PostgreSQL محلی" : "نسخه آفلاین فعال است | PostgreSQL محلی")
                    : "بارگذاری رابط آریا ناموفق بود.";
                if (e.IsSuccess) SendUpdatePreferencesToWebView();
            };
            _web.Source = new Uri(LocalUrl);
            DiagnosticService.Record("startup.completed", new { localUrl = LocalUrl });
            _updateTimer.Start();

            if (_lanMode)
            {
                var addresses = lanAddresses;
                var message = addresses.Count == 0
                    ? "نشانی IPv4 شبکه پیدا نشد."
                    : string.Join(Environment.NewLine, addresses.Select(x => "http://" + x + ":5187"));
                BeginInvoke(new Action(() => FormMessageBox.Show(this,
                    "میزبان شبکه آریا فعال شد. دستگاه‌های متصل به همین شبکه می‌توانند از نشانی زیر وارد شوند.\n\n"
                    + message + "\n\nپورت 5187 باید در فایروال مجاز باشد.",
                    "حالت شبکه محلی", MessageBoxButtons.OK, MessageBoxIcon.Information)));
            }

            // Scheduled silent checks run only inside the time window chosen in Settings.
        }
        catch (Exception ex)
        {
            DiagnosticService.Exception("startup", ex);
            _status.Text = "راه‌اندازی نسخه آفلاین ناموفق بود.";
            FormMessageBox.Show(
                "برنامه نتوانست سرویس و پایگاه‌داده محلی را راه‌اندازی کند.\n\n" + ex.Message,
                "سامانه آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void CaptureLocalServerLog(string? line, string stream)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var severity = line.StartsWith("fail:", StringComparison.OrdinalIgnoreCase) ||
                       line.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase)
            ? "error"
            : line.StartsWith("warn:", StringComparison.OrdinalIgnoreCase) ? "warning" : "info";
        var category = System.Text.RegularExpressions.Regex.Match(line, @"^(?:fail|warn|info|dbug):\s+([^\[]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value.Trim();
        var exceptionMatch = System.Text.RegularExpressions.Regex.Match(line, @"\b([A-Za-z_][A-Za-z0-9_.]*(?:Exception|Error))\s*:?\s*(.*)$");
        var exceptionType = exceptionMatch.Groups[1].Value;
        var exceptionMessage = DiagnosticCloudUploader.SanitizeText(exceptionMatch.Groups[2].Value, 800);
        if (severity == "error" || severity == "warning" || !string.IsNullOrWhiteSpace(exceptionType))
            DiagnosticService.Record("local-server.log", new { stream, severity, category, exceptionType, message = exceptionMessage },
                severity == "error" || !string.IsNullOrWhiteSpace(exceptionType) ? "error" : "warning");
    }

    private async Task CheckForUpdatesAsync(bool showNoUpdate, bool automatic = false)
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
                if (showNoUpdate) _updateDetails.Text = "نسخه " + FormMessageBox.PersianDigits(current.ToString(3)) + " به‌روز است.";
                return;
            }

            var deltaBaseMatches = manifest.GetDeltaFromVersions().Any(version =>
                Version.TryParse(NormalizeVersion(version), out var supportedBase) && supportedBase == current) ||
                (Version.TryParse(NormalizeVersion(manifest.DeltaFromVersion), out var legacyBase) && legacyBase == current);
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

            // Reuse a completed download from the shared Updates folder before offering a new transfer.
            var updateDirectory = Path.Combine(_dataDirectory, "Updates");
            var safeVersion = string.Concat(latest.ToString(3).Where(char.IsLetterOrDigit));
            var cachedName = useDelta ? "Arya-Delta-" + safeVersion + ".exe" : "Arya-Setup-" + safeVersion + ".exe";
            var cachedInstaller = Path.Combine(updateDirectory, cachedName);
            var cachedIsValid = false;
            var completedPartial = cachedInstaller + ".download";
            if (!File.Exists(cachedInstaller) && File.Exists(completedPartial))
            {
                var partialInfo = new FileInfo(completedPartial);
                if (selectedSize <= 0 || partialInfo.Length == selectedSize)
                {
                    await using var partialStream = File.OpenRead(completedPartial);
                    var partialHash = Convert.ToHexString(await SHA256.HashDataAsync(partialStream));
                    if (string.Equals(partialHash, selectedHash, StringComparison.OrdinalIgnoreCase))
                        File.Move(completedPartial, cachedInstaller, overwrite: true);
                    else
                    {
                        try { File.Delete(completedPartial); } catch { }
                    }
                }
            }
            if (File.Exists(cachedInstaller))
            {
                var cachedInfo = new FileInfo(cachedInstaller);
                if (selectedSize <= 0 || cachedInfo.Length == selectedSize)
                {
                    await using var cachedStream = File.OpenRead(cachedInstaller);
                    var cachedHash = Convert.ToHexString(await SHA256.HashDataAsync(cachedStream));
                    cachedIsValid = string.Equals(cachedHash, selectedHash, StringComparison.OrdinalIgnoreCase);
                }
                if (!cachedIsValid)
                {
                    try { File.Delete(cachedInstaller); } catch { }
                }
            }

            var versionText = latest.ToString(3);
            var notes = string.IsNullOrWhiteSpace(manifest.ReleaseNotes) ? "بهبودها و اصلاحات نسخه جدید." : manifest.ReleaseNotes;
            var updateKind = useDelta ? "به‌روزرسانی کم‌حجم (فقط فایل‌های تغییرکرده)" : "بسته کامل (برای نسخه‌های قدیمی‌تر)";
            _updateDetails.Text = "نسخه جدید " + FormMessageBox.PersianDigits(versionText) + " · " + updateKind;

            // Scheduled checks may discover an update, but they must never authorize a download.
            // A declined automatic offer is suppressed for this version until the user checks manually.
            if (automatic && string.Equals(_declinedAutomaticUpdateVersion, versionText, StringComparison.OrdinalIgnoreCase))
            {
                _status.Text = "نسخه جدید شناسایی شده است؛ دانلود آن قبلاً رد شده و بدون تأیید شما آغاز نمی‌شود.";
                DiagnosticService.Record("update.download.declined_previously", new { version = versionText, automatic = true });
                return;
            }

            var sizeText = selectedSize > 0 ? FormatBytes(selectedSize) : "نامشخص";
            var cachedText = cachedIsValid
                ? "فایل این نسخه از قبل دریافت و صحت‌سنجی شده است."
                : "حجم دریافت: " + sizeText;
            var approval = FormMessageBox.Show(this,
                "نسخه جدید آریا " + FormMessageBox.PersianDigits(versionText) + " در دسترس است.\n\n" +
                updateKind + "\n" + cachedText + "\n\n" +
                "شرح تغییرات:\n" + notes + "\n\n" +
                "آیا اجازه می‌دهید دانلود به‌روزرسانی آغاز و پس از دریافت، نصب‌کننده اجرا شود؟",
                "تأیید دانلود به‌روزرسانی آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (approval != DialogResult.Yes)
            {
                if (automatic) _declinedAutomaticUpdateVersion = versionText;
                _status.Text = "دانلود آغاز نشد؛ برنامه بدون تغییر به کار خود ادامه می‌دهد.";
                DiagnosticService.Record("update.download.declined", new { version = versionText, automatic });
                return;
            }

            _declinedAutomaticUpdateVersion = "";
            _status.Text = cachedIsValid
                ? "تأیید شد؛ فایل موجود بررسی و نصب‌کننده اجرا می‌شود."
                : "تأیید شد؛ دانلود به‌روزرسانی آغاز می‌شود و برنامه قابل استفاده می‌ماند.";
            DiagnosticService.Record("update.download.approved", new { version = versionText, automatic, cached = cachedIsValid });
            await DownloadAndInstallUpdateAsync(downloadUri, selectedHash, selectedSize, silent: false, useDelta, versionText);
        }
        catch (HttpRequestException ex)
        {
            _updateProgress.Visible = false;
            _updateDetails.Text = "";
            var statusCode = ex.StatusCode;
            var message = statusCode == HttpStatusCode.NotFound
                ? "فایل اطلاعات به‌روزرسانی در انتشار فعلی پیدا نشد؛ انتشار ناقص است."
                : statusCode.HasValue
                    ? "سرور به‌روزرسانی پاسخ ناموفق داد (HTTP " + (int)statusCode.Value + ")."
                    : "ارتباط با سرور به‌روزرسانی برقرار نشد؛ اتصال اینترنت یا دسترسی به GitHub را بررسی کنید.";
            _status.Text = message;
            if (showNoUpdate) _updateDetails.Text = message;
            DiagnosticService.Record("update.check.http_failed",
                new { statusCode = statusCode.HasValue ? (int?)statusCode.Value : null, exception = ex.GetType().Name },
                statusCode == HttpStatusCode.NotFound || (statusCode.HasValue && (int)statusCode.Value >= 500) ? "error" : "warning");
        }
        catch (TaskCanceledException)
        {
            _updateProgress.Visible = false;
            _updateDetails.Text = "";
            _cancelUpdate.Visible = false;
            _stopUpdate.Visible = false;
            _updateDownloadCts?.Dispose();
            _updateDownloadCts = null;
            _status.Text = "دانلود به‌روزرسانی لغو شد.";
        }
        catch (Exception ex)
        {
            _updateProgress.Visible = false;
            _updateDetails.Text = "";
            _cancelUpdate.Visible = false;
            _stopUpdate.Visible = false;
            _updateDownloadCts?.Dispose();
            _updateDownloadCts = null;
            _status.Text = "بررسی به‌روزرسانی ناموفق بود.";
            if (showNoUpdate) _updateDetails.Text = "خطا در بررسی نسخه جدید: " + ex.Message;
        }
        finally
        {
            _updateCheckRunning = false;
        }
    }

    private async Task DownloadAndInstallUpdateAsync(Uri downloadUri, string expectedHash, long expectedSize, bool silent, bool useDelta, string version)
    {
        var updateDirectory = Path.Combine(_dataDirectory, "Updates");
        Directory.CreateDirectory(updateDirectory);
        var safeVersion = string.Concat(version.Where(char.IsLetterOrDigit));
        var updateFileName = useDelta ? "Arya-Delta-" + safeVersion + ".exe" : "Arya-Setup-" + safeVersion + ".exe";
        var installerPath = Path.Combine(updateDirectory, updateFileName);
        var partialPath = installerPath + ".download";
        var metadataPath = installerPath + ".json";
        _updateDownloadCts?.Dispose();
        _updateDownloadCts = new CancellationTokenSource();
        var cancellationToken = _updateDownloadCts.Token;
        _downloadingVersion = version;
        _cancelUpdate.Visible = true;
        _stopUpdate.Visible = true;
        _updateProgress.Visible = true;
        _updateProgress.Style = ProgressBarStyle.Continuous;
        _updateProgress.Value = 0;
        _updateDetails.Text = "نسخه " + version + " · " + (expectedSize > 0 ? "۰٪ · " + FormatBytes(expectedSize) : "در حال دریافت");
        _status.Text = "در حال دریافت بسته به‌روزرسانی در پس‌زمینه؛ برنامه قابل استفاده است.";

        async Task<bool> IsValidInstallerAsync(string path)
        {
            if (!File.Exists(path)) return false;
            var info = new FileInfo(path);
            if (expectedSize > 0 && info.Length != expectedSize) return false;
            await using var cached = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(cached, cancellationToken));
            return string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase);
        }

        try
        {
            // A verified installer is kept on disk and reused; retries never download it again.
            if (!await IsValidInstallerAsync(installerPath))
            {
                if (File.Exists(installerPath)) File.Delete(installerPath);

                var resumeAllowed = false;
                if (File.Exists(metadataPath) && File.Exists(partialPath))
                {
                    try
                    {
                        using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(metadataPath, cancellationToken));
                        var root = metadata.RootElement;
                        resumeAllowed =
                            root.GetProperty("url").GetString() == downloadUri.AbsoluteUri &&
                            string.Equals(root.GetProperty("sha256").GetString(), expectedHash, StringComparison.OrdinalIgnoreCase) &&
                            root.GetProperty("sizeBytes").GetInt64() == expectedSize;
                    }
                    catch { resumeAllowed = false; }
                }

                if (!resumeAllowed)
                {
                    if (File.Exists(partialPath)) File.Delete(partialPath);
                    if (File.Exists(metadataPath)) File.Delete(metadataPath);
                    var metadata = JsonSerializer.Serialize(new { url = downloadUri.AbsoluteUri, sha256 = expectedHash, sizeBytes = expectedSize });
                    await File.WriteAllTextAsync(metadataPath, metadata, cancellationToken);
                }

                var offset = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0L;
                if (expectedSize > 0 && offset > expectedSize)
                {
                    File.Delete(partialPath);
                    offset = 0;
                }
                if (expectedSize > 0 && offset == expectedSize && File.Exists(partialPath))
                {
                    await using var completedPart = File.OpenRead(partialPath);
                    var completedHash = Convert.ToHexString(await SHA256.HashDataAsync(completedPart, cancellationToken));
                    if (string.Equals(completedHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Move(partialPath, installerPath, overwrite: true);
                        try { File.Delete(metadataPath); } catch { }
                    }
                    else
                    {
                        File.Delete(partialPath);
                        offset = 0;
                    }
                }

                if (!File.Exists(installerPath))
                {
                using var request = new HttpRequestMessage(HttpMethod.Get, downloadUri);
                if (offset > 0)
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);

                using var response = await UpdateHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (offset > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    response.EnsureSuccessStatusCode();
                }
                response.EnsureSuccessStatusCode();

                var append = offset > 0 &&
                    response.StatusCode == HttpStatusCode.PartialContent &&
                    response.Content.Headers.ContentRange?.From == offset;
                if (offset > 0 && !append)
                {
                    // The server ignored Range or returned an unrelated segment: restart safely.
                    offset = 0;
                }

                var segmentLength = response.Content.Headers.ContentLength;
                var total = expectedSize > 0 ? expectedSize :
                    (append && response.Content.Headers.ContentRange?.Length is > 0
                        ? response.Content.Headers.ContentRange.Length
                        : segmentLength);

                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var output = new FileStream(
                    partialPath,
                    append ? FileMode.Append : FileMode.Create,
                    FileAccess.Write, FileShare.None, 1024 * 128, useAsync: true);

                var buffer = new byte[1024 * 128];
                var downloadClock = Stopwatch.StartNew();
                long received = offset;
                while (true)
                {
                    var count = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                    if (count == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    received += count;
                    if (total is > 0)
                    {
                        var value = (int)Math.Clamp(received * 1000 / total.Value, 0, 1000);
                        _updateProgress.Value = value;
                        var bytesPerSecond = (received - offset) / Math.Max(1, downloadClock.Elapsed.TotalSeconds);
                        var remainingSeconds = bytesPerSecond > 0 ? (total.Value - received) / bytesPerSecond : 0;
                        var remaining = TimeSpan.FromSeconds(Math.Max(0, remainingSeconds));
                        var eta = remaining.TotalHours >= 1 ? remaining.ToString(@"hh\:mm\:ss") : remaining.ToString(@"mm\:ss");
                        var speed = FormatBytes((long)bytesPerSecond) + "/s";
                        _updateDetails.Text = $"{value / 10.0:0.0}% · {FormatBytes(received)} / {FormatBytes(total.Value)} · {speed} · باقی‌مانده {eta}";
                    }
                    else _updateDetails.Text = "نسخه " + version + " · " + FormatBytes(received);
                    _status.Text = "دریافت بسته به‌روزرسانی در پس‌زمینه؛ برنامه قابل استفاده است.";
                }
                await output.FlushAsync(cancellationToken);
                await output.DisposeAsync();

                var completedLength = new FileInfo(partialPath).Length;
                if (expectedSize > 0 && completedLength != expectedSize)
                    throw new EndOfStreamException("دانلود هنوز کامل نشده است؛ بخش دریافت‌شده حفظ شد و در تلاش بعدی ادامه پیدا می‌کند.");

                _updateProgress.Value = 1000;
                _updateDetails.Text = "۱۰۰٪ · بررسی صحت فایل";
                await using var downloaded = File.OpenRead(partialPath);
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(downloaded, cancellationToken));
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(partialPath);
                    throw new InvalidDataException("فایل دریافتی با شناسه صحت انتشار مطابقت ندارد؛ دریافت بعدی از ابتدا انجام می‌شود.");
                }

                File.Move(partialPath, installerPath, overwrite: true);
                try { File.Delete(metadataPath); } catch { }
                }
            }

            var updaterPath = Path.Combine(AppContext.BaseDirectory, "AryaUpdater.exe");
            if (!File.Exists(updaterPath))
                throw new FileNotFoundException("ابزار مستقل مدیریت نصب در پوشه برنامه پیدا نشد.", updaterPath);
            var start = new ProcessStartInfo(updaterPath)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            };
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            start.ArgumentList.Add(installerPath);
            start.ArgumentList.Add(AppContext.BaseDirectory);
            start.ArgumentList.Add(expectedHash);
            start.ArgumentList.Add("--installer");
            if (silent) start.ArgumentList.Add("--silent");
            if (_lanMode) start.ArgumentList.Add("--lan");
            _ = Process.Start(start) ?? throw new InvalidOperationException("ابزار مستقل به‌روزرسانی اجرا نشد.");

            _pendingUpdateReady = true;
            _updateProgress.Visible = false;
            _updateDetails.Text = "نصب‌کننده مستقل نسخه " + version + " اجرا شد";
            _status.Text = "نصب‌کننده مستقل اجرا شد؛ بررسی آمادگی، مهلت پاسخ و بستن ایمن آریا بر عهده نصب‌کننده است.";
            // The updater owns the PREPARE/READY handshake and requests shutdown only
            // after it has accepted READY and is ready to continue installation.
        }
        catch
        {
            _updateProgress.Visible = false;
            _updateDetails.Text = File.Exists(partialPath)
                ? "نسخه " + version + " · دریافت ناقص نگهداری شد"
                : "";
            throw;
        }
    }

    private void CancelUpdateDownload()
    {
        _updateDownloadCts?.Cancel();
    }

    private string RollbackDirectory => Path.Combine(_dataDirectory, "Updates", "PreviousStable");
    private string RollbackVersionPath => Path.Combine(Path.GetDirectoryName(RollbackDirectory)!, "PreviousStable.version");

    private void UpdateRollbackButton()
    {
        _rollbackUpdate.Visible = Directory.Exists(RollbackDirectory) &&
            File.Exists(Path.Combine(RollbackDirectory, "AryaContractorManagement.exe"));
        if (_rollbackUpdate.Visible && File.Exists(RollbackVersionPath))
        {
            var version = File.ReadAllText(RollbackVersionPath).Trim();
            _rollbackUpdate.Text = "بازگشت به نسخه " + version;
        }
    }

    private void CreateRollbackSnapshot()
    {
        var installDirectory = Path.GetFullPath(AppContext.BaseDirectory);
        var parent = Path.GetDirectoryName(RollbackDirectory)!;
        Directory.CreateDirectory(parent);
        var temporary = RollbackDirectory + ".new-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(temporary);
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(installDirectory, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(installDirectory, directory);
                Directory.CreateDirectory(Path.Combine(temporary, relative));
            }
            foreach (var file in Directory.EnumerateFiles(installDirectory, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(installDirectory, file);
                var destination = Path.Combine(temporary, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, overwrite: true);
            }

            var current = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "نامشخص";

            var old = RollbackDirectory + ".old";
            if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
            if (Directory.Exists(RollbackDirectory)) Directory.Move(RollbackDirectory, old);
            Directory.Move(temporary, RollbackDirectory);
            File.WriteAllText(RollbackVersionPath, current);
            if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
            PrepareRollbackLauncher();
            UpdateRollbackButton();
        }
        catch
        {
            try { if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true); } catch { }
            throw;
        }
    }

    private void PrepareRollbackLauncher()
    {
        var updatesDirectory = Path.GetDirectoryName(RollbackDirectory)!;
        Directory.CreateDirectory(updatesDirectory);
        var scriptPath = Path.Combine(updatesDirectory, "rollback-previous.ps1");
        var script = """
param([string]$InstallDirectory, [string]$BackupDirectory)
while (Get-Process -Name 'AryaContractorManagement' -ErrorAction SilentlyContinue) {
    Start-Sleep -Seconds 2
}
& "$env:SystemRoot\System32\robocopy.exe" $BackupDirectory $InstallDirectory /MIR /R:3 /W:2
if ($LASTEXITCODE -le 7) {
    Start-Process (Join-Path $InstallDirectory 'AryaContractorManagement.exe')
} else {
    Set-Content -Path (Join-Path $BackupDirectory 'rollback-error.txt') -Value "Robocopy exit code: $LASTEXITCODE"
}
""";
        File.WriteAllText(scriptPath, script);

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktop) && Directory.Exists(desktop))
        {
            var launcherPath = Path.Combine(desktop, "بازگشت به نسخه پایدار آریا.vbs");
            var install = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath +
                "\" \"" + install + "\" \"" + RollbackDirectory + "\"";
            var vbs = "Set shell = CreateObject(\"Shell.Application\")\r\n" +
                "shell.ShellExecute \"powershell.exe\", \"" + arguments.Replace("\"", "\"\"") +
                "\", \"\", \"runas\", 1\r\n";
            File.WriteAllText(launcherPath, vbs);
        }
    }

    private void RollbackToPreviousVersion()
    {
        if (!Directory.Exists(RollbackDirectory)) return;
        var version = File.Exists(RollbackVersionPath) ? File.ReadAllText(RollbackVersionPath).Trim() : "قبلی";
        var answer = FormMessageBox.Show(this,
            "نسخه فعلی آریا بسته می‌شود و نسخه پایدار " + version + " از نسخه پشتیبان محلی بازگردانی خواهد شد.\\n\\nاطلاعات پایگاه‌داده و داده‌های کاربر حفظ می‌شوند. ادامه می‌دهید؟",
            "بازگشت به نسخه پایدار", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes) return;

        var scriptPath = Path.Combine(Path.GetDirectoryName(RollbackDirectory)!, "rollback-previous.ps1");
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(scriptPath)!
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(scriptPath);
        start.ArgumentList.Add(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        start.ArgumentList.Add(RollbackDirectory);
        var rollbackProcess = Process.Start(start);
        if (rollbackProcess is null) throw new InvalidOperationException("ابزار بازگردانی نسخه قبلی اجرا نشد.");
        Close();
    }


    private string UpdatePreferencesPath => Path.Combine(_dataDirectory, "update-preferences.json");

    private UpdatePreferences LoadUpdatePreferences()
    {
        try
        {
            if (File.Exists(UpdatePreferencesPath))
                return JsonSerializer.Deserialize<UpdatePreferences>(File.ReadAllText(UpdatePreferencesPath)) ?? new UpdatePreferences();
        }
        catch { }
        return new UpdatePreferences();
    }

    private void SaveUpdatePreferences()
    {
        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(UpdatePreferencesPath, JsonSerializer.Serialize(_updatePreferences, new JsonSerializerOptions { WriteIndented = true }));
        _nextAutomaticCheckAt = DateTime.Now.AddSeconds(5);
    }

    private async Task ListenForUpdatePreparationAsync()
    {
        while (!IsDisposed)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    UpdatePreparationPipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                var command = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
                if (!string.Equals(command, "PREPARE", StringComparison.Ordinal))
                {
                    await writer.WriteLineAsync("REJECT: فرمان نامعتبر");
                    continue;
                }

                var ready = await RequestWebViewPreparationAsync();
                await writer.WriteLineAsync(ready ? "READY" : "REJECT: ذخیره‌سازی یا آماده‌سازی کامل نشد");
                if (ready)
                {
                    var nextCommand = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(75));
                    if (string.Equals(nextCommand, "CLOSE", StringComparison.Ordinal))
                    {
                        if (!IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(Close));
                    }
                    else
                    {
                        CancelWebViewPreparation();
                    }
                }
            }
            catch (ObjectDisposedException) { return; }
            catch (InvalidOperationException) when (IsDisposed) { return; }
            catch (Exception ex)
            {
                DiagnosticService.Record("update.prepare-pipe.error", new { error = ex.Message });
                await Task.Delay(500);
            }
        }
    }

    private async Task<bool> RequestWebViewPreparationAsync()
    {
        if (InvokeRequired)
        {
            var marshalled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            BeginInvoke(new Action(async () =>
            {
                try { marshalled.TrySetResult(await RequestWebViewPreparationAsync()); }
                catch (Exception ex) { marshalled.TrySetException(ex); }
            }));
            return await marshalled.Task;
        }
        if (Interlocked.Exchange(ref _updatePreparationRunning, 1) != 0)
            return false;
        try
        {
            if (_web.CoreWebView2 is null || _web.IsDisposed) return false;
            _updateTimer.Stop();
            _status.Text = "در حال ذخیره و تکمیل عملیات جاری برای به‌روزرسانی...";
            _updatePreparationCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "arya-prepare-update" }));
            var completed = await _updatePreparationCompletion.Task.WaitAsync(TimeSpan.FromSeconds(55));
            if (!completed)
            {
                _updateTimer.Start();
                _status.Text = "آماده‌سازی کامل نشد؛ برنامه باز می‌ماند و نصب آغاز نمی‌شود.";
                return false;
            }
            _pendingUpdateReady = true;
            _status.Text = "همه عملیات ذخیره‌سازی تکمیل شد؛ آریا آماده بسته‌شدن است.";
            return true;
        }
        catch (Exception ex)
        {
            _updateTimer.Start();
            _status.Text = "آماده‌سازی برای به‌روزرسانی ناموفق بود؛ برنامه باز می‌ماند.";
            DiagnosticService.Record("update.prepare.failed", new { error = ex.Message });
            return false;
        }
        finally
        {
            _updatePreparationCompletion = null;
            Interlocked.Exchange(ref _updatePreparationRunning, 0);
        }
    }

    private void CancelWebViewPreparation()
    {
        if (InvokeRequired)
        {
            if (!IsDisposed && IsHandleCreated)
                BeginInvoke(new Action(CancelWebViewPreparation));
            return;
        }

        try
        {
            if (_web.CoreWebView2 is not null && !_web.IsDisposed)
                _web.CoreWebView2.PostWebMessageAsJson(
                    JsonSerializer.Serialize(new { type = "arya-cancel-update-preparation" }));
        }
        catch (Exception ex)
        {
            DiagnosticService.Record("update.prepare.cancel.failed", new { error = ex.Message });
        }

        _pendingUpdateReady = false;
        _updateTimer.Start();
        _status.Text = "درخواست به‌روزرسانی لغو شد؛ آریا باز می‌ماند و قابل استفاده است.";
    }

    private void HandleWebMessage(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var typeElement)) return;
            var type = typeElement.GetString();
            if (type == "arya-diagnostic")
            {
                var name = root.TryGetProperty("name", out var eventName) ? eventName.GetString() : "unknown";
                var details = root.TryGetProperty("details", out var eventDetails) ? eventDetails.Clone() : default;
                var level = string.Equals(name, "javascript.error", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "javascript.unhandled-rejection", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "http.fetch.error", StringComparison.OrdinalIgnoreCase)
                    ? "error" : "info";
                if (details.ValueKind == JsonValueKind.Object
                    && details.TryGetProperty("status", out var status)
                    && status.TryGetInt32(out var statusCode))
                    level = statusCode >= 500 ? "error" : statusCode >= 400 ? "warning" : level;
                DiagnosticService.Record("web." + (name ?? "unknown"), details.ValueKind == JsonValueKind.Undefined ? null : details, level);
            }
            else if (type == "arya-update-settings")
            {
                _updatePreferences.Enabled = root.TryGetProperty("enabled", out var enabled) && enabled.GetBoolean();
                _updatePreferences.StartTime = root.TryGetProperty("startTime", out var start) ? start.GetString() ?? "02:00" : "02:00";
                _updatePreferences.EndTime = root.TryGetProperty("endTime", out var end) ? end.GetString() ?? "05:00" : "05:00";
                _updatePreferences.IntervalMinutes = root.TryGetProperty("intervalMinutes", out var interval) ? Math.Clamp(interval.GetInt32(), 15, 360) : 60;
                SaveUpdatePreferences();
                _status.Text = _updatePreferences.Enabled ? "زمان‌بندی به‌روزرسانی خودکار ذخیره شد." : "به‌روزرسانی خودکار غیرفعال است.";
            }
            else if (type == "arya-check-updates")
            {
                _ = CheckForUpdatesAsync(showNoUpdate: true, automatic: false);
            }
            else if (type == "arya-update-ready")
            {
                var ok = root.TryGetProperty("ok", out var ready) && ready.GetBoolean();
                _updatePreparationCompletion?.TrySetResult(ok);
                if (!ok && root.TryGetProperty("error", out var error))
                    _status.Text = "آماده‌سازی برای به‌روزرسانی ناموفق بود: " + error.GetString();
            }
        }
        catch (Exception ex)
        {
            _status.Text = "ذخیره تنظیمات به‌روزرسانی ناموفق بود: " + ex.Message;
        }
    }

    private void SendUpdatePreferencesToWebView()
    {
        if (_web.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            type = "arya-update-preferences",
            enabled = _updatePreferences.Enabled,
            startTime = _updatePreferences.StartTime,
            endTime = _updatePreferences.EndTime,
            intervalMinutes = _updatePreferences.IntervalMinutes
        });
        _web.CoreWebView2.PostWebMessageAsJson(payload);
    }

    private async Task RunScheduledUpdateCheckAsync()
    {
        if (_updateCheckRunning || _pendingUpdateReady || !_updatePreferences.Enabled) return;
        var now = DateTime.Now;
        if (now < _nextAutomaticCheckAt || !IsWithinUpdateWindow(now)) return;
        _nextAutomaticCheckAt = now.AddMinutes(Math.Clamp(_updatePreferences.IntervalMinutes, 15, 360));
        await CheckForUpdatesAsync(showNoUpdate: false, automatic: true);
    }

    private bool IsWithinUpdateWindow(DateTime now)
    {
        if (!TimeOnly.TryParse(_updatePreferences.StartTime, out var start) ||
            !TimeOnly.TryParse(_updatePreferences.EndTime, out var end)) return false;
        var current = TimeOnly.FromDateTime(now);
        if (start == end) return true;
        return start < end ? current >= start && current <= end : current >= start || current <= end;
    }

    private sealed class UpdatePreferences
    {
        public bool Enabled { get; set; } = true;
        public string StartTime { get; set; } = "02:00";
        public string EndTime { get; set; } = "05:00";
        public int IntervalMinutes { get; set; } = 60;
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
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                IsPrivateLanAddress(a.Address))
            .Select(a => a.Address.ToString())
            .Distinct()
            .OrderBy(address => address, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsPrivateLanAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (IPAddress.IsLoopback(address) || bytes[0] == 169) return false;

        return bytes[0] == 10 ||
            (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
            (bytes[0] == 192 && bytes[1] == 168);
    }

    private async Task EnsureWebView2RuntimeAsync()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(CoreWebView2Environment.GetAvailableBrowserVersionString()))
                return;
        }
        catch (WebView2RuntimeNotFoundException)
        {
        }

        var installerPath = Path.Combine(
            AppContext.BaseDirectory, "Prerequisites", "MicrosoftEdgeWebView2RuntimeInstallerX64.exe");
        if (!File.Exists(installerPath))
            throw new FileNotFoundException(
                "WebView2 Runtime روی ویندوز نصب نیست و فایل نصب آن نیز در بسته آریا وجود ندارد.",
                installerPath);

        _status.Text = "در حال نصب پیش‌نیاز نمایش رابط آریا (WebView2)...";
        using var installer = Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/silent /install",
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(installerPath)!
        }) ?? throw new InvalidOperationException("نصب‌کننده WebView2 اجرا نشد.");

        await installer.WaitForExitAsync();

        try
        {
            if (!string.IsNullOrWhiteSpace(CoreWebView2Environment.GetAvailableBrowserVersionString()))
                return;
        }
        catch (WebView2RuntimeNotFoundException)
        {
        }

        throw new InvalidOperationException(
            "نصب WebView2 Runtime کامل نشد. اتصال اینترنت را بررسی کنید و برنامه را دوباره اجرا کنید. کد خروج نصب‌کننده: "
            + installer.ExitCode);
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
        var server = _server;
        if (server is null) return;

        try
        {
            if (!server.HasExited)
            {
                server.Kill(entireProcessTree: true);
                if (!server.WaitForExit(15000))
                {
                    DiagnosticService.Record("local-server.shutdown.timeout",
                        new { pid = server.Id, timeoutMs = 15000 }, "error");
                    return;
                }
            }

            DiagnosticService.Record("local-server.shutdown.completed",
                new { pid = server.Id, exitCode = server.ExitCode });
        }
        catch (Exception ex)
        {
            DiagnosticService.Record("local-server.shutdown.error",
                new { error = ex.ToString() }, "error");
        }
        finally
        {
            server.Dispose();
            _server = null;
        }
    }

    // ثبت تصاویر رابط فقط با درخواست صریح کاربر در نسخه ویندوز اجرا می‌شود.
    // از هر صفحه یک تصویر کم‌حجم گرفته می‌شود؛ مقادیر فیلدها و داده‌های جدولی پوشانده می‌شوند.
    private async Task RunUiScreenshotTestAsync()
    {
        if (Interlocked.Exchange(ref _uiTestRunning, 1) != 0) return;
        var pages = new[]
        {
            "dashboard", "weight", "hours", "fuel", "records", "devices", "contractors",
            "rates", "finance", "reports", "pellas", "basecategories", "diagnostics", "settings"
        };
        try
        {
            if (_web.CoreWebView2 is null || _web.IsDisposed)
                throw new InvalidOperationException("رابط برنامه هنوز آماده نیست.");

            var consent = FormMessageBox.Show(this,
                "تست خودکار، صفحات اصلی آریا را باز می‌کند و از هر صفحه فقط یک تصویر کم‌حجم می‌گیرد. " +
                "مقادیر فیلدها و محتوای ردیف‌های جدول پیش از ارسال پوشانده می‌شوند. " +
                "تصاویر برای بررسی رابط به سرور خطایابی ارسال و پس از ۳۰ روز حذف می‌شوند.\n\nادامه می‌دهید؟",
                "ثبت تصاویر عیب‌یابی رابط", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (consent != DialogResult.Yes) return;

            var originalPageJson = await _web.CoreWebView2.ExecuteScriptAsync(
                "document.querySelector('.page.active')?.id?.replace('page-','') || ''");
            var originalPage = JsonSerializer.Deserialize<string>(originalPageJson) ?? "";
            var uploaded = 0;
            var failed = new List<string>();
            _uiTestButton.Enabled = false;

            foreach (var page in pages)
            {
                try
                {
                    var navigation = await _web.CoreWebView2.ExecuteScriptAsync(
                        "(() => { if (typeof go !== 'function') return false; go(" +
                        JsonSerializer.Serialize(page) + "); return true; })()");
                    if (!string.Equals(navigation, "true", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("تابع پیمایش رابط در دسترس نیست.");

                    await Task.Delay(850);
                    // در تست رابط، کنترل‌های غیرفعال/پنهان و وضعیت‌های تعاملی فقط موقتاً فعال می‌شوند.
                    // هیچ دکمه عملیاتی کلیک نمی‌شود؛ وضعیت اصلی کنترل‌ها پس از ثبت تصویر برگردانده می‌شود.
                    await _web.CoreWebView2.ExecuteScriptAsync(
                        "(() => { const p=document.querySelector('.page.active'); if(!p)return;" +
                        "window.__aryaUiTestRestore?.(); const states=[];" +
                        "const remember=(e)=>states.push({e,disabled:e.disabled,hidden:e.hidden,aria:e.getAttribute('aria-disabled'),display:e.style.display,visibility:e.style.visibility,size:e.tagName==='SELECT'?e.size:null});" +
                        "p.querySelectorAll('button,input,select,textarea,[role=button],[role=menuitem],a[aria-disabled],summary').forEach(e=>{" +
                        "remember(e); if('disabled' in e)e.disabled=false; e.hidden=false; e.removeAttribute('aria-disabled');" +
                        "if(e.tagName==='SELECT'){e.size=Math.min(8,Math.max(2,e.options.length));e.classList.add('arya-ui-test-hover');}" +
                        "e.classList.add('arya-ui-test-hover');" +
                        "for(const type of ['pointerenter','mouseenter','mouseover','focusin']){try{e.dispatchEvent(new Event(type,{bubbles:true}))}catch{}}" +
                        "});" +
                        "p.querySelectorAll('button[hidden],button[style*=\"display: none\"],button[style*=\"visibility: hidden\"],[role=button][hidden]').forEach(e=>{e.style.display='inline-flex';e.style.visibility='visible'});" +
                        "let s=document.getElementById('__arya_ui_test_mask'); if(s)s.remove();" +
                        "s=document.createElement('style'); s.id='__arya_ui_test_mask';" +
                        "s.textContent='input:not([type=button]):not([type=submit]),textarea,select,.page table tbody td,#sideUser{color:transparent!important;text-shadow:0 0 7px currentColor!important;}'+" +
                        "'.arya-ui-test-hover{outline:2px solid #e6a23c!important;outline-offset:1px!important;box-shadow:0 0 0 3px #e6a23c33!important;}'+ " +
                        "'.page button:disabled,.page input:disabled,.page select:disabled{opacity:1!important;filter:none!important;}';" +
                        "document.head.appendChild(s);" +
                        "window.__aryaUiTestRestore=()=>{for(const x of states){if(!x.e?.isConnected)continue;if('disabled' in x.e)x.e.disabled=x.disabled;x.e.hidden=x.hidden;if(x.aria!==null)x.e.setAttribute('aria-disabled',x.aria);if(x.display)x.e.style.display=x.display;else x.e.style.removeProperty('display');if(x.visibility)x.e.style.visibility=x.visibility;else x.e.style.removeProperty('visibility');if(x.size!==null)x.e.size=x.size;x.e.classList.remove('arya-ui-test-hover');}s.remove();window.__aryaUiTestRestore=null;};" +
                        "p.scrollTop=p.scrollHeight; window.scrollTo(0,document.documentElement.scrollHeight); })()");
                    await Task.Delay(300);
                    await _web.CoreWebView2.ExecuteScriptAsync(
                        "(() => { const p=document.querySelector('.page.active'); if(p)p.scrollTop=0; window.scrollTo(0,0); })()");
                    await Task.Delay(250);

                    using var raw = new MemoryStream();
                    await _web.CoreWebView2.CapturePreviewAsync(
                        CoreWebView2CapturePreviewImageFormat.Jpeg, raw);
                    var jpeg = CompressUiScreenshot(raw, 960, 38);
                    if (jpeg.Length > 128 * 1024)
                        jpeg = CompressUiScreenshot(raw, 800, 28);
                    if (jpeg.Length > 128 * 1024)
                        jpeg = CompressUiScreenshot(raw, 640, 18);

                    if (!await DiagnosticService.UploadUiScreenshotAsync(page, jpeg, CancellationToken.None))
                        throw new InvalidOperationException("ارسال تصویر به سرور ناموفق بود.");
                    uploaded++;
                }
                catch (Exception ex)
                {
                    failed.Add(page);
                    DiagnosticService.Record("ui.screenshot.failed",
                        new { page, exceptionType = ex.GetType().Name }, "warning");
                }
            }

            await _web.CoreWebView2.ExecuteScriptAsync("window.__aryaUiTestRestore?.();");
            if (!string.IsNullOrWhiteSpace(originalPage))
                await _web.CoreWebView2.ExecuteScriptAsync("go(" + JsonSerializer.Serialize(originalPage) + ")");
            await _web.CoreWebView2.ExecuteScriptAsync(
                "window.__aryaUiTestRestore?.(); document.getElementById('__arya_ui_test_mask')?.remove()");
            DiagnosticService.Record("ui.screenshot.test.completed",
                new { total = pages.Length, uploaded, failed = failed.Count, failedPages = failed.ToArray() });
            FormMessageBox.Show(this,
                $"تست رابط پایان یافت.\nتصاویر ارسال‌شده: {uploaded} از {pages.Length}" +
                (failed.Count > 0 ? "\nصفحات ناموفق: " + string.Join("، ", failed) : ""),
                "نتیجه تست رابط", MessageBoxButtons.OK,
                failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            DiagnosticService.Exception("ui.screenshot.test", ex);
            FormMessageBox.Show(this, "اجرای تست رابط ناموفق بود: " + ex.Message,
                "خطای تست رابط", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _uiTestButton.Enabled = true;
            Interlocked.Exchange(ref _uiTestRunning, 0);
        }
    }

    private static byte[] CompressUiScreenshot(Stream source, int maxWidth, long quality)
    {
        source.Position = 0;
        using var original = Image.FromStream(source);
        var scale = Math.Min(1d, (double)maxWidth / original.Width);
        var width = Math.Max(1, (int)Math.Round(original.Width * scale));
        var height = Math.Max(1, (int)Math.Round(original.Height * scale));
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Low;
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighSpeed;
            graphics.DrawImage(original, 0, 0, width, height);
        }
        using var output = new MemoryStream();
        var encoder = ImageCodecInfo.GetImageEncoders().First(x => x.MimeType == "image/jpeg");
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        bitmap.Save(output, encoder, parameters);
        return output.ToArray();
    }

    private void ShowDiagnostics()
    {
        try
        {
            var consentChoice = FormMessageBox.Show(this,
                "وضعیت ارسال گزارش فنی به سرور: " + (DiagnosticService.CloudEnabled ? "فعال" : "غیرفعال") +
                "\n\nYes: فعال‌کردن ارسال ابری\nNo: غیرفعال‌کردن ارسال ابری\nCancel: ادامه به مرکز گزارش‌ها",
                "تنظیم حریم خصوصی خطایابی", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
            if (consentChoice == DialogResult.Yes || consentChoice == DialogResult.No)
            {
                DiagnosticService.SaveCloudConsent(consentChoice == DialogResult.Yes);
                FormMessageBox.Show(this, consentChoice == DialogResult.Yes
                    ? "ارسال گزارش‌های فنی فعال شد."
                    : "ارسال ابری غیرفعال شد؛ گزارش محلی همچنان ثبت می‌شود.",
                    "مرکز خطایابی آریا", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var summary = JsonSerializer.Serialize(DiagnosticService.GetSummary(), new JsonSerializerOptions { WriteIndented = true });
            var choice = FormMessageBox.Show(this,
                "گزارش محلی در این مسیر ذخیره می‌شود:\n" + DiagnosticService.DirectoryPath +
                "\n\nارسال ابری: " + (DiagnosticService.CloudEnabled ? "فعال" : "غیرفعال") +
                "\n\nYes: ساخت بسته گزارش قابل تحلیل\nNo: بازکردن پوشه گزارش‌ها\nCancel: بستن",
                "مرکز خطایابی آریا", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
            if (choice == DialogResult.Yes)
            {
                var bundle = DiagnosticService.CreateBundle();
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + bundle + "\"") { UseShellExecute = true });
            }
            else if (choice == DialogResult.No)
                Process.Start(new ProcessStartInfo(DiagnosticService.DirectoryPath) { UseShellExecute = true });
            DiagnosticService.Record("diagnostics.center.opened", new { action = choice.ToString(), cloudEnabled = DiagnosticService.CloudEnabled });
        }
        catch (Exception ex) { DiagnosticService.Exception("diagnostics.center", ex); }
    }

    private static int? SafeExitCode(Process? process)
    {
        try { return process is { HasExited: true } ? process.ExitCode : null; } catch { return null; }
    }

    private const string DiagnosticScript = """
    (() => {
      const send = (name, details = {}) => {
        try { chrome.webview.postMessage({ type: 'arya-diagnostic', name, details }); } catch {}
      };
      send('document.ready', { path: location.pathname });
      window.addEventListener('error', e => send('javascript.error', {
        message: String(e.message || 'unknown').slice(0, 800),
        source: e.filename ? e.filename.split('/').pop() : '',
        line: e.lineno || 0,
        column: e.colno || 0,
        stack: String(e.error && e.error.stack || '').slice(0, 1600)
      }));
      window.addEventListener('unhandledrejection', e => {
        const reason = e.reason;
        send('javascript.unhandled-rejection', {
          type: String(reason && reason.name || typeof reason).slice(0, 100),
          reason: String(reason && (reason.message || reason) || 'unknown').slice(0, 800),
          stack: String(reason && reason.stack || '').slice(0, 1600)
        });
      });
      document.addEventListener('click', e => {
        const el = e.target && e.target.closest ? e.target.closest('button,a,[role="button"],input[type="submit"]') : null;
        if (!el) return;
        // Never upload aria-label or button text: these can contain device codes,
        // contractor names, or other business data. A stable control ID is enough.
        send('ui.action', {
          tag: String(el.tagName || '').toLowerCase(),
          controlId: String(el.id || '').slice(0, 80),
          role: String(el.getAttribute('role') || '').slice(0, 40),
          path: location.pathname
        });
      }, true);
      document.addEventListener('submit', e => {
        const form = e.target;
        send('ui.form.submit', {
          formId: String(form && form.id || '').slice(0, 80),
          submitterId: String(e.submitter && e.submitter.id || '').slice(0, 80),
          path: location.pathname
        });
      }, true);
      document.addEventListener('change', e => {
        const el = e.target;
        if (!el || !el.matches || !el.matches('input,select,textarea')) return;
        send('ui.field.change', {
          fieldId: String(el.id || '').slice(0, 80),
          fieldType: String(el.type || el.tagName || '').toLowerCase().slice(0, 30),
          path: location.pathname
        });
      }, true);
      document.addEventListener('visibilitychange', () => send('window.visibility', { state: document.visibilityState, path: location.pathname }));
      const originalFetch = window.fetch;
      window.fetch = async function(...args) {
        const input = args[0];
        const raw = typeof input === 'string' ? input : input && input.url || '';
        let path = 'unknown';
        try { path = new URL(raw, location.href).pathname; } catch {}
        const method = String((args[1] && args[1].method) || (input && input.method) || 'GET').toUpperCase();
        const started = performance.now();
        try {
          const response = await originalFetch.apply(this, args);
          send('http.fetch', { method, path, status: response.status, elapsedMs: Math.round(performance.now() - started) });
          return response;
        } catch (error) {
          send('http.fetch.error', { method, path, elapsedMs: Math.round(performance.now() - started), message: String(error && error.message || error).slice(0, 250) });
          throw error;
        }
      };
    })();
    """;

    private sealed class UpdateManifest
    {
        public string Version { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public string ReleaseNotes { get; set; } = "";
        public long SizeBytes { get; set; }
        public bool IsDelta { get; set; }
        public string DeltaFromVersion { get; set; } = "";
        public JsonElement DeltaFromVersions { get; set; }

        public IReadOnlyList<string> GetDeltaFromVersions()
        {
            if (DeltaFromVersions.ValueKind == JsonValueKind.String)
            {
                var single = DeltaFromVersions.GetString();
                return string.IsNullOrWhiteSpace(single) ? [] : [single];
            }
            if (DeltaFromVersions.ValueKind == JsonValueKind.Array)
                return DeltaFromVersions.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString()!)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .ToArray();
            return [];
        }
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
