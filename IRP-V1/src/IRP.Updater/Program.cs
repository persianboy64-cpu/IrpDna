using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

if (args.Length < 3)
{
    MessageBoxFallback("پارامترهای به‌روزرسانی ناقص است.");
    return 2;
}

if (!int.TryParse(args[0], out var parentPid))
{
    MessageBoxFallback("شناسه برنامه اصلی معتبر نیست.");
    return 2;
}

var archivePath = Path.GetFullPath(args[1]);
var installDirectory = Path.GetFullPath(args[2]);
var restartWithLan = args.Length > 3 && args[3] == "--lan";
var parentDirectory = Directory.GetParent(installDirectory)?.FullName
    ?? throw new InvalidOperationException("مسیر نصب معتبر نیست.");
var workRoot = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "AryaContractorManagement", "Updates");
var stageDirectory = Path.Combine(parentDirectory, ".arya-update-" + Guid.NewGuid().ToString("N"));
var backupDirectory = Path.Combine(workRoot, "backup-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
var copiedFiles = new List<string>();
var backedUpFiles = new List<string>();

try
{
    Directory.CreateDirectory(workRoot);
    Directory.CreateDirectory(parentDirectory);

    try
    {
        using var parent = Process.GetProcessById(parentPid);
        if (!parent.WaitForExit(180000))
            throw new TimeoutException("برنامه آریا بسته نشد. نصب به‌روزرسانی متوقف شد.");
    }
    catch (ArgumentException) { }

    await using (var stream = File.OpenRead(archivePath))
    {
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        var expectedHash = Environment.GetEnvironmentVariable("ARYA_UPDATE_SHA256") ?? "";
        if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("صحت فایل به‌روزرسانی تأیید نشد؛ نصب انجام نشد.");
    }

    Directory.CreateDirectory(stageDirectory);
    ZipFile.ExtractToDirectory(archivePath, stageDirectory, overwriteFiles: true);
    var newExecutable = Path.Combine(stageDirectory, "AryaContractorManagement.exe");
    var newServer = Path.Combine(stageDirectory, "LocalServer", "IRP.Api.exe");
    if (!File.Exists(newExecutable) || !File.Exists(newServer))
        throw new InvalidDataException("ساختار بسته به‌روزرسانی معتبر نیست.");

    Directory.CreateDirectory(backupDirectory);
    foreach (var source in Directory.EnumerateFiles(stageDirectory, "*", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(stageDirectory, source);
        var destination = Path.Combine(installDirectory, relative);
        var backup = Path.Combine(backupDirectory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.Copy(destination, backup, overwrite: true);
            backedUpFiles.Add(relative);
        }
        File.Copy(source, destination, overwrite: true);
        copiedFiles.Add(relative);
    }

    var start = new ProcessStartInfo(Path.Combine(installDirectory, "AryaContractorManagement.exe"))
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
    foreach (var relative in copiedFiles.AsEnumerable().Reverse())
    {
        var destination = Path.Combine(installDirectory, relative);
        try
        {
            if (File.Exists(destination)) File.Delete(destination);
            var backup = Path.Combine(backupDirectory, relative);
            if (File.Exists(backup))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(backup, destination, overwrite: true);
            }
        }
        catch { }
    }

    try { Directory.Delete(stageDirectory, recursive: true); } catch { }
    MessageBoxFallback("به‌روزرسانی نصب نشد و فایل‌های قبلی تا حد امکان بازگردانی شدند.\n\n" + ex.Message);
    return 1;
}

static void MessageBoxFallback(string message)
{
    try
    {
        Process.Start(new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-Command", "Add-Type -AssemblyName PresentationFramework; [System.Windows.MessageBox]::Show(" + "'" + message.Replace("'", "''") + "'" + ", 'به‌روزرسانی آریا')" }
        });
    }
    catch { }
}
