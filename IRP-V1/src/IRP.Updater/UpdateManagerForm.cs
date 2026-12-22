using Microsoft.Win32;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;
using System.IO.Pipes;
using System.Text;

internal sealed class UpdateManagerForm : Form
{
    private const string ReleaseApiUrl = "https://api.github.com/repos/persianboy64-cpu/IrpDna/releases/latest";
    private static readonly HttpClient Http = CreateHttpClient();
    private static HttpClient CreateHttpClient() { var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) }; c.DefaultRequestHeaders.UserAgent.ParseAdd("AryaUpdater/1.0"); c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json"); return c; }
    private readonly TextBox _installPath = new() { ReadOnly = true, Dock = DockStyle.Fill };
    private readonly Label _current = new() { AutoSize = true, Text = "نسخه نصب‌شده: در حال شناسایی..." };
    private readonly Label _latest = new() { AutoSize = true, Text = "نسخه جدید: هنوز بررسی نشده است." };
    private readonly Label _status = new() { AutoSize = true, Text = "برای دریافت آخرین نسخه، بررسی به‌روزرسانی را انتخاب کنید." };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 22, Minimum = 0, Maximum = 1000 };
    private readonly Button _check = new() { Text = "بررسی به‌روزرسانی", AutoSize = true, Height = 38 };
    private readonly Button _download = new() { Text = "دانلود به‌روزرسانی", AutoSize = true, Height = 38, Enabled = false };
    private readonly Button _install = new() { Text = "اجرای نصب به‌روزرسانی", AutoSize = true, Height = 38, Enabled = false };
    private readonly Button _browse = new() { Text = "انتخاب پوشه نصب", AutoSize = true, Height = 34 };
    private readonly Button _diagnose = new() { Text = "عیب‌یابی آپدیتر", AutoSize = true, Height = 38 };
    private readonly Button _close = new() { Text = "بستن", AutoSize = true, Height = 38 };
    private readonly string _cacheDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Data", "Updates");
    private UpdateManifest? _manifest;
    private string _selectedUrl = "";
    private string _selectedHash = "";
    private long _selectedSize;
    private string _selectedFile = "";
    private bool _isDelta;
    private string _selectedBaseVersion = "";
    private bool _busy;

    public UpdateManagerForm()
    {
        Text = "مدیریت مستقل به‌روزرسانی آریا";
        Width = 780;
        Height = 360;
        MinimumSize = new Size(700, 330);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = new Font("Segoe UI", 9.5f);
        Icon = SystemIcons.Application;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 6,
            RightToLeft = RightToLeft.Yes, AutoSize = false
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.Controls.Add(_current, 0, 0);
        root.Controls.Add(_latest, 0, 1);

        var pathPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RightToLeft = RightToLeft.Yes };
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathPanel.Controls.Add(_installPath, 0, 0);
        pathPanel.Controls.Add(_browse, 1, 0);
        root.Controls.Add(pathPanel, 0, 2);
        root.Controls.Add(_status, 0, 3);
        root.Controls.Add(_progress, 0, 4);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = true, RightToLeft = RightToLeft.Yes
        };
        buttons.Controls.Add(_check);
        buttons.Controls.Add(_download);
        buttons.Controls.Add(_install);
        buttons.Controls.Add(_diagnose);
        buttons.Controls.Add(_close);
        root.Controls.Add(buttons, 0, 5);
        Controls.Add(root);

        _check.Click += async (_, _) => await CheckUpdatesAsync();
        _download.Click += async (_, _) => await DownloadAsync();
        _install.Click += async (_, _) => await StartInstallationAsync();
        _diagnose.Click += async (_, _) => await DiagnoseAsync();
        _browse.Click += (_, _) => BrowseInstallDirectory();
        _close.Click += (_, _) => Close();
        Shown += (_, _) => DetectInstallDirectory();
        UpdaterDiagnostics.Record("updater.manager.opened");
    }

    private Version CurrentVersion =>
        UpdaterPackageRules.ReadInstalledVersion(_installPath.Text,
            ex => UpdaterDiagnostics.RecordException("updater.install.version_read_failed", ex));

    private void DetectInstallDirectory()
    {
        var candidates = new List<string>();
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var root = hive.OpenSubKey(UpdaterPackageRules.AppRegistryKey);
                var path = root?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(path)) candidates.Add(path);
            }
            catch { }
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var viewRoot = RegistryKey.OpenBaseKey(hive == Registry.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, view);
                    using var uninstall = viewRoot.OpenSubKey(UpdaterPackageRules.UninstallRegistryKey);
                    if (uninstall is null) continue;
                    foreach (var name in uninstall.GetSubKeyNames())
                    {
                        using var item = uninstall.OpenSubKey(name);
                        var display = item?.GetValue("DisplayName") as string;
                        if (display?.Contains("Arya", StringComparison.OrdinalIgnoreCase) != true) continue;
                        var location = item?.GetValue("InstallLocation") as string
                            ?? item?.GetValue("Inno Setup: App Path") as string;
                        if (!string.IsNullOrWhiteSpace(location)) candidates.Add(location);
                    }
                }
                catch { }
            }
        }
        var found = candidates.FirstOrDefault(IsValidInstallDirectory);
        if (!string.IsNullOrWhiteSpace(found)) _installPath.Text = Path.GetFullPath(found);
        RefreshCurrentVersion();
    }

    private static bool IsValidInstallDirectory(string path) =>
        File.Exists(Path.Combine(path, "AryaContractorManagement.exe")) &&
        File.Exists(Path.Combine(path, "LocalServer", "IRP.Api.exe"));

    private void BrowseInstallDirectory()
    {
        using var picker = new FolderBrowserDialog
        {
            Description = "پوشه‌ای را انتخاب کنید که فایل اصلی آریا در آن نصب شده است.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            SelectedPath = Directory.Exists(_installPath.Text) ? _installPath.Text : ""
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        if (!IsValidInstallDirectory(picker.SelectedPath))
        {
            PersianFormMessageBox.Show("پوشه انتخاب‌شده، مسیر نصب معتبر آریا نیست.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        _installPath.Text = Path.GetFullPath(picker.SelectedPath);
        RefreshCurrentVersion();
        ResetSelection();
    }

    private void RefreshCurrentVersion()
    {
        var version = CurrentVersion;
        _current.Text = version.Major == 0 && version.Minor == 0
            ? "نسخه نصب‌شده: شناسایی نشد"
            : "نسخه نصب‌شده: " + PersianDigits(version.ToString(3));
        if (string.IsNullOrWhiteSpace(_installPath.Text))
            _status.Text = "پوشه نصب آریا شناسایی نشد؛ آن را انتخاب کنید.";
    }


    private async Task DiagnoseAsync()
    {
        if (_busy) return;
        SetBusy(true, "در حال بررسی سلامت آپدیتر...");
        var checks = new List<(string Name, bool Passed, string Detail)>();
        void Add(string name, bool passed, string detail) => checks.Add((name, passed, detail));

        try
        {
            var updaterPath = Environment.ProcessPath;
            Add("فایل اجرایی آپدیتر", !string.IsNullOrWhiteSpace(updaterPath) && File.Exists(updaterPath),
                !string.IsNullOrWhiteSpace(updaterPath) && File.Exists(updaterPath) ? "موجود و قابل شناسایی" : "مسیر فایل اجرایی پیدا نشد");

            var installValid = IsValidInstallDirectory(_installPath.Text);
            Add("پوشه نصب آریا", installValid, installValid ? "فایل‌های اصلی شناسایی شدند" : "پوشه نصب معتبر نیست یا انتخاب نشده است");

            try
            {
                var version = CurrentVersion;
                Add("خواندن نسخه نصب‌شده", version.Major > 0, version.Major > 0 ? version.ToString(3) : "نسخه قابل شناسایی نیست");
            }
            catch (Exception ex) { Add("خواندن نسخه نصب‌شده", false, ex.GetType().Name); }

            try
            {
                Directory.CreateDirectory(_cacheDirectory);
                var probe = Path.Combine(_cacheDirectory, ".arya-updater-check-" + Guid.NewGuid().ToString("N") + ".tmp");
                await File.WriteAllTextAsync(probe, "ok");
                File.Delete(probe);
                Add("دسترسی پوشه دانلود", true, "خواندن و نوشتن آزمایشی موفق بود");
            }
            catch (Exception ex) { Add("دسترسی پوشه دانلود", false, ex.GetType().Name); }

            try
            {
                var driveRoot = Path.GetPathRoot(Path.GetFullPath(_cacheDirectory));
                var free = string.IsNullOrWhiteSpace(driveRoot) ? 0 : new DriveInfo(driveRoot).AvailableFreeSpace;
                Add("فضای آزاد دیسک", free >= 250L * 1024 * 1024,
                    "فضای آزاد: " + FormatBytes(free));
            }
            catch (Exception ex) { Add("فضای آزاد دیسک", false, ex.GetType().Name); }

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                using var response = await Http.GetAsync(ReleaseApiUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                Add("دسترسی به سرور نسخه‌ها", response.IsSuccessStatusCode,
                    "HTTP " + (int)response.StatusCode);
                if (response.IsSuccessStatusCode)
                {
                    var manifest = await ReadLatestReleaseAsync(response.Content, timeout.Token);
                    var validVersion = manifest is not null && Version.TryParse(NormalizeVersion(manifest.Version), out _);
                    var selectedUrl = manifest is null ? "" : manifest.IsDelta ? manifest.DownloadUrl : 
                        (!string.IsNullOrWhiteSpace(manifest.FullDownloadUrl) ? manifest.FullDownloadUrl : manifest.DownloadUrl);
                    var selectedHash = manifest is null ? "" : manifest.IsDelta ? manifest.Sha256 :
                        (!string.IsNullOrWhiteSpace(manifest.FullSha256) ? manifest.FullSha256 : manifest.Sha256);
                    var selectedSize = manifest is null ? 0 : manifest.IsDelta ? manifest.SizeBytes :
                        (manifest.FullSizeBytes > 0 ? manifest.FullSizeBytes : manifest.SizeBytes);
                    var validUrl = Uri.TryCreate(selectedUrl, UriKind.Absolute, out var uri) &&
                        uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase);
                    var validHash = IsSha256(selectedHash);
                    var validSize = selectedSize > 0;
                    var validDelta = manifest is not null && (!manifest.IsDelta ||
                        (selectedUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)));
                    Add("اعتبار مانیفست", validVersion && validUrl && validHash && validSize && validDelta,
                        validVersion && validUrl && validHash && validSize && validDelta
                            ? "نسخه، نشانی، SHA-256 و نوع بسته معتبر است"
                            : "یکی از فیلدهای نسخه، نشانی، SHA-256، حجم یا مبنای دلتا نامعتبر است");
                }
            }
            catch (Exception ex) { Add("دسترسی و اعتبار مانیفست", false, ex.GetType().Name); }

            if (!UpdaterDiagnostics.CloudEnabled)
            {
                Add("سرور تله‌متری", true, "ارسال ابری غیرفعال است؛ هیچ درخواست شبکه‌ای برای تله‌متری ارسال نشد");
            }
            else
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    using var healthClient = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                    using var health = await healthClient.GetAsync("https://arya-diagnostics.onrender.com/health", timeout.Token);
                    Add("سرور تله‌متری", health.IsSuccessStatusCode, "HTTP " + (int)health.StatusCode);
                }
                catch (Exception ex) { Add("سرور تله‌متری", false, ex.GetType().Name); }
            }

            var failed = checks.Count(x => !x.Passed);
            UpdaterDiagnostics.Record("updater.self_test.completed",
                new { total = checks.Count, passed = checks.Count - failed, failed },
                failed == 0 ? "info" : "warning");

            var report = string.Join(Environment.NewLine, checks.Select(x =>
                (x.Passed ? "✓ " : "✗ ") + x.Name + ": " + x.Detail));
            PersianFormMessageBox.Show(
                "نتیجه عیب‌یابی آپدیتر" + Environment.NewLine + Environment.NewLine + report +
                Environment.NewLine + Environment.NewLine +
                (failed == 0 ? "همه بررسی‌ها موفق بودند." : failed + " مورد نیازمند بررسی است."),
                Text, MessageBoxButtons.OK, failed == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            UpdaterDiagnostics.RecordException("updater.self_test.failed", ex);
            PersianFormMessageBox.Show("اجرای عیب‌یابی ناموفق بود: " + ex.Message,
                Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false); }
    }

    private async Task CheckUpdatesAsync()
    {
        if (_busy) return;
        if (!IsValidInstallDirectory(_installPath.Text))
        {
            PersianFormMessageBox.Show("ابتدا پوشه نصب آریا را انتخاب کنید.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SetBusy(true, "در حال دریافت اطلاعات آخرین نسخه...");
        UpdaterDiagnostics.Record("updater.check.started", new { currentVersion = CurrentVersion.ToString(3) });
        ResetSelection();
        try
        {
            using var response = await Http.GetAsync(ReleaseApiUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            _manifest = await ReadLatestReleaseAsync(response.Content)
                ?? throw new InvalidDataException("اطلاعات نسخه جدید قابل خواندن نیست.");
            if (!Version.TryParse(NormalizeVersion(_manifest.Version), out var latest))
                throw new InvalidDataException("شماره نسخه منتشرشده معتبر نیست.");
            var current = CurrentVersion;
            _latest.Text = "آخرین نسخه منتشرشده: " + PersianDigits(latest.ToString(3));
            if (UpdaterPackageRules.CompareReleaseVersions(latest, current) <= 0)
            {
                _status.Text = "این نصب از آخرین نسخه جدیدتر یا هم‌نسخه است.";
                UpdaterDiagnostics.Record("updater.check.no_update", new { currentVersion = current.ToString(3), latestVersion = latest.ToString(3) });
                PersianFormMessageBox.Show("نسخه نصب‌شده به‌روز است.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // The desktop assembly version is normally four-part (1.1.222.0),
            // while release manifests store three-part versions (1.1.222).
            // Version.Equals treats those as different; compare release components only.
            var matchingDelta = _manifest.GetDeltaPackages().FirstOrDefault(x =>
                Version.TryParse(NormalizeVersion(x.BaseVersion), out var baseVersion) &&
                UpdaterPackageRules.CompareReleaseVersions(baseVersion, current) == 0);
            var legacyBaseMatches = _manifest.GetDeltaFromVersions().Any(x =>
                Version.TryParse(NormalizeVersion(x), out var baseVersion) &&
                UpdaterPackageRules.CompareReleaseVersions(baseVersion, current) == 0) ||
                (Version.TryParse(NormalizeVersion(_manifest.DeltaFromVersion), out var legacy) &&
                 UpdaterPackageRules.CompareReleaseVersions(legacy, current) == 0);

            _isDelta = matchingDelta is not null || _manifest.IsDelta;
            _selectedBaseVersion = matchingDelta?.BaseVersion ?? "";
            _selectedUrl = matchingDelta?.DownloadUrl ?? (_isDelta ? _manifest.DownloadUrl :
                (!string.IsNullOrWhiteSpace(_manifest.FullDownloadUrl) ? _manifest.FullDownloadUrl : _manifest.DownloadUrl));
            _selectedHash = matchingDelta?.Sha256 ?? (_isDelta ? _manifest.Sha256 :
                (!string.IsNullOrWhiteSpace(_manifest.FullSha256) ? _manifest.FullSha256 : _manifest.Sha256));
            _selectedSize = matchingDelta?.SizeBytes ?? (_isDelta ? _manifest.SizeBytes :
                (_manifest.FullSizeBytes > 0 ? _manifest.FullSizeBytes : _manifest.SizeBytes));
            if (!Uri.TryCreate(_selectedUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" ||
                !IsSha256(_selectedHash))
                throw new InvalidDataException("نشانی یا شناسه صحت بسته به‌روزرسانی معتبر نیست.");

            Directory.CreateDirectory(_cacheDirectory);
            var fileName = _isDelta ? $"Arya-Delta-Windows-x64-v{_manifest.Version}.exe" : UpdaterPackageRules.BuildCacheFileName(false, _manifest.Version);
            _selectedFile = Path.Combine(_cacheDirectory, fileName);
            if (!await IsCachedFileValidAsync(_selectedFile))
            {
                // A crash may happen after the last byte is written but before the
                // temporary download is renamed. Verify and promote that complete file.
                var completedPartial = _selectedFile + ".download";
                if (File.Exists(completedPartial))
                {
                    var partialInfo = new FileInfo(completedPartial);
                    var partialMatchesSize = _selectedSize <= 0 || partialInfo.Length == _selectedSize;
                    if (partialMatchesSize)
                    {
                        await using var partialStream = File.OpenRead(completedPartial);
                        var partialHash = Convert.ToHexString(await SHA256.HashDataAsync(partialStream));
                        if (string.Equals(partialHash, _selectedHash, StringComparison.OrdinalIgnoreCase))
                            File.Move(completedPartial, _selectedFile, true);
                        else
                            try { File.Delete(completedPartial); } catch { }
                    }
                    else
                        try { File.Delete(completedPartial); } catch { }
                }
            }
            UpdaterDiagnostics.Record("updater.check.available", new { currentVersion = current.ToString(3), latestVersion = latest.ToString(3), packageType = _isDelta ? "delta" : "full", expectedBytes = _selectedSize });
            if (await IsCachedFileValidAsync(_selectedFile))
            {
                _status.Text = "فایل کامل این نسخه از قبل دریافت شده و صحت آن تأیید شد؛ آماده نصب است.";
                _install.Enabled = true;
                _download.Enabled = false;
            }
            else
            {
                _status.Text = (_isDelta ? "بسته کم‌حجم تغییرات" : "نصاب کامل") +
                    " آماده دریافت است. حجم: " + FormatBytes(_selectedSize);
                _download.Enabled = true;
            }
        }
        catch (Exception ex)
        {
            UpdaterDiagnostics.RecordException("updater.check.failed", ex, new { currentVersion = CurrentVersion.ToString(3) });
            _status.Text = "بررسی نسخه ناموفق بود.";
            PersianFormMessageBox.Show("بررسی به‌روزرسانی انجام نشد.\n\n" + ex.Message, Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false); }
    }

    private async Task DownloadAsync()
    {
        if (_busy || string.IsNullOrWhiteSpace(_selectedFile)) return;
        SetBusy(true, "در حال دریافت بسته به‌روزرسانی...");
        UpdaterDiagnostics.Record("updater.download.started", new { packageType = _isDelta ? "delta" : "full", expectedBytes = _selectedSize });
        _progress.Value = 0;
        try
        {
            if (await IsCachedFileValidAsync(_selectedFile))
            {
                _status.Text = "فایل کامل قبلی پیدا شد و صحت آن تأیید شد؛ دانلود مجدد لازم نیست.";
            }
            else
            {
                var partial = _selectedFile + ".download";
                long received = File.Exists(partial) ? new FileInfo(partial).Length : 0;
                if (_selectedSize > 0 && received >= _selectedSize)
                {
                    await using var completed = File.OpenRead(partial);
                    var completedHash = Convert.ToHexString(await SHA256.HashDataAsync(completed));
                    if (received == _selectedSize && string.Equals(completedHash, _selectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Move(partial, _selectedFile, true);
                        received = 0;
                    }
                    else
                    {
                        File.Delete(partial);
                        received = 0;
                    }
                }
                using var request = new HttpRequestMessage(HttpMethod.Get, _selectedUrl);
                if (received > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(received, null);
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                var append = received > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                if (!append) received = 0;
                var total = _selectedSize > 0 ? _selectedSize : received + (response.Content.Headers.ContentLength ?? 0);
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = new FileStream(partial, append ? FileMode.Append : FileMode.Create,
                    FileAccess.Write, FileShare.None, 131072, true);
                var buffer = new byte[131072];
                while (true)
                {
                    var count = await input.ReadAsync(buffer);
                    if (count == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, count));
                    received += count;
                    if (total > 0) _progress.Value = (int)Math.Clamp(received * 1000 / total, 0, 1000);
                    _status.Text = "دریافت‌شده: " + FormatBytes(received) +
                        (total > 0 ? " از " + FormatBytes(total) : "");
                }
                await output.FlushAsync();
                if (_selectedSize > 0 && new FileInfo(partial).Length != _selectedSize)
                    throw new EndOfStreamException("حجم فایل دریافتی کامل نیست؛ فایل ناقص برای نصب پذیرفته نشد.");
                await using var stream = File.OpenRead(partial);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                if (!string.Equals(hash, _selectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("صحت فایل دریافتی تأیید نشد؛ نصب انجام نمی‌شود.");
                File.Move(partial, _selectedFile, true);
            }
            _progress.Value = 1000;
            _status.Text = "دریافت و بررسی صحت فایل کامل شد؛ آماده اجرا است.";
            _install.Enabled = true;
            _download.Enabled = false;
            UpdaterDiagnostics.Record("updater.download.completed", new { actualBytes = new FileInfo(_selectedFile).Length, packageType = _isDelta ? "delta" : "full" });
        }
        catch (Exception ex)
        {
            UpdaterDiagnostics.RecordException("updater.download.failed", ex, new { packageType = _isDelta ? "delta" : "full", expectedBytes = _selectedSize });
            _status.Text = "دریافت کامل نشد؛ اجرای فایل ناقص مجاز نیست.";
            PersianFormMessageBox.Show("دریافت به‌روزرسانی کامل نشد.\n\n" + ex.Message, Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false); }
    }

    private async Task<bool> IsCachedFileValidAsync(string path)
    {
        if (!File.Exists(path)) return false;
        var info = new FileInfo(path);
        if (_selectedSize > 0 && info.Length != _selectedSize) return false;
        await using var stream = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        return string.Equals(hash, _selectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private async Task StartInstallationAsync()
    {
        if (_busy || !File.Exists(_selectedFile) || !IsValidInstallDirectory(_installPath.Text)) return;
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            };
            start.ArgumentList.Add("0");
            start.ArgumentList.Add(_selectedFile);
            start.ArgumentList.Add(Path.GetFullPath(_installPath.Text));
            start.ArgumentList.Add(_selectedHash);
            if (_isDelta && !string.IsNullOrWhiteSpace(_selectedBaseVersion))
                start.ArgumentList.Add("--base-version=" + _selectedBaseVersion);
            if (UpdaterPackageRules.IsInstallerMode(_isDelta, _selectedFile))
                start.ArgumentList.Add("--installer");
            _install.Enabled = false;
            UpdaterDiagnostics.Record("updater.install.launching", new { packageType = string.Equals(Path.GetExtension(_selectedFile), ".exe", StringComparison.OrdinalIgnoreCase) ? "installer" : (_isDelta ? "delta" : "full"), version = _manifest?.Version });
            _status.Text = "نصب‌کننده مستقل در حال اجراست؛ بررسی آمادگی، مهلت پاسخ و در صورت نیاز توقف اجباری را خود نصب‌کننده مدیریت می‌کند.";
            _ = Process.Start(start) ?? throw new InvalidOperationException("فرایند نصب به‌روزرسانی اجرا نشد.");
            Close();
        }
        catch (Exception ex)
        {
            UpdaterDiagnostics.RecordException("updater.install.launch_failed", ex, new { version = _manifest?.Version });
            _install.Enabled = File.Exists(_selectedFile);
            _status.Text = "آماده‌سازی یا اجرای نصب انجام نشد؛ آریا بسته نمی‌شود.";
            PersianFormMessageBox.Show("اجرای نصب‌کننده ناموفق بود.\n\n" + ex.Message, Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static async Task<UpdateManifest> ReadLatestReleaseAsync(HttpContent content, CancellationToken cancellationToken = default)
    {
        using var doc = await JsonDocument.ParseAsync(await content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        const string prefix = "arya-windows-v";
        if (!tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("برچسب نسخه آخرین انتشار معتبر نیست.");
        var version = tag[prefix.Length..];
        if (!Version.TryParse(NormalizeVersion(version), out _)) throw new InvalidDataException("شماره نسخه آخرین انتشار معتبر نیست.");
        var asset = root.GetProperty("assets").EnumerateArray().FirstOrDefault(x =>
        {
            var name = x.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            return name.StartsWith("Arya-Delta-Windows-x64-v", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        });
        if (asset.ValueKind != JsonValueKind.Object) throw new InvalidDataException("بسته به‌روزرسانی EXE در آخرین انتشار پیدا نشد.");
        var url = asset.GetProperty("browser_download_url").GetString() ?? "";
        var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
        if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = digest[7..];
        var size = asset.GetProperty("size").GetInt64();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || !IsSha256(digest) || size <= 0)
            throw new InvalidDataException("نشانی، شناسه صحت یا حجم بسته به‌روزرسانی معتبر نیست.");
        return new UpdateManifest { Version = version, DownloadUrl = url, Sha256 = digest, SizeBytes = size, IsDelta = true };
    }

    private void ResetSelection()
    {
        _manifest = null;
        _selectedUrl = _selectedHash = _selectedFile = _selectedBaseVersion = "";
        _selectedSize = 0;
        _download.Enabled = false;
        _install.Enabled = false;
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        _check.Enabled = !busy;
        _browse.Enabled = !busy;
        _diagnose.Enabled = !busy;
        if (message is not null) _status.Text = message;
        UseWaitCursor = busy;
    }

    private static string NormalizeVersion(string value)
    {
        var parts = (value ?? "").Split('.');
        return parts.Length == 3 ? value + ".0" : value;
    }

    private static bool IsSha256(string value) => UpdaterPackageRules.IsSha256(value);

    private static string PersianDigits(string value)
    {
        const string western = "0123456789";
        const string persian = "۰۱۲۳۴۵۶۷۸۹";
        return string.Create(value.Length, value, (buffer, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var index = western.IndexOf(source[i]);
                buffer[i] = index >= 0 ? persian[index] : source[i];
            }
        });
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["بایت", "کیلوبایت", "مگابایت", "گیگابایت"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return PersianDigits(size.ToString("0.0")) + " " + units[unit];
    }

    private sealed class DeltaPackageOption
    {
        public string BaseVersion { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public long SizeBytes { get; set; }
    }

    private sealed class UpdateManifest
    {
        public string Version { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public long SizeBytes { get; set; }
        public bool IsDelta { get; set; }
        public string DeltaFromVersion { get; set; } = "";
        public JsonElement DeltaFromVersions { get; set; }
        public string FullDownloadUrl { get; set; } = "";
        public string FullSha256 { get; set; } = "";
        public long FullSizeBytes { get; set; }
        public JsonElement DeltaPackages { get; set; }

        public IReadOnlyList<DeltaPackageOption> GetDeltaPackages()
        {
            if (DeltaPackages.ValueKind != JsonValueKind.Array) return [];
            return DeltaPackages.EnumerateArray()
                .Select(x => new DeltaPackageOption
                {
                    BaseVersion = x.TryGetProperty("baseVersion", out var b) ? b.GetString() ?? "" : "",
                    DownloadUrl = x.TryGetProperty("downloadUrl", out var u) ? u.GetString() ?? "" : "",
                    Sha256 = x.TryGetProperty("sha256", out var h) ? h.GetString() ?? "" : "",
                    SizeBytes = x.TryGetProperty("sizeBytes", out var s) && s.TryGetInt64(out var n) ? n : 0
                })
                .Where(x => !string.IsNullOrWhiteSpace(x.BaseVersion) &&
                    !string.IsNullOrWhiteSpace(x.DownloadUrl) && IsSha256(x.Sha256) && x.SizeBytes > 0)
                .ToArray();
        }

        public IReadOnlyList<string> GetDeltaFromVersions()
        {
            if (DeltaFromVersions.ValueKind == JsonValueKind.String)
            {
                var value = DeltaFromVersions.GetString();
                return string.IsNullOrWhiteSpace(value) ? [] : [value];
            }
            if (DeltaFromVersions.ValueKind == JsonValueKind.Array)
                return DeltaFromVersions.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString()!)
                    .Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            return [];
        }
    }
}
