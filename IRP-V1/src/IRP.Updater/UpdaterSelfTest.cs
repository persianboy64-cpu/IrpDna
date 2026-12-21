using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

internal static class UpdaterPackageRules
{
    public const string AppRegistryKey = @"Software\Arya\ContractorManagement";
    public const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    public static string BuildCacheFileName(bool isDelta, string version)
    {
        var safeVersion = string.Concat((version ?? "").Where(char.IsLetterOrDigit));
        if (safeVersion.Length == 0) throw new InvalidDataException("شماره نسخه برای نام فایل معتبر نیست.");
        return (isDelta ? "Arya-Delta-" : "Arya-Setup-") + safeVersion + (isDelta ? ".zip" : ".exe");
    }

    public static bool IsInstallerMode(bool isDelta, string path) =>
        string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

    public static bool IsSha256(string value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    // Compare the semantic release triplet and ignore the assembly revision
    // (for example 1.1.222.0 must match manifest base version 1.1.222).
    public static int CompareReleaseVersions(Version left, Version right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var leftRelease = new Version(left.Major, left.Minor, Math.Max(0, left.Build));
        var rightRelease = new Version(right.Major, right.Minor, Math.Max(0, right.Build));
        return leftRelease.CompareTo(rightRelease);
    }

    public static Version ReadInstalledVersion(string installDirectory, Action<Exception>? onUnexpectedError = null)
    {
        var managedAssembly = Path.Combine(installDirectory, "AryaContractorManagement.dll");
        if (File.Exists(managedAssembly))
        {
            try
            {
                var version = System.Reflection.AssemblyName.GetAssemblyName(managedAssembly).Version;
                if (version is not null) return version;
            }
            catch (BadImageFormatException) { }
            catch (Exception ex) { onUnexpectedError?.Invoke(ex); }
        }

        // .NET self-contained applications use a native apphost EXE. It is not a
        // managed PE assembly, so AssemblyName.GetAssemblyName(EXE) throws
        // BadImageFormatException. Prefer the managed DLL, then read the EXE's
        // Windows version resource as a fallback for older/single-file installs.
        var executable = Path.Combine(installDirectory, "AryaContractorManagement.exe");
        if (File.Exists(executable))
        {
            try
            {
                var version = System.Reflection.AssemblyName.GetAssemblyName(executable).Version;
                if (version is not null) return version;
            }
            catch (BadImageFormatException)
            {
                try
                {
                    var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(executable);
                    var text = info.ProductVersion;
                    if (string.IsNullOrWhiteSpace(text)) text = info.FileVersion;
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var candidate = text.Split('+', 2)[0].Trim();
                        if (Version.TryParse(candidate, out var fileVersion)) return fileVersion;
                    }
                }
                catch (Exception ex) { onUnexpectedError?.Invoke(ex); }
            }
            catch (Exception ex) { onUnexpectedError?.Invoke(ex); }
        }

        return new Version(0, 0, 0, 0);
    }

    public static string SafeRelativePath(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("مسیر فایل در بسته خالی است.");
        var normalized = value.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized) ||
            normalized.Split(Path.DirectorySeparatorChar).Any(x => x == ".." || x == ".") ||
            normalized.Contains(':'))
            throw new InvalidDataException("مسیر نامعتبر در بسته به‌روزرسانی وجود دارد.");
        return normalized;
    }

    public static string SafeCombine(string root, string relative)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("مسیر فایل از پوشه مقصد خارج می‌شود.");
        return full;
    }
}

