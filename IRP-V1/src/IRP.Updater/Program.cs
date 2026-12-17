using System.Diagnostics;
using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Windows.Forms;

if (args.Length < 4)
{
    using var archivePicker = new OpenFileDialog
    {
        Title = "انتخاب فایل به‌روزرسانی آریا",
        Filter = "نصب‌کننده آریا (*.exe)|*.exe|بسته به‌روزرسانی قدیمی (*.zip)|*.zip|همه فایل‌ها (*.*)|*.*",
        CheckFileExists = true,
        Multiselect = false
    };
    if (archivePicker.ShowDialog() != DialogResult.OK) return 0;

    using var folderPicker = new FolderBrowserDialog
    {
        Description = "پوشه‌ای را انتخاب کنید که فایل AryaContractorManagement.exe در آن قرار دارد.",
        UseDescriptionForTitle = true,
        ShowNewFolderButton = false
    };
    if (folderPicker.ShowDialog() != DialogResult.OK) return 0;

    var selectedInstallDirectory = Path.GetFullPath(folderPicker.SelectedPath);
    if (!File.Exists(Path.Combine(selectedInstallDirectory, "AryaContractorManagement.exe")) ||
        !File.Exists(Path.Combine(selectedInstallDirectory, "LocalServer", "IRP.Api.exe")))
    {
        PersianFormMessageBox.Show("پوشه انتخاب‌شده، پوشه نصب معتبر آریا نیست.", "به‌روزرسانی آریا",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
        return 2;
    }

    var selectedArchive = Path.GetFullPath(archivePicker.FileName);
    var selectedInstallerMode = string.Equals(Path.GetExtension(selectedArchive), ".exe", StringComparison.OrdinalIgnoreCase);
    string selectedHash;
    await using (var selectedStream = File.OpenRead(selectedArchive))
        selectedHash = Convert.ToHexString(await SHA256.HashDataAsync(selectedStream));

    var running = Process.GetProcessesByName("AryaContractorManagement");
    if (running.Length > 0)
    {
        var choice = PersianFormMessageBox.Show(
            "برای نصب مستقل به‌روزرسانی، آریا باید بسته شود. پس از تأیید، ابزار منتظر بسته‌شدن برنامه می‌ماند. ادامه می‌دهید؟",
            "به‌روزرسانی آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (choice != DialogResult.Yes) return 0;
    }

    var self = Environment.ProcessPath
        ?? throw new InvalidOperationException("مسیر ابزار به‌روزرسانی مشخص نیست.");
    var relaunch = new ProcessStartInfo(self)
    {
        UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(self)!
    };
    relaunch.ArgumentList.Add("0");
    relaunch.ArgumentList.Add(selectedArchive);
    relaunch.ArgumentList.Add(selectedInstallDirectory);
    relaunch.ArgumentList.Add(selectedHash);
    if (selectedInstallerMode) relaunch.ArgumentList.Add("--installer");
    Process.Start(relaunch);
    return 0;
}

// Never run the updater from the installation directory: the installer must be able
// to replace AryaUpdater.exe while this process is applying the update.
if (!args.Contains("--staged-updater", StringComparer.OrdinalIgnoreCase))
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
    foreach (var argument in args) stagedStart.ArgumentList.Add(argument);
    stagedStart.ArgumentList.Add("--staged-updater");
    _ = Process.Start(stagedStart)
        ?? throw new InvalidOperationException("نسخه مستقل ابزار به‌روزرسانی اجرا نشد.");
    return 0;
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
var restartWithLan = args.Contains("--lan", StringComparer.OrdinalIgnoreCase);
var silent = args.Contains("--silent", StringComparer.OrdinalIgnoreCase);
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
            Process.Start(elevated);
            return 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            PersianFormMessageBox.Show("برای نصب به‌روزرسانی در پوشه محافظت‌شده ویندوز، تأیید دسترسی مدیر لازم است. به‌روزرسانی نصب نشد.",
                "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 3;
        }
    }

    Directory.CreateDirectory(workRoot);

    if (parentPid > 0)
    {
        try
        {
            using var parent = Process.GetProcessById(parentPid);
            parent.WaitForExit();
        }
        catch (ArgumentException) { }
    }
    else
    {
        foreach (var app in Process.GetProcessesByName("AryaContractorManagement"))
        {
            try { await app.WaitForExitAsync(); }
            finally { app.Dispose(); }
        }
    }

    await using (var stream = File.OpenRead(archivePath))
    {
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("صحت فایل به‌روزرسانی تأیید نشد؛ نصب انجام نشد.");
    }

    if (installerMode)
    {
        if (!string.Equals(Path.GetExtension(archivePath), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("فایل انتخاب‌شده نصب‌کننده معتبر ویندوز نیست.");

        var setup = new ProcessStartInfo(archivePath)
        {
            WorkingDirectory = Path.GetDirectoryName(archivePath)!,
            UseShellExecute = true
        };
        setup.ArgumentList.Add("/SILENT");
        setup.ArgumentList.Add("/SUPPRESSMSGBOXES");
        setup.ArgumentList.Add("/NORESTART");
        setup.ArgumentList.Add("/CLOSEAPPLICATIONS");
        _ = Process.Start(setup) ?? throw new InvalidOperationException("نصب‌کننده ویندوز اجرا نشد.");
        return 0;
    }

    Directory.CreateDirectory(stageDirectory);
    Directory.CreateDirectory(backupDirectory);

    using var package = ZipFile.OpenRead(archivePath);
    var deltaEntry = package.GetEntry("arya-delta.json");
    List<string> filesToInstall;
    List<string> filesToDelete;

    if (deltaEntry is not null)
    {
        await using var metadataStream = deltaEntry.Open();
        var delta = await JsonSerializer.DeserializeAsync<DeltaManifest>(metadataStream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("فهرست تغییرات بسته معتبر نیست.");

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
    Process.Start(start);

    try { File.Delete(archivePath); } catch { }
    try { Directory.Delete(stageDirectory, recursive: true); } catch { }
    try { Directory.Delete(backupDirectory, recursive: true); } catch { }
    return 0;
}
catch (Exception ex)
{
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
        catch { }
    }

    try { Directory.Delete(stageDirectory, recursive: true); } catch { }
    if (silent)
    {
        try
        {
            var logPath = Path.Combine(workRoot, "update-error-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + ".log");
            Directory.CreateDirectory(workRoot);
            File.WriteAllText(logPath, ex.ToString());
        }
        catch { }
    }
    else
    {
        PersianFormMessageBox.Show("به‌روزرسانی نصب نشد و فایل‌های قبلی تا حد امکان بازگردانی شدند.\n\n" + ex.Message,
            "به‌روزرسانی آریا", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
    return 1;
}

void BackupBeforeChange(string relative, string destination)
{
    if (touchedFiles.Contains(relative, StringComparer.OrdinalIgnoreCase)) return;
    touchedFiles.Add(relative);
    if (!File.Exists(destination)) return;
    var backup = SafeCombine(backupDirectory, relative);
    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
    File.Copy(destination, backup, overwrite: true);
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

static string SafeRelativePath(string value)
{
    if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("مسیر فایل در بسته خالی است.");
    var normalized = value.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
    if (Path.IsPathRooted(normalized) || normalized.Split(Path.DirectorySeparatorChar).Any(x => x == ".." || x == ".") ||
        normalized.Contains(':'))
        throw new InvalidDataException("مسیر نامعتبر در بسته به‌روزرسانی وجود دارد.");
    return normalized;
}

static string SafeCombine(string root, string relative)
{
    var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
    if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("مسیر فایل از پوشه مقصد خارج می‌شود.");
    return full;
}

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
