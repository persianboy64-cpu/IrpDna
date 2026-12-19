using System.Diagnostics;
using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Windows.Forms;
using System.IO.Pipes;
using System.Text;
using System.Net.Http.Json;
using System.Reflection;

if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
    return UpdaterSelfTest.Run();

UpdaterDiagnostics.Start(args);
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    if (e.ExceptionObject is Exception ex)
        UpdaterDiagnostics.RecordException("updater.process.unhandled_exception", ex,
            new { isTerminating = e.IsTerminating });
};
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    UpdaterDiagnostics.RecordException("updater.task.unobserved_exception", e.Exception);
    e.SetObserved();
};
UpdaterDiagnostics.Record("updater.process.started", new { mode = args.Length < 4 ? "manager" : "apply", staged = args.Contains("--staged-updater", StringComparer.OrdinalIgnoreCase) });
ApplicationConfiguration.Initialize();
Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
Application.ThreadException += (_, e) => UpdaterDiagnostics.RecordException("updater.ui.unhandled_exception", e.Exception);

if (args.Length < 4)
{
    Application.Run(new UpdateManagerForm());
    return 0;
}

// Never run the updater from the installation directory: the installer must be able
// to replace AryaUpdater.exe while this process is applying the update.
if (!args.Contains("--staged-updater", StringComparer.OrdinalIgnoreCase))
{
    try
    {
        UpdaterDiagnostics.Record("updater.staging.started");
        LaunchStagedUpdater(args);
        UpdaterDiagnostics.Record("updater.staging.launched");
        return 0;
    }
    catch (Exception ex)
    {
        UpdaterDiagnostics.RecordException("updater.staging.failed", ex);
        var choice = PersianFormMessageBox.Show(
            "آماده‌سازی نسخه مستقل نصب‌کننده با مانع روبه‌رو شد:\n\n" + ex.Message +
            "\n\nمی‌توانید با توقف اجباری فرایندهای آریا، آماده‌سازی نصب‌کننده را دوباره امتحان کنید.",
            "آماده‌سازی نصب‌کننده آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            "فورس استاپ و تلاش مجدد", "لغو");
        if (choice != DialogResult.Yes) return 4;

        try
        {
            if (!int.TryParse(args[0], out var startupParentPid))
                throw new InvalidDataException("شناسه فرایند آریا برای توقف اجباری معتبر نیست.");
            await ForceStopAryaProcessesAsync(Path.GetFullPath(args[2]), startupParentPid);
            LaunchStagedUpdater(args);
            return 0;
        }
        catch (Exception retryError)
        {
            UpdaterDiagnostics.RecordException("updater.staging.retry_failed", retryError);
            PersianFormMessageBox.Show(
                "توقف اجباری یا آماده‌سازی مجدد نصب‌کننده ناموفق بود.\n\n" + retryError.Message,
                "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

if (!int.TryParse(args[0], out var parentPid))
{
    PersianFormMessageBox.Show("شناسه برنامه اصلی معتبر نیست.", "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
    return 2;
}

var archivePath = Path.GetFullPath(args[1]);
var installDirectory = Path.GetFullPath(args[2]);
var expectedHash = args[3];
var installerMode = args.Contains("--installer", StringComparer.OrdinalIgnoreCase);
var expectedBaseVersion = args.FirstOrDefault(x => x.StartsWith("--base-version=", StringComparison.OrdinalIgnoreCase))
    ?.Split('=', 2).Last();
var restartWithLan = args.Contains("--lan", StringComparer.OrdinalIgnoreCase);
var forceStopRetry = args.Contains("--force-stop-retry", StringComparer.OrdinalIgnoreCase);
var workRoot = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "AryaContractorManagement", "Updates");
var stageDirectory = Path.Combine(workRoot, "stage-" + Guid.NewGuid().ToString("N"));
var backupDirectory = Path.Combine(workRoot, "backup-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
var touchedFiles = new List<string>();

try
{
    // Program Files and other protected install locations require an explicit UAC elevation.
    // Keep staging, downloads and backups in the current user's LocalAppData.
    if (!IsAdministrator() && !CanWriteToDirectory(installDirectory))
    {
        try
        {
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("مسیر ابزار به‌روزرسانی مشخص نیست.");
            var elevated = new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(executable)!
            };
            foreach (var argument in args) elevated.ArgumentList.Add(argument);
            _ = Process.Start(elevated)
                ?? throw new InvalidOperationException("اجرای نسخه دارای دسترسی مدیر آغاز نشد.");
            return 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException(
                "درخواست دسترسی مدیر برای نوشتن در پوشه نصب لغو شد؛ نصب‌کننده اجازه تغییر فایل‌ها را ندارد.", ex);
        }
    }

    Directory.CreateDirectory(workRoot);
    UpdaterDiagnostics.Record("updater.apply.started", new { installerMode, forceStopRetry, lanMode = restartWithLan });

    // Validate the downloaded package before asking Arya to close.
    await using (var stream = File.OpenRead(archivePath))
    {
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("صحت فایل به‌روزرسانی تأیید نشد؛ نصب انجام نشد.");
        UpdaterDiagnostics.Record("updater.package.hash_verified");
    }

    if (installerMode)
    {
        if (!string.Equals(Path.GetExtension(archivePath), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("فایل انتخاب‌شده نصب‌کننده معتبر ویندوز نیست.");

        var shutdownResult = await PrepareAndShutdownAryaAsync(installDirectory, parentPid);
        if (!shutdownResult)
        {
            UpdaterDiagnostics.Record("updater.install.cancelled_before_installer", null, "warning");
            return 4;
        }

        var setup = new ProcessStartInfo(archivePath)
        {
            WorkingDirectory = Path.GetDirectoryName(archivePath)!,
            UseShellExecute = true
        };
        setup.ArgumentList.Add("/SILENT");
        setup.ArgumentList.Add("/SUPPRESSMSGBOXES");
        setup.ArgumentList.Add("/NORESTART");
        setup.ArgumentList.Add("/CLOSEAPPLICATIONS");
        setup.ArgumentList.Add("/LOG=" + Path.Combine(workRoot, "installer-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".log"));
        if (restartWithLan) setup.ArgumentList.Add("/LANMODE");
        using var setupProcess = Process.Start(setup)
            ?? throw new InvalidOperationException("نصب‌کننده ویندوز اجرا نشد.");
        await setupProcess.WaitForExitAsync();
        UpdaterDiagnostics.Record("updater.installer.exited", new { exitCode = setupProcess.ExitCode });
        if (setupProcess.ExitCode != 0)
            throw new InvalidOperationException("نصب‌کننده ویندوز با کد خروج " + setupProcess.ExitCode + " متوقف شد. گزارش نصب در پوشه Updates ذخیره شده است.");
        UpdaterDiagnostics.Record("updater.apply.completed", new { mode = "installer" });
        return 0;
    }

    Directory.CreateDirectory(stageDirectory);
    Directory.CreateDirectory(backupDirectory);

    using var package = ZipFile.OpenRead(archivePath);
    UpdaterDiagnostics.Record("updater.package.opened");
    var deltaEntry = package.GetEntry("arya-delta.json");
    List<string> filesToInstall;
    List<string> filesToDelete;

    if (deltaEntry is not null)
    {
        await using var metadataStream = deltaEntry.Open();
        var delta = await JsonSerializer.DeserializeAsync<DeltaManifest>(metadataStream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("فهرست تغییرات بسته معتبر نیست.");
        if (!string.IsNullOrWhiteSpace(expectedBaseVersion) &&
            !string.Equals(delta.BaseVersion, expectedBaseVersion, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("نسخه پایه بسته تغییرات با نسخه نصب‌شده مطابقت ندارد؛ هیچ فایلی تغییر نکرد.");
        if (!string.IsNullOrWhiteSpace(delta.Version) &&
            !Version.TryParse(delta.Version, out _))
            throw new InvalidDataException("شماره نسخه مقصد در بسته تغییرات معتبر نیست.");

        filesToInstall = new List<string>();
        foreach (var item in delta.Files)
        {
            var relative = SafeRelativePath(item.Path);
            var entry = package.GetEntry(relative.Replace(Path.DirectorySeparatorChar, '/'))
                ?? throw new InvalidDataException("فایل تغییر‌یافته در بسته وجود ندارد: " + relative);
            var staged = SafeCombine(stageDirectory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
            await using (var input = entry.Open())
            await using (var output = new FileStream(staged, FileMode.Create, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output);

            await using var verify = File.OpenRead(staged);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(verify));
            if (!string.Equals(actual, item.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("صحت یکی از فایل‌های تغییر‌یافته تأیید نشد: " + relative);
            filesToInstall.Add(relative);
        }

        filesToDelete = delta.Deleted.Select(SafeRelativePath).ToList();
    }
    else
    {
        ZipFile.ExtractToDirectory(archivePath, stageDirectory, overwriteFiles: true);
        filesToInstall = Directory.EnumerateFiles(stageDirectory, "*", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(stageDirectory, x)).ToList();
        filesToDelete = [];
    }

    if (!filesToInstall.Contains("AryaContractorManagement.exe", StringComparer.OrdinalIgnoreCase) &&
        !File.Exists(Path.Combine(installDirectory, "AryaContractorManagement.exe")))
        throw new InvalidDataException("فایل اجرایی اصلی در بسته یا نسخه نصب‌شده پیدا نشد.");

    UpdaterDiagnostics.Record("updater.package.validated", new { filesToInstall = filesToInstall.Count, filesToDelete = filesToDelete.Count, packageType = deltaEntry is null ? "full" : "delta" });
    var packageReady = await PrepareAndShutdownAryaAsync(installDirectory, parentPid);
    if (!packageReady)
    {
        UpdaterDiagnostics.Record("updater.apply.cancelled_before_file_changes", null, "warning");
        try { Directory.Delete(stageDirectory, recursive: true); } catch { }
        try { Directory.Delete(backupDirectory, recursive: true); } catch { }
        return 4;
    }

    UpdaterDiagnostics.Record("updater.apply.file_changes.started", new { installCount = filesToInstall.Count, deleteCount = filesToDelete.Count });
    foreach (var relative in filesToInstall)
    {
        var destination = SafeCombine(installDirectory, relative);
        var source = SafeCombine(stageDirectory, relative);
        BackupBeforeChange(relative, destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, overwrite: true);
    }

    foreach (var relative in filesToDelete)
    {
        var destination = SafeCombine(installDirectory, relative);
        if (!File.Exists(destination) && !Directory.Exists(destination)) continue;
        BackupBeforeChange(relative, destination);
        if (File.Exists(destination)) File.Delete(destination);
        else Directory.Delete(destination, recursive: true);
    }

    var newExecutable = Path.Combine(installDirectory, "AryaContractorManagement.exe");
    var newServer = Path.Combine(installDirectory, "LocalServer", "IRP.Api.exe");
    if (!File.Exists(newExecutable) || !File.Exists(newServer))
        throw new InvalidDataException("پس از اعمال تغییرات، فایل‌های اصلی برنامه پیدا نشدند.");

    var start = new ProcessStartInfo(newExecutable)
    {
        WorkingDirectory = installDirectory,
        UseShellExecute = true
    };
    if (restartWithLan) start.ArgumentList.Add("--lan");
    using (var restarted = Process.Start(start)
        ?? throw new InvalidOperationException("اجرای مجدد برنامه پس از به‌روزرسانی ناموفق بود."))
    {
        UpdaterDiagnostics.Record("updater.application.restarted", new { mode = deltaEntry is null ? "full" : "delta", processId = restarted.Id });
    }
    UpdaterDiagnostics.Record("updater.apply.completed", new { mode = deltaEntry is null ? "full" : "delta", installedFiles = filesToInstall.Count, deletedFiles = filesToDelete.Count });

    try { File.Delete(archivePath); } catch { }
    try { Directory.Delete(stageDirectory, recursive: true); } catch { }
    try { Directory.Delete(backupDirectory, recursive: true); } catch { }
    return 0;
}
catch (Exception ex)
{
    UpdaterDiagnostics.RecordException("updater.apply.failed", ex, new { installerMode, forceStopRetry, touchedFileCount = touchedFiles.Count });
    var rollbackErrors = new List<string>();
    foreach (var relative in touchedFiles.AsEnumerable().Reverse())
    {
        var destination = SafeCombine(installDirectory, relative);
        var backup = SafeCombine(backupDirectory, relative);
        try
        {
            if (File.Exists(destination)) File.Delete(destination);
            else if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);

            if (File.Exists(backup))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(backup, destination, overwrite: true);
            }
        }
        catch (Exception rollbackError)
        {
            rollbackErrors.Add(relative + ": " + rollbackError.Message);
        }
    }

    UpdaterDiagnostics.Record(rollbackErrors.Count == 0 ? "updater.rollback.completed" : "updater.rollback.failed", new { errorCount = rollbackErrors.Count, touchedFileCount = touchedFiles.Count }, rollbackErrors.Count == 0 ? "warning" : "critical");
    try { Directory.Delete(stageDirectory, recursive: true); } catch { }

    var logPath = Path.Combine(workRoot, "update-error-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + ".log");
    try
    {
        Directory.CreateDirectory(workRoot);
        File.WriteAllText(logPath, ex.ToString());
    }
    catch { }

    if (!forceStopRetry)
    {
        var choice = PersianFormMessageBox.Show(
            "به‌روزرسانی با مانع روبه‌رو شد:\n\n" + ex.Message +
            (rollbackErrors.Count > 0
                ? "\n\nبازگردانی کامل نسخه قبلی هم با مانع روبه‌رو شد:\n" + string.Join("\n", rollbackErrors)
                : "\n\nفایل‌های تغییرکرده با موفقیت به وضعیت قبلی بازگردانی شدند.") +
            "\n\nگزارش فنی: " + logPath +
            "\n\nاگر مانع ناشی از فرایند یا قفل فایل باشد، توقف اجباری و تلاش مجدد ممکن است مشکل را حل کند.",
            "مانع در به‌روزرسانی آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            "فورس استاپ و تلاش مجدد", "لغو");

        if (choice == DialogResult.Yes)
        {
            try
            {
                await ForceStopAryaProcessesAsync(installDirectory, parentPid);

                // If a file lock prevented rollback, retry restoring the old files
                // after the Arya process tree has been stopped.
                if (rollbackErrors.Count > 0)
                {
                    var restoreErrors = new List<string>();
                    foreach (var relative in touchedFiles.AsEnumerable().Reverse())
                    {
                        var destination = SafeCombine(installDirectory, relative);
                        var backup = SafeCombine(backupDirectory, relative);
                        try
                        {
                            if (File.Exists(destination)) File.Delete(destination);
                            else if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
                            if (File.Exists(backup))
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                                File.Copy(backup, destination, overwrite: true);
                            }
                        }
                        catch (Exception restoreError)
                        {
                            restoreErrors.Add(relative + ": " + restoreError.Message);
                        }
                    }

                    if (restoreErrors.Count > 0)
                        throw new IOException("پس از توقف اجباری نیز بازگردانی نسخه قبلی کامل نشد: " +
                            string.Join(" | ", restoreErrors));
                }

                var executable = Environment.ProcessPath
                    ?? throw new InvalidOperationException("مسیر ابزار به‌روزرسانی مشخص نیست.");
                var retry = new ProcessStartInfo(executable)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(executable)!
                };
                retry.ArgumentList.Add("0");
                retry.ArgumentList.Add(archivePath);
                retry.ArgumentList.Add(installDirectory);
                retry.ArgumentList.Add(expectedHash);
                retry.ArgumentList.Add("--staged-updater");
                retry.ArgumentList.Add("--force-stop-retry");
                if (installerMode) retry.ArgumentList.Add("--installer");
                if (restartWithLan) retry.ArgumentList.Add("--lan");
                _ = Process.Start(retry)
                    ?? throw new InvalidOperationException("اجرای تلاش مجدد نصب‌کننده ناموفق بود.");
                return 0;
            }
            catch (Exception retryError)
            {
                PersianFormMessageBox.Show(
                    "توقف اجباری یا اجرای تلاش مجدد ناموفق بود.\n\n" + retryError.Message +
                    "\n\nنسخه فعلی تا حد امکان بازگردانی شده است.",
                    "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    PersianFormMessageBox.Show(
        "به‌روزرسانی انجام نشد.\n\nعلت: " + ex.Message +
        "\n\nنسخه فعلی تا حد امکان بازگردانی شده است. گزارش فنی: " + logPath,
        "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
    return 1;
}

static void LaunchStagedUpdater(string[] arguments)
{
    var currentUpdater = Environment.ProcessPath
        ?? throw new InvalidOperationException("مسیر ابزار به‌روزرسانی مشخص نیست.");
    var stagingRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Updater",
        Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(stagingRoot);
    var stagedUpdater = Path.Combine(stagingRoot, "AryaUpdater.exe");
    File.Copy(currentUpdater, stagedUpdater, overwrite: false);

    var stagedStart = new ProcessStartInfo(stagedUpdater)
    {
        UseShellExecute = true,
        WorkingDirectory = stagingRoot
    };
    foreach (var argument in arguments) stagedStart.ArgumentList.Add(argument);
    stagedStart.ArgumentList.Add("--staged-updater");
    _ = Process.Start(stagedStart)
        ?? throw new InvalidOperationException("نسخه مستقل ابزار به‌روزرسانی اجرا نشد.");
}

void BackupBeforeChange(string relative, string destination)
{
    if (touchedFiles.Contains(relative, StringComparer.OrdinalIgnoreCase)) return;
    if (File.Exists(destination))
    {
        var backup = SafeCombine(backupDirectory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.Copy(destination, backup, overwrite: true);
    }
    touchedFiles.Add(relative);
}

static async Task<bool> PrepareAndShutdownAryaAsync(string installDirectory, int parentPid)
{
    UpdaterDiagnostics.Record("updater.shutdown.prepare.started");
    var appProcesses = GetAryaProcesses(installDirectory, parentPid);
    var hasAppProcesses = appProcesses.Count > 0;
    foreach (var process in appProcesses) process.Dispose();
    if (!hasAppProcesses)
    {
        UpdaterDiagnostics.Record("updater.shutdown.no_processes");
        return true;
    }

    var ready = false;
    var requestSent = false;
    string? failureReason = null;
    using (var pipe = new NamedPipeClientStream(".", "Arya.Update.Prepare", PipeDirection.InOut, PipeOptions.Asynchronous))
    {
        try
        {
            using (var connectTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                await pipe.ConnectAsync(connectTimeout.Token);

            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync("PREPARE");
            requestSent = true;

            // The full one-minute response window starts only after PREPARE is sent.
            using var readyTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            var response = await reader.ReadLineAsync(readyTimeout.Token);
            if (string.Equals(response, "READY", StringComparison.Ordinal))
            {
                ready = true;
                UpdaterDiagnostics.Record("updater.shutdown.ready");
                await writer.WriteLineAsync("CLOSE");
            }
            else
            {
                failureReason = response?.StartsWith("REJECT:", StringComparison.Ordinal) == true
                    ? response.Substring("REJECT:".Length).Trim()
                    : "آریا در مهلت مقرر آمادگی خود را تأیید نکرد.";
            }
        }
        catch (OperationCanceledException)
        {
            failureReason = requestSent
                ? "پس از ارسال درخواست، آریا تا یک دقیقه پاسخ آمادگی برای نصب را ارسال نکرد."
                : "نصب‌کننده نتوانست به سرویس ارتباط داخلی آریا متصل شود.";
        }
        catch (TimeoutException)
        {
            failureReason = "پس از ارسال درخواست، آریا تا یک دقیقه پاسخ آمادگی برای نصب را ارسال نکرد.";
        }
        catch (IOException ex)
        {
            failureReason = "ارتباط با آریا برای دریافت تأیید آمادگی برقرار نشد: " + ex.Message;
        }
    }

    if (!ready)
    {
        UpdaterDiagnostics.Record("updater.shutdown.not_ready", new { requestSent, reasonCategory = failureReason?.Contains("یک دقیقه", StringComparison.Ordinal) == true ? "timeout" : "communication_or_rejection" }, "warning");
        var force = PersianFormMessageBox.Show(
            (failureReason ?? "آریا آمادگی خود را تأیید نکرد.") +
            "\n\nبرای جلوگیری از ازدست‌رفتن اطلاعات، اگر از وضعیت ذخیره اطلاعات مطمئن نیستید، لغو را انتخاب کنید.",
            "آماده‌سازی آریا برای به‌روزرسانی", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            "فورس استاپ و ادامه نصب", "لغو");
        if (force != DialogResult.Yes) return false;
        await ForceStopAryaProcessesAsync(installDirectory, parentPid);
        UpdaterDiagnostics.Record("updater.shutdown.force_stopped", new { stage = "not_ready" }, "warning");
        return true;
    }

    if (await WaitForAryaExitAsync(installDirectory, parentPid, TimeSpan.FromSeconds(30)))
    {
        UpdaterDiagnostics.Record("updater.shutdown.completed");
        return true;
    }

    var forceAfterReady = PersianFormMessageBox.Show(
        "آریا آمادگی خود را اعلام کرد، اما در مهلت مقرر به‌طور کامل بسته نشد. اگر نصب را ادامه دهید، فرایندهای باقی‌مانده آریا به‌صورت اجباری بسته می‌شوند.",
        "بسته‌شدن آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
        "فورس استاپ و ادامه نصب", "لغو");
    if (forceAfterReady != DialogResult.Yes) return false;

    await ForceStopAryaProcessesAsync(installDirectory, parentPid);
    UpdaterDiagnostics.Record("updater.shutdown.force_stopped", new { stage = "exit_timeout" }, "warning");
    return true;
}

static async Task<bool> WaitForAryaExitAsync(string installDirectory, int parentPid, TimeSpan timeout)
{
    var deadline = DateTime.UtcNow + timeout;
    while (DateTime.UtcNow < deadline)
    {
        if (!HasAryaProcesses(installDirectory, parentPid)) return true;
        await Task.Delay(250);
    }
    return !HasAryaProcesses(installDirectory, parentPid);
}

static bool HasAryaProcesses(string installDirectory, int parentPid)
{
    var processes = GetAryaProcesses(installDirectory, parentPid);
    var hasProcesses = processes.Count > 0;
    foreach (var process in processes) process.Dispose();
    return hasProcesses;
}

static async Task ForceStopAryaProcessesAsync(string installDirectory, int parentPid)
{
    foreach (var process in GetAryaProcesses(installDirectory, parentPid))
    {
        using (process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new InvalidOperationException("توقف اجباری یکی از فرایندهای آریا ناموفق بود: " + ex.Message);
            }
        }
    }

    if (!await WaitForAryaExitAsync(installDirectory, parentPid, TimeSpan.FromSeconds(20)))
        throw new TimeoutException("با وجود درخواست توقف اجباری، همه فرایندهای آریا بسته نشدند؛ نصب برای جلوگیری از خرابی فایل‌ها متوقف شد.");
}

static List<Process> GetAryaProcesses(string installDirectory, int parentPid)
{
    var root = Path.GetFullPath(installDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    var mainExecutable = Path.Combine(installDirectory, "AryaContractorManagement.exe");
    var results = new Dictionary<int, Process>();

    foreach (var name in new[] { "AryaContractorManagement", "IRP.Api" })
    {
        foreach (var process in Process.GetProcessesByName(name))
        {
            try
            {
                var executable = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(executable))
                {
                    var processId = process.Id;
                    var processName = process.ProcessName;
                    process.Dispose();
                    throw new InvalidOperationException(
                        "مسیر اجرایی فرایند " + processName + " (شناسه " + processId +
                        ") قابل شناسایی نیست؛ نصب‌کننده نمی‌تواند با اطمینان تشخیص دهد که این فرایند متعلق به آریا است.");
                }
                var fullPath = Path.GetFullPath(executable);
                if (fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(fullPath, mainExecutable, StringComparison.OrdinalIgnoreCase))
                    results[process.Id] = process;
                else
                    process.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                var processId = process.Id;
                var processName = process.ProcessName;
                process.Dispose();
                throw new InvalidOperationException(
                    "نصب‌کننده اجازه بررسی مالکیت فرایند " + processName + " (شناسه " + processId +
                    ") را ندارد؛ برای جلوگیری از بستن برنامه‌های دیگر، نصب متوقف شد.", ex);
            }
            catch (InvalidOperationException ex)
            {
                var processId = process.Id;
                var processName = process.ProcessName;
                process.Dispose();
                throw new InvalidOperationException(
                    "وضعیت فرایند " + processName + " (شناسه " + processId + ") قابل بررسی نیست.", ex);
            }
        }
    }

    if (parentPid > 0 && !results.ContainsKey(parentPid))
    {
        try
        {
            var parent = Process.GetProcessById(parentPid);
            var executable = parent.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(executable) &&
                string.Equals(Path.GetFullPath(executable), mainExecutable, StringComparison.OrdinalIgnoreCase))
                results[parent.Id] = parent;
            else
                parent.Dispose();
        }
        catch (ArgumentException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    return results.Values.ToList();
}

static bool IsAdministrator()
{
    using var identity = WindowsIdentity.GetCurrent();
    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
}

static bool CanWriteToDirectory(string directory)
{
    try
    {
        if (!Directory.Exists(directory)) return false;
        var probe = Path.Combine(directory, ".arya-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
        using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        File.Delete(probe);
        return true;
    }
    catch (UnauthorizedAccessException) { return false; }
    catch (IOException) { return false; }
}

static string SafeRelativePath(string value) => UpdaterPackageRules.SafeRelativePath(value);

static string SafeCombine(string root, string relative) => UpdaterPackageRules.SafeCombine(root, relative);

sealed class DeltaManifest
{
    public string Version { get; set; } = "";
    public string BaseVersion { get; set; } = "";
    public List<DeltaFile> Files { get; set; } = [];
    public List<string> Deleted { get; set; } = [];
}

sealed class DeltaFile
{
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
}


internal static class UpdaterDiagnostics
{
    private const string Endpoint = "https://arya-diagnostics.onrender.com/v1/diagnostics/ingest";
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Diagnostics");
    private static readonly string Spool = Path.Combine(Root, "updater-outbox.jsonl");
    private static readonly string Session = Guid.NewGuid().ToString("N");
    private static readonly string Version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly object Gate = new();
    private static bool _enabled = true;
    private static int _sending;
    public static bool CloudEnabled => _enabled;

    public static void Start(string[] args)
    {
        try
        {
            Directory.CreateDirectory(Root);
            var consent = Path.Combine(Root, "cloud-consent.json");
            if (File.Exists(consent))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(consent));
                if (doc.RootElement.TryGetProperty("enabled", out var enabled))
                    _enabled = enabled.GetBoolean();
            }
            Record("updater.session.started", new { version = Version, architecture = Environment.Is64BitProcess ? "x64" : "x86" });
            _ = FlushAsync();
        }
        catch { }
    }

    public static void Record(string name, object? details = null, string level = "info")
    {
        try
        {
            using var detailDocument = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(details));
            var item = new Event(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow, Session, Version,
                name, level, detailDocument.RootElement.Clone());
            var line = System.Text.Json.JsonSerializer.Serialize(item, Json);
            lock (Gate)
            {
                Directory.CreateDirectory(Root);
                if (File.Exists(Spool) && new FileInfo(Spool).Length > 5 * 1024 * 1024)
                {
                    var keep = File.ReadLines(Spool).TakeLast(2000).ToArray();
                    File.WriteAllLines(Spool, keep, new UTF8Encoding(false));
                }
                File.AppendAllText(Spool, line + Environment.NewLine, new UTF8Encoding(false));
            }
            if (_enabled) _ = FlushAsync();
        }
        catch { }
    }

    public static void RecordException(string name, Exception ex, object? context = null)
    {
        Record(name, new
        {
            errorType = ex.GetType().FullName,
            errorMessage = SafeMessage(ex.Message),
            context
        }, "error");
    }

    private static string SafeMessage(string value)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(value ?? "", @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", "[redacted]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(password|token|secret|authorization|cookie|api[_-]?key)\s*[:=]\s*[^\s,;]+", "$1=[redacted]");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)\b[A-Z]:\\(?:[^\\\r\n]+\\)*[^\\\r\n]*", "[path]");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\\\\[^\\\r\n]+", "[network-path]");
        return text.Length > 700 ? text[..700] : text;
    }

    private static async Task FlushAsync()
    {
        if (!_enabled || Interlocked.Exchange(ref _sending, 1) != 0) return;
        try
        {
            string[] lines;
            lock (Gate)
            {
                if (!File.Exists(Spool)) return;
                lines = File.ReadLines(Spool).Where(x => !string.IsNullOrWhiteSpace(x)).Take(50).ToArray();
            }
            if (lines.Length == 0) return;
            var events = new List<Event>();
            foreach (var line in lines)
            {
                try { var item = System.Text.Json.JsonSerializer.Deserialize<Event>(line, Json); if (item is not null) events.Add(item); }
                catch { }
            }
            if (events.Count == 0) return;
            using var response = await Http.PostAsJsonAsync(Endpoint, new Batch(Session, Version, events), Json);
            if (!response.IsSuccessStatusCode) return;
            lock (Gate)
            {
                if (!File.Exists(Spool)) return;
                File.WriteAllLines(Spool, File.ReadLines(Spool).Skip(lines.Length), new UTF8Encoding(false));
            }
        }
        catch { }
        finally { Volatile.Write(ref _sending, 0); }
    }

    private sealed record Batch(string SessionId, string Version, IReadOnlyList<Event> Events);
    private sealed record Event(string EventId, DateTimeOffset AtUtc, string SessionId, string Version,
        string EventName, string Level, JsonElement? Details);
}
