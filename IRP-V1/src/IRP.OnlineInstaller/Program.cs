using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AryaOnlineInstaller;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new InstallerForm());
    }
}

internal sealed class InstallerForm : Form
{
    private const string Api = "https://api.github.com/repos/persianboy64-cpu/IrpDna/releases/latest";
    private const string AppExe = "AryaContractorManagement.exe";
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly Label _status = new() { TextAlign = ContentAlignment.MiddleRight };
    private readonly Label _version = new() { TextAlign = ContentAlignment.MiddleRight };
    private readonly Label _info = new() { TextAlign = ContentAlignment.TopRight, AutoEllipsis = true };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 100 };
    private readonly Button _install = new() { Text = "دریافت و نصب", Enabled = false };
    private readonly Button _cancel = new() { Text = "انصراف" };
    private readonly Button _browse = new() { Text = "انتخاب پوشه نسخه قبلی" };
    private ReleaseInfo? _release;
    private string? _installDir;
    private string? _currentVersion;
    private CancellationTokenSource? _cts;
    private bool _busy;

    public InstallerForm()
    {
        Text = "نصاب آنلاین آریا";
        Width = 590; Height = 320; MinimumSize = new Size(540, 300);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Font = new Font("Segoe UI", 10F);
        var title = new Label { Text = "نصب و به‌روزرسانی نرم‌افزار آریا", Font = new Font("Segoe UI", 15F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight };
        title.SetBounds(24, 18, 520, 38);
        _status.SetBounds(24, 66, 520, 28);
        _version.SetBounds(24, 100, 520, 28);
        _info.SetBounds(24, 134, 520, 58);
        _progress.SetBounds(24, 204, 520, 20);
        _install.SetBounds(344, 240, 200, 36);
        _cancel.SetBounds(224, 240, 108, 36);
        _browse.SetBounds(24, 240, 190, 36);
        _browse.Click += (_, _) => SelectExistingInstall();
        _install.Click += async (_, _) => await DownloadAndInstallAsync();
        _cancel.Click += (_, _) => { if (_busy) _cts?.Cancel(); else Close(); };
        Controls.AddRange([title, _status, _version, _info, _progress, _install, _cancel, _browse]);
        Shown += async (_, _) => await CheckLatestAsync();
        FormClosed += (_, _) => { _cts?.Cancel(); _http.Dispose(); };
    }

    private async Task CheckLatestAsync()
    {
        Busy(true, "در حال بررسی آخرین نسخه پایدار...");
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Api);
            req.Headers.UserAgent.ParseAdd("Arya-Online-Installer/1.0");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var checkTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var response = await _http.SendAsync(req, checkTimeout.Token);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(checkTimeout.Token));
            var root = doc.RootElement;
            if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
                throw new InvalidDataException("انتشار دریافت‌شده نسخه پایدار عمومی نیست.");
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            var match = Regex.Match(tag, @"^arya-windows-v(?<v>\d+(?:\.\d+){1,3})$");
            if (!match.Success || !Version.TryParse(match.Groups["v"].Value, out var latest))
                throw new InvalidDataException("شماره نسخه انتشار معتبر نیست.");

            var assets = root.GetProperty("assets").EnumerateArray().ToArray();
            var asset = assets.FirstOrDefault(x => x.GetProperty("name").GetString() == "Arya-Setup-Windows-x64.exe");
            if (asset.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException("نصاب کامل ویندوز در انتشار پیدا نشد.");
            var url = asset.GetProperty("browser_download_url").GetString() ?? "";
            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            var sha = digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true ? digest[7..] : "";
            if (string.IsNullOrWhiteSpace(sha))
            {
                var manifest = assets.FirstOrDefault(x => x.GetProperty("name").GetString() == "arya-update.json");
                if (manifest.ValueKind != JsonValueKind.Undefined)
                {
                    using var m = await _http.GetStreamAsync(manifest.GetProperty("browser_download_url").GetString());
                    using var md = await JsonDocument.ParseAsync(m);
                    sha = md.RootElement.TryGetProperty("fullSha256", out var h) ? h.GetString() ?? "" : "";
                }
            }
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                size <= 0 || size > 1_500_000_000 || !Regex.IsMatch(sha, "^[a-fA-F0-9]{64}$"))
                throw new InvalidDataException("نشانی دانلود یا اطلاعات اعتبارسنجی نصاب معتبر نیست.");

            _release = new ReleaseInfo(match.Groups["v"].Value, latest, uri, size, sha,
                root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "");
            (_installDir, _currentVersion) = DetectInstall();
            var installed = Version.TryParse(_currentVersion, out var current) ? current : null;
            _version.Text = installed is null
                ? "آخرین نسخه آماده نصب: " + Fa(_release.Version)
                : "نسخه نصب‌شده: " + Fa(_currentVersion!) + "    |    آخرین نسخه: " + Fa(_release.Version);
            _info.Text = "حجم نصاب کامل: " + Bytes(size) +
                (string.IsNullOrWhiteSpace(_release.Notes) ? "" : Environment.NewLine + "توضیحات: " + FirstLine(_release.Notes));
            _status.Text = installed is null ? "نسخه پایدار برای نصب پیدا شد."
                : installed < latest ? "نسخه جدیدتر برای به‌روزرسانی پیدا شد." : "آخرین نسخه از قبل نصب شده است.";
            _install.Text = installed is not null && installed >= latest ? "نصب مجدد نسخه فعلی" : "دریافت و نصب";
            _install.Enabled = true;
        }
        catch (Exception ex)
        {
            _status.Text = "بررسی نسخه ناموفق بود.";
            _info.Text = ex is HttpRequestException ? "ارتباط با اینترنت یا مخزن انتشار برقرار نشد."
                : "جزئیات: " + ex.Message;
        }
        finally { Busy(false, _status.Text); }
    }

    private async Task DownloadAndInstallAsync()
    {
        if (_release is null) return;
        var answer = MessageBox.Show(
            "آخرین نسخه پایدار آریا: " + Fa(_release.Version) + Environment.NewLine +
            "حجم دانلود: " + Bytes(_release.Size) + Environment.NewLine + Environment.NewLine +
            "پس از دریافت و بررسی سلامت فایل، نصب‌کننده اجرا می‌شود. در صورت وجود نسخه قبلی، مسیر نصب همان مسیر قبلی خواهد بود." +
            Environment.NewLine + Environment.NewLine + "آیا ادامه می‌دهید؟",
            "تأیید دریافت و نصب", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        Busy(true, "در حال دریافت نصاب کامل...");
        _cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        string? temp = null;
        try
        {
            var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AryaContractorManagement", "OnlineInstaller");
            Directory.CreateDirectory(cache);
            temp = Path.Combine(cache, "Arya-Setup-" + _release.Version + ".download");
            var final = Path.Combine(cache, "Arya-Setup-" + _release.Version + ".exe");
            if (File.Exists(temp)) File.Delete(temp);
            using var req = new HttpRequestMessage(HttpMethod.Get, _release.Url);
            req.Headers.UserAgent.ParseAdd("Arya-Online-Installer/1.0");
            using var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, _cts.Token);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(_cts.Token);
            await using var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[131072];
            long count = 0;
            int n;
            while ((n = await source.ReadAsync(buffer, _cts.Token)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, n), _cts.Token);
                hash.AppendData(buffer, 0, n);
                count += n;
                _progress.Value = (int)Math.Clamp(count * 100d / _release.Size, 0, 100);
                _status.Text = "دریافت نصاب: " + Fa(_progress.Value.ToString(CultureInfo.InvariantCulture)) +
                    "٪  (" + Bytes(count) + " از " + Bytes(_release.Size) + ")";
            }
            await target.FlushAsync(_cts.Token);
            var actual = Convert.ToHexString(hash.GetHashAndReset());
            if (count != _release.Size || !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(actual), Convert.FromHexString(_release.Sha256)))
                throw new InvalidDataException("حجم یا SHA-256 فایل دریافتی با اطلاعات انتشار مطابقت ندارد؛ فایل اجرا نشد.");

            target.Close();
            if (!await PrepareRunningAppAsync())
            {
                _status.Text = "نصب لغو شد؛ برنامه فعلی بسته نشد.";
                Busy(false, _status.Text);
                return;
            }
            if (File.Exists(final)) File.Delete(final);
            File.Move(temp, final); temp = final;
            var start = new ProcessStartInfo(final) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(final)! };
            if (!string.IsNullOrWhiteSpace(_installDir)) start.ArgumentList.Add("/DIR=" + _installDir);
            _ = Process.Start(start) ?? throw new InvalidOperationException("اجرای نصب‌کننده ناموفق بود.");
            Close();
        }
        catch (OperationCanceledException)
        {
            _status.Text = "دریافت لغو شد؛ نصب انجام نشد.";
            if (temp is not null && File.Exists(temp)) File.Delete(temp);
            Busy(false, _status.Text);
        }
        catch (Exception ex)
        {
            _status.Text = "دریافت یا اعتبارسنجی ناموفق بود.";
            _info.Text = ex.Message;
            if (temp is not null && File.Exists(temp)) try { File.Delete(temp); } catch { }
            Busy(false, _status.Text);
        }
        finally { _cts?.Dispose(); _cts = null; }
    }

    private void SelectExistingInstall()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "پوشه‌ای را انتخاب کنید که فایل AryaContractorManagement.exe داخل آن قرار دارد.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var executable = Path.Combine(dialog.SelectedPath, AppExe);
        if (!File.Exists(executable))
        {
            MessageBox.Show("فایل اجرایی آریا در پوشه انتخاب‌شده پیدا نشد.", "مسیر نامعتبر",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _installDir = dialog.SelectedPath;
        _currentVersion = FileVersionInfo.GetVersionInfo(executable).ProductVersion;
        _version.Text = "مسیر نسخه قبلی: " + _installDir +
            (string.IsNullOrWhiteSpace(_currentVersion) ? "" : "    |    نسخه: " + Fa(_currentVersion));
        _status.Text = "نسخه جدید در همین مسیر نصب خواهد شد.";
    }

    private async Task<bool> PrepareRunningAppAsync()
    {
        var processes = GetAryaProcesses();
        if (processes.Count == 0) return true;

        var ready = false;
        var reason = "آریا آمادگی خود را برای نصب اعلام نکرد.";
        using (var pipe = new NamedPipeClientStream(".", "Arya.Update.Prepare", PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            try
            {
                using var connect = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await pipe.ConnectAsync(connect.Token);
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                await writer.WriteLineAsync("PREPARE");
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
                var response = await reader.ReadLineAsync(timeout.Token);
                if (response == "READY")
                {
                    ready = true;
                    await writer.WriteLineAsync("CLOSE");
                }
                else
                    reason = response?.StartsWith("REJECT:", StringComparison.Ordinal) == true
                        ? response["REJECT:".Length..] : reason;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException)
            {
                reason = "ارتباط امن برای آماده‌سازی و بستن آریا برقرار نشد.";
            }
        }

        if (ready && await WaitForAryaExitAsync(TimeSpan.FromSeconds(30))) return true;
        if (ready) reason = "آریا آمادگی خود را اعلام کرد، اما در مهلت مقرر به‌طور کامل بسته نشد.";
        var choice = MessageBox.Show(
            reason + Environment.NewLine + Environment.NewLine +
            "برای جلوگیری از ازدست‌رفتن اطلاعات، ابتدا ذخیره‌سازی را بررسی کنید. آیا می‌خواهید فرایندهای باقی‌مانده آریا به‌صورت اجباری بسته شوند و نصب ادامه یابد؟",
            "آماده‌سازی آریا برای نصب", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (choice != DialogResult.Yes) return false;

        foreach (var process in GetAryaProcesses())
        {
            try
            {
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(10000))
                    throw new IOException("فرایند آریا پس از درخواست توقف اجباری بسته نشد.");
            }
            catch (InvalidOperationException) { }
            finally { process.Dispose(); }
        }
        return await WaitForAryaExitAsync(TimeSpan.FromSeconds(10));
    }

    private List<Process> GetAryaProcesses()
    {
        var result = new List<Process>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppExe)))
        {
            try
            {
                var executable = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(_installDir) || string.IsNullOrWhiteSpace(executable) ||
                    string.Equals(Path.GetFullPath(Path.GetDirectoryName(executable)!), Path.GetFullPath(_installDir),
                        StringComparison.OrdinalIgnoreCase))
                    result.Add(process);
                else
                    process.Dispose();
            }
            catch
            {
                result.Add(process);
            }
        }
        return result;
    }

    private async Task<bool> WaitForAryaExitAsync(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            var processes = GetAryaProcesses();
            var active = processes.Count;
            foreach (var process in processes) process.Dispose();
            if (active == 0) return true;
            await Task.Delay(500);
        }
        var remaining = GetAryaProcesses();
        foreach (var process in remaining) process.Dispose();
        return remaining.Count == 0;
    }

    private static (string? Path, string? Version) DetectInstall()
    {
        var local = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var localExe = Path.Combine(local, AppExe);
        if (File.Exists(localExe))
            return (local, FileVersionInfo.GetVersionInfo(localExe).ProductVersion);

        const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{A4F5B6E1-5D8C-4D30-9A2C-4A7A20261217}_is1";
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Default })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(keyPath);
                if (key is null) continue;
                var dir = key.GetValue("InstallLocation") as string;
                if (string.IsNullOrWhiteSpace(dir))
                {
                    var icon = key.GetValue("DisplayIcon") as string;
                    if (!string.IsNullOrWhiteSpace(icon)) dir = Path.GetDirectoryName(icon.Trim('"'));
                }
                if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, AppExe)))
                    return (dir, key.GetValue("DisplayVersion") as string ??
                        FileVersionInfo.GetVersionInfo(Path.Combine(dir, AppExe)).ProductVersion);
            }
            catch { }
        }
        return (null, null);
    }

    private void Busy(bool busy, string message)
    {
        _busy = busy; _status.Text = message; _install.Enabled = !busy && _release is not null;
        _browse.Enabled = !busy; _cancel.Text = busy ? "لغو دریافت" : "انصراف"; UseWaitCursor = busy;
    }

    private static string Bytes(long value)
    {
        string[] units = ["بایت", "کیلوبایت", "مگابایت", "گیگابایت"];
        double size = value; var i = 0;
        while (size >= 1024 && i < units.Length - 1) { size /= 1024; i++; }
        return Fa(size.ToString("0.0", CultureInfo.InvariantCulture)) + " " + units[i];
    }

    private static string Fa(string value)
    {
        const string latin = "0123456789", persian = "۰۱۲۳۴۵۶۷۸۹";
        return string.Concat(value.Select(ch => { var i = latin.IndexOf(ch); return i < 0 ? ch : persian[i]; }));
    }

    private static string FirstLine(string value)
    {
        var line = value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return line.Length > 145 ? line[..145] + "..." : line;
    }

    private sealed record ReleaseInfo(string Version, Version Parsed, Uri Url, long Size, string Sha256, string Notes);
}