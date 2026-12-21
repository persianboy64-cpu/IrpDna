using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Win32;

ApplicationConfiguration.Initialize();
Application.Run(new BootstrapForm());

internal sealed class BootstrapForm : Form
{
    private const string ReleaseApiUrl = "https://api.github.com/repos/persianboy64-cpu/IrpDna/releases/latest";
    private static readonly HttpClient Http = CreateHttpClient();
    private static HttpClient CreateHttpClient() { var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) }; c.DefaultRequestHeaders.UserAgent.ParseAdd("AryaOnlineSetup/1.0"); c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json"); return c; }
    private readonly Label _status = new() { Dock = DockStyle.Top, Height = 58, TextAlign = ContentAlignment.MiddleCenter, RightToLeft = RightToLeft.Yes, Text = "برای دریافت آخرین نسخه آریا آماده است." };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = 24, Style = ProgressBarStyle.Continuous, Maximum = 1000 };
    private readonly Button _install = new() { Dock = DockStyle.Bottom, Height = 44, Text = "دریافت و نصب آریا", Enabled = false };
    private readonly Button _close = new() { Dock = DockStyle.Bottom, Height = 36, Text = "بستن" };
    private string _url = "";
    private string _hash = "";
    private long _size;

    public BootstrapForm()
    {
        Text = "نصب آنلاین سامانه آریا";
        Width = 520; Height = 220; StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Controls.Add(_status); Controls.Add(_progress); Controls.Add(_close); Controls.Add(_install);
        _close.Click += (_, _) => Close();
        _install.Click += async (_, _) => await DownloadAndInstallAsync();
        Shown += async (_, _) => await ReadManifestAsync();
    }

    private async Task ReadManifestAsync()
    {
        try
        {
            _status.Text = "در حال بررسی نسخه نصب‌شده و آخرین انتشار...";
            using var response = await Http.GetAsync(ReleaseApiUrl);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var root = json.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            const string prefix = "arya-windows-v";
            if (!tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("برچسب نسخه آخرین انتشار معتبر نیست.");
            var version = tag[prefix.Length..];
            if (!Version.TryParse(NormalizeVersion(version), out var latest)) throw new InvalidDataException("شماره نسخه آخرین انتشار معتبر نیست.");
            var asset = root.GetProperty("assets").EnumerateArray().FirstOrDefault(x =>
            {
                var name = x.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                return name.StartsWith("Arya-Delta-Windows-x64-v", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            });
            if (asset.ValueKind != JsonValueKind.Object) throw new InvalidDataException("بسته نصب/به‌روزرسانی EXE در آخرین انتشار پیدا نشد.");
            _url = asset.GetProperty("browser_download_url").GetString() ?? "";
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            _hash = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : digest;
            _size = asset.GetProperty("size").GetInt64();
            if (!Uri.TryCreate(_url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com" ||
                _hash.Length != 64 || !_hash.All(Uri.IsHexDigit) || _size <= 0) throw new InvalidDataException("اطلاعات بسته منتشرشده معتبر نیست.");
            var current = ReadInstalledVersion();
            if (current.Major > 0 && CompareReleaseVersions(latest, current) <= 0)
            {
                _status.Text = "نسخه نصب‌شده " + current.ToString(3) + " به‌روز است؛ نسخه جدیدتری وجود ندارد.";
                _install.Enabled = false;
                return;
            }
            var prompt = current.Major > 0
                ? "نسخه جدید آریا (" + version + ") منتشر شده است. آیا اجازه می‌دهید بسته به‌روزرسانی دریافت و نصب شود؟"
                : "نسخه آریا (" + version + ") آماده نصب است. آیا مایل به دریافت و نصب آن هستید؟";
            _status.Text = (current.Major > 0 ? "نسخه نصب‌شده: " + current.ToString(3) + "؛ نسخه جدید: " + version : "نسخه " + version + " برای نصب آماده است.") + " حجم: " + FormatBytes(_size);
            _install.Enabled = MessageBox.Show(this, prompt, "به‌روزرسانی آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            if (!_install.Enabled) _status.Text = "عملیات توسط کاربر لغو شد.";
        }
        catch (Exception ex) { _status.Text = "دریافت اطلاعات نسخه ناموفق بود: " + ex.Message; }
    }

    private static Version ReadInstalledVersion()
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var key = hive.OpenSubKey(@"Software\Arya\ContractorManagement");
                var value = key?.GetValue("Version") as string;
                if (Version.TryParse(NormalizeVersion(value ?? ""), out var v)) return v;
            }
            catch { }
            try
            {
                using var uninstall = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var item = uninstall.OpenSubKey(name);
                    var display = item?.GetValue("DisplayName") as string;
                    var value = item?.GetValue("DisplayVersion") as string;
                    if (display?.Contains("Arya", StringComparison.OrdinalIgnoreCase) == true && Version.TryParse(NormalizeVersion(value ?? ""), out var v)) return v;
                }
            }
            catch { }
        }
        return new Version(0, 0, 0, 0);
    }

    private static int CompareReleaseVersions(Version a, Version c)
    {
        var x = a.Major.CompareTo(c.Major); if (x != 0) return x;
        x = a.Minor.CompareTo(c.Minor); if (x != 0) return x;
        return Math.Max(0, a.Build).CompareTo(Math.Max(0, c.Build));
    }

    private static string NormalizeVersion(string value)
    {
        var p = (value ?? "").Split('.');
        return p.Length == 3 ? value + ".0" : value;
    }

    private async Task DownloadAndInstallAsync()
    {
        _install.Enabled = false; _close.Enabled = false; _progress.Value = 0;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AryaContractorManagement", "Bootstrap");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "Arya-Online-Setup.exe");
        var partial = target + ".download";
        try
        {
            _status.Text = "در حال دریافت بسته کم‌حجم نصب/به‌روزرسانی؛ پنجره را نبندید...";
            using var response = await Http.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync();
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
            {
                var buffer = new byte[131072]; long received = 0;
                while (true)
                {
                    var n = await input.ReadAsync(buffer);
                    if (n == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, n)); received += n;
                    _progress.Value = (int)Math.Clamp(received * 1000 / _size, 0, 1000);
                    _status.Text = "دریافت نصاب: " + FormatBytes(received) + " از " + FormatBytes(_size);
                }
                await output.FlushAsync();
            }
            var info = new FileInfo(partial);
            if (info.Length != _size) throw new InvalidDataException("حجم فایل دریافتی کامل نیست.");
            await using (var stream = File.OpenRead(partial))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                if (!actual.Equals(_hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("تأیید صحت نصاب ناموفق بود؛ فایل اجرا نشد.");
            }
            File.Move(partial, target, true);
            _status.Text = "صحت فایل تأیید شد؛ در حال اجرای نصب‌کننده...";
            var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            if (process is null) throw new InvalidOperationException("اجرای نصب‌کننده آغاز نشد.");
            Close();
        }
        catch (Exception ex)
        {
            try { if (File.Exists(partial)) File.Delete(partial); } catch { }
            _status.Text = "نصب انجام نشد: " + ex.Message;
            _install.Enabled = true; _close.Enabled = true;
        }
    }

    private static string FormatBytes(long bytes)
    {
        double value = bytes; string[] units = ["بایت", "کیلوبایت", "مگابایت", "گیگابایت"]; int i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return value.ToString("0.0") + " " + units[i];
    }
}