internal static class UpdaterSelfTest
{
    public static int Run()
    {
        var results = new List<(string Name, bool Passed, string? Detail)>();
        void Check(string name, bool passed, string? detail = null)
        {
            results.Add((name, passed, detail));
            Console.WriteLine((passed ? "PASS: " : "FAIL: ") + name + (detail is null ? "" : " — " + detail));
        }
        void MustThrow<T>(string name, Action action) where T : Exception
        {
            try { action(); Check(name, false, "استثنای مورد انتظار رخ نداد."); }
            catch (T) { Check(name, true); }
            catch (Exception ex) { Check(name, false, ex.GetType().Name + ": " + ex.Message); }
        }

        try
        {
            Check("delta package uses ZIP extension",
                UpdaterPackageRules.BuildCacheFileName(true, "1.2.3") == "Arya-Delta-123.zip");
            Check("full installer uses EXE extension",
                UpdaterPackageRules.BuildCacheFileName(false, "1.2.3") == "Arya-Setup-123.exe");
            Check("three-part manifest version matches four-part assembly version",
                Version.TryParse("1.1.222", out var manifestVersion) &&
                Version.TryParse("1.1.222.0", out var assemblyVersion) &&
                UpdaterPackageRules.CompareReleaseVersions(manifestVersion, assemblyVersion) == 0);
            Check("different release build does not match delta base",
                Version.TryParse("1.1.221", out var oldManifestVersion) &&
                Version.TryParse("1.1.222.0", out var newAssemblyVersion) &&
                UpdaterPackageRules.CompareReleaseVersions(oldManifestVersion, newAssemblyVersion) != 0);
            Check("newer manifest release compares newer than installed assembly",
                Version.TryParse("1.1.223", out var nextManifestVersion) &&
                Version.TryParse("1.1.222.0", out var installedAssemblyVersion) &&
                UpdaterPackageRules.CompareReleaseVersions(nextManifestVersion, installedAssemblyVersion) > 0);
            Check("delta is not treated as installer",
                !UpdaterPackageRules.IsInstallerMode(true, "Arya-Delta-123.zip"));
            Check("universal delta EXE is treated as installer",
                UpdaterPackageRules.IsInstallerMode(true, "Arya-Delta-Windows-x64-v1.2.3.exe"));
            Check("full EXE is treated as installer",
                UpdaterPackageRules.IsInstallerMode(false, "Arya-Setup-123.exe"));
            Check("valid relative path accepted",
                UpdaterPackageRules.SafeRelativePath("LocalServer/IRP.Api.exe") ==
                Path.Combine("LocalServer", "IRP.Api.exe"));
            MustThrow<InvalidDataException>("parent traversal rejected",
                () => UpdaterPackageRules.SafeRelativePath("../outside.txt"));
            MustThrow<InvalidDataException>("dot segment rejected",
                () => UpdaterPackageRules.SafeRelativePath("folder/./file.txt"));
            MustThrow<InvalidDataException>("drive path rejected",
                () => UpdaterPackageRules.SafeRelativePath("C:/Windows/file.txt"));

            var root = Path.Combine(Path.GetTempPath(), "AryaUpdaterSelfTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var inside = UpdaterPackageRules.SafeCombine(root, Path.Combine("sub", "file.txt"));
                Check("safe combine stays inside root", inside.StartsWith(
                    Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase));
                MustThrow<InvalidDataException>("safe combine rejects escape",
                    () => UpdaterPackageRules.SafeCombine(root, ".." + Path.DirectorySeparatorChar + "outside.txt"));
            }
            finally { try { Directory.Delete(root, true); } catch { } }

            Check("SHA-256 accepts 64 hexadecimal characters",
                UpdaterPackageRules.IsSha256(new string('a', 64)));
            Check("SHA-256 rejects malformed value",
                !UpdaterPackageRules.IsSha256("not-a-hash"));

            var versionTestRoot = Path.Combine(Path.GetTempPath(), "AryaVersionSelfTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(versionTestRoot);
            try
            {
                File.WriteAllText(Path.Combine(versionTestRoot, "AryaContractorManagement.exe"), "native apphost placeholder");
                var reportedErrors = 0;
                var detected = UpdaterPackageRules.ReadInstalledVersion(versionTestRoot, _ => reportedErrors++);
                Check("native apphost without managed metadata does not throw",
                    detected == new Version(0, 0, 0, 0) && reportedErrors == 0);
                File.WriteAllText(Path.Combine(versionTestRoot, "AryaContractorManagement.dll"), "not a managed assembly");
                detected = UpdaterPackageRules.ReadInstalledVersion(versionTestRoot, _ => reportedErrors++);
                Check("invalid managed DLL falls back safely to apphost version resource",
                    detected == new Version(0, 0, 0, 0));
            }
            finally { try { Directory.Delete(versionTestRoot, true); } catch { } }
            Check("application registry key is non-empty",
                !string.IsNullOrWhiteSpace(UpdaterPackageRules.AppRegistryKey));
            Check("application registry key has path separators",
                UpdaterPackageRules.AppRegistryKey.IndexOf('\\') >= 0);
            Check("uninstall registry key is non-empty",
                !string.IsNullOrWhiteSpace(UpdaterPackageRules.UninstallRegistryKey));
            Check("uninstall registry key has path separators",
                UpdaterPackageRules.UninstallRegistryKey.IndexOf('\\') >= 0);
            Check("application registry key has no duplicate separators",
                !UpdaterPackageRules.AppRegistryKey.Contains(new string('\\', 2), StringComparison.Ordinal));
        }
        catch (Exception ex)
        {
            Check("self-test execution completed", false, ex.ToString());
        }

        var failures = results.Where(x => !x.Passed).ToList();
        var report = new StringBuilder();
        report.AppendLine("Arya Updater self-test");
        report.AppendLine("Checks: " + results.Count);
        report.AppendLine("Failures: " + failures.Count);
        foreach (var result in results)
            report.AppendLine((result.Passed ? "PASS: " : "FAIL: ") + result.Name +
                (result.Detail is null ? "" : " — " + result.Detail));

        var reportPath = Path.Combine(AppContext.BaseDirectory, "updater-self-test.txt");
        try { File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false)); }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Could not write self-test report: " + ex);
            return 2;
        }
        Console.WriteLine("Self-test report: " + reportPath);
        return failures.Count == 0 ? 0 : 1;
    }
}
