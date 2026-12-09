using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Diagnostics;

namespace AryaContractorManagement;

public sealed class MainWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ToolStripStatusLabel _status = new("در حال آماده‌سازی سامانه آریا...");
    private readonly string _appUrl = Environment.GetEnvironmentVariable("ARYA_APP_URL")
        ?? "https://irp-v1-preview.onrender.com";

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

        Load += async (_, _) => await InitializeWebAppAsync();
    }

    private async Task InitializeWebAppAsync()
    {
        try
        {
            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AryaContractorManagement", "WebView2");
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
                else
                {
                    _status.Text = "سامانه آریا | " + e.Uri;
                }
            };
            _web.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                _status.Text = e.IsSuccess
                    ? "سامانه آریا آماده است"
                    : "اتصال برقرار نشد؛ اینترنت یا دسترسی به سرور را بررسی کنید.";
            };
            _web.Source = new Uri(_appUrl);
        }
        catch (Exception ex)
        {
            _status.Text = "راه‌اندازی مرورگر داخلی ناموفق بود.";
            MessageBox.Show(
                "برای اجرای برنامه، Microsoft Edge WebView2 Runtime باید نصب باشد.\n\n" +
                "دریافت Runtime:\nhttps://go.microsoft.com/fwlink/p/?LinkId=2124703\n\n" +
                "جزئیات: " + ex.Message,
                "سامانه آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
