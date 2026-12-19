using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;

ApplicationConfiguration.Initialize();
Application.Run(new BootstrapForm());

internal sealed class BootstrapForm : Form
{
    private const string ManifestUrl = "https://github.com/persianboy64-cpu/IrpDna/releases/latest/download/arya-update.json";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };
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
            _status.Text = "در حال بررسی آخرین نسخه منتشرشده...";
            using var response = await Http.GetAsync(ManifestUrl);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var root = json.RootElement;
            _url = root.GetProperty("fullDownloadUrl").GetString() ?? root.GetProperty("downloadUrl").GetString() ?? "";
            _hash = root.GetProperty("fullSha256").GetString() ?? root.GetProperty("sha256").GetString() ?? "";
            _size = root.TryGetProperty("fullSizeBytes", out var size) ? size.GetInt64() : root.GetProperty("sizeBytes").GetInt64();
            if (!Uri.TryCreate(_url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.Host != "github.com" || _hash.Length != 64 || !_hash.All(Uri.IsHexDigit) || _size <= 0)
                throw new InvalidDataException("اطلاعات نصب منتشرشده معتبر نیست.");
            var version = root.TryGetProperty("version", out var v) ? v.GetString() : "";
            _status.Text = "آخرین نسخه " + version + " آماده دریافت است. حجم تقریبی: " + FormatBytes(_size);
            _install.Enabled = true;
        }
        catch (Exception ex) { _status.Text = "دریافت اطلاعات نسخه ناموفق بود: " + ex.Message; }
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
            _status.Text = "در حال دریافت نصاب کامل؛ پنجره را نبندید...";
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
