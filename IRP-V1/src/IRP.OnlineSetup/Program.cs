using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;

ApplicationConfiguration.Initialize();
Application.Run(new OnlineSetupForm());

sealed class OnlineSetupForm : Form
{
    private const string ManifestUrl = "https://github.com/persianboy64-cpu/IrpDna/releases/latest/download/arya-update.json";
    private readonly Label _status = new() { Dock = DockStyle.Top, Height = 58, TextAlign = ContentAlignment.MiddleCenter, Text = "در حال بررسی آخرین نسخه آریا..." };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = 24, Style = ProgressBarStyle.Marquee };
    private readonly Button _cancel = new() { Dock = DockStyle.Bottom, Height = 38, Text = "لغو" };
    private readonly CancellationTokenSource _cts = new();
    private bool _finished;

    public OnlineSetupForm()
    {
        Text = "نصب آنلاین آریا";
        Width = 480;
        Height = 180;
        MinimumSize = new Size(480, 180);
        MaximumSize = new Size(480, 180);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        RightToLeft = RightToLeft.Yes;
        Controls.Add(_progress);
        Controls.Add(_status);
        Controls.Add(_cancel);
        _cancel.Click += (_, _) => { if (!_finished) _cts.Cancel(); else Close(); };
        Shown += async (_, _) => await InstallLatestAsync();
        FormClosing += (_, e) =>
        {
            if (!_finished && !_cts.IsCancellationRequested)
            {
                _cts.Cancel();
                e.Cancel = true;
            }
        };
    }

    private async Task InstallLatestAsync()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AryaContractorManagement", "OnlineSetup");
        Directory.CreateDirectory(root);
        var installerPath = Path.Combine(root, "Arya-Setup-Windows-x64.exe");
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
            {
                Timeout = TimeSpan.FromMinutes(15)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Arya-Online-Setup/1.0");
            SetStatus("در حال دریافت اطلاعات آخرین نسخه...");
            using var manifestResponse = await client.GetAsync(ManifestUrl, HttpCompletionOption.ResponseHeadersRead, _cts.Token);
            manifestResponse.EnsureSuccessStatusCode();
            var manifest = await manifestResponse.Content.ReadFromJsonAsync<UpdateManifest>(cancellationToken: _cts.Token)
                ?? throw new InvalidDataException("فایل اطلاعات نسخه خالی یا نامعتبر است.");

            if (string.IsNullOrWhiteSpace(manifest.Version) ||
                string.IsNullOrWhiteSpace(manifest.FullDownloadUrl) ||
                manifest.FullSizeBytes <= 0 ||
                manifest.FullSizeBytes > 1024L * 1024 * 1024 ||
                manifest.FullSha256.Length != 64 || !manifest.FullSha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("اطلاعات فایل نصب در فهرست انتشار معتبر نیست.");

            if (!Uri.TryCreate(manifest.FullDownloadUrl, UriKind.Absolute, out var downloadUri) ||
                downloadUri.Scheme != Uri.UriSchemeHttps ||
                !string.Equals(downloadUri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("نشانی دریافت فایل نصب معتبر یا امن نیست.");

            SetStatus("در حال دریافت نسخه " + manifest.Version + "...");
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Minimum = 0;
            _progress.Maximum = 1000;

            using var response = await client.GetAsync(downloadUri, HttpCompletionOption.ResponseHeadersRead, _cts.Token);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? manifest.FullSizeBytes;
            await using (var input = await response.Content.ReadAsStreamAsync(_cts.Token))
            await using (var output = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
            {
                var buffer = new byte[128 * 1024];
                long received = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, _cts.Token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, count), _cts.Token);
                    received += count;
                    if (total > 0)
                    {
                        var value = (int)Math.Clamp(received * 1000 / total, 0, 1000);
                        if (!IsDisposed) BeginInvoke(new Action(() => _progress.Value = value));
                        SetStatus("دریافت نسخه " + manifest.Version + " — " + FormatBytes(received) + " از " + FormatBytes(total));
                    }
                }
            }

            SetStatus("در حال بررسی صحت فایل نصب...");
            await using (var file = File.OpenRead(installerPath))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, _cts.Token));
                if (!string.Equals(hash, manifest.FullSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("تأیید صحت فایل نصب ناموفق بود؛ فایل اجرا نخواهد شد.");
            }

            SetStatus("دریافت و بررسی کامل شد؛ نصب‌کننده ویندوز اجرا می‌شود...");
            _finished = true;
            _cancel.Text = "بستن";
            var process = Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true })
                ?? throw new InvalidOperationException("اجرای نصب‌کننده ویندوز آغاز نشد.");
            _status.Text = "نصب‌کننده آریا اجرا شد. مراحل نصب را در پنجره بازشده تکمیل کنید.";
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Value = 1000;
            _ = process;
        }
        catch (OperationCanceledException)
        {
            TryDelete(installerPath);
            SetStatus("عملیات نصب لغو شد.");
            Finish();
        }
        catch (Exception ex)
        {
            TryDelete(installerPath);
            SetStatus("نصب آنلاین انجام نشد:\r\n" + ex.Message);
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Value = 0;
            _finished = true;
            _cancel.Text = "بستن";
            MessageBox.Show(this, ex.Message, "خطا در نصب آنلاین آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetStatus(string value)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action(() => _status.Text = value)); return; }
        _status.Text = value;
    }

    private void Finish()
    {
        _finished = true;
        _cancel.Text = "بستن";
    }

    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value.ToString("0.0") + " " + units[unit];
    }

    private sealed class UpdateManifest
    {
        public string Version { get; set; } = "";
        public string FullDownloadUrl { get; set; } = "";
        public string FullSha256 { get; set; } = "";
        public long FullSizeBytes { get; set; }
    }
}
