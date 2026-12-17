using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace AryaContractorManagement;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var persianCulture = CultureInfo.GetCultureInfo("fa-IR");
        CultureInfo.DefaultThreadCurrentCulture = persianCulture;
        CultureInfo.DefaultThreadCurrentUICulture = persianCulture;
        Thread.CurrentThread.CurrentCulture = persianCulture;
        Thread.CurrentThread.CurrentUICulture = persianCulture;
        using var singleInstance = new Mutex(initiallyOwned: true, name: @"Local\AryaContractorManagement.SingleInstance", createdNew: out var isFirstInstance);
        if (!isFirstInstance)
        {
            FormMessageBox.Show(
                "یک نسخه از نرم‌افزار آریا در حال اجراست. برای جلوگیری از تداخل اطلاعات، فقط همان نسخه فعال قابل استفاده است.",
                "آریا در حال اجراست",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        var cloudConsent = DiagnosticService.RequestCloudConsent();
        DiagnosticService.Start(cloudConsent);
        Application.ThreadException += (_, e) => DiagnosticService.Exception("ui-thread", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) DiagnosticService.Exception("unhandled", ex);
            else DiagnosticService.Record("unhandled.non-exception", new { kind = e.ExceptionObject?.GetType().FullName }, "critical");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            DiagnosticService.Exception("unobserved-task", e.Exception);
            e.SetObserved();
        };
        try { Application.Run(new MainWindow()); }
        finally { DiagnosticService.StopAsync().GetAwaiter().GetResult(); }
    }
}
