using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Diagnostics;
using System.Net;

namespace AryaContractorManagement;

public sealed class MainWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ToolStripStatusLabel _status = new("در حال راه‌اندازی نسخه آفلاین آریا...");
    private readonly string _dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Data");
    private Process? _server;
    private const string LocalUrl = "http://127.0.0.1:5187";

    public MainWindow()
    {
        Text = "سامانه هوشمند مدیریت پیمانکار آریا";
        WindowState = FormWindowState.Maximized;
        MinimumSize = new Size(1024, 700);
        StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.No;
        BackColor = Color.FromArgb(16, 28, 51);
        Icon = SystemIcons.Application;

        var strip = new StatusStrip { SizingGrip = false, BackColor = Color.FromArgb(16, 28, 51), ForeColor = Color.White };
        _status.ForeColor = Color.White;
        strip.Items.Add(_status);
        Controls.Add(_web);
        Controls.Add(strip);
        strip.Dock = DockStyle.Bottom;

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
            start.Environment["ASPNETCORE_URLS"] = LocalUrl;
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["IRP_STORAGE"] = "sqlite";
            start.Environment["ConnectionStrings__Irp"] = "Data Source=" + databasePath;
            start.Environment["Jwt__Issuer"] = "Arya.Local";
            start.Environment["Jwt__Audience"] = "Arya.Desktop";
            start.Environment["Jwt__SigningKey"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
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
                    (uri.Scheme == Uri.UriSchemeMailto || uri.Scheme == Uri.UriSchemeTel))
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
                    ? "نسخه آفلاین فعال است | پایگاه‌داده محلی SQLite"
                    : "بارگذاری رابط آریا ناموفق بود.";
            };
            _web.Source = new Uri(LocalUrl);
        }
        catch (Exception ex)
        {
            _status.Text = "راه‌اندازی نسخه آفلاین ناموفق بود.";
            MessageBox.Show(
                "برنامه نتوانست سرویس و پایگاه‌داده محلی را راه‌اندازی کند.\n\n" + ex.Message,
                "سامانه آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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
}
