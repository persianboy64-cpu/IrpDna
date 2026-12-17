using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace AryaContractorManagement;

internal static class DiagnosticService
{
    private static readonly object Gate = new();
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Diagnostics");
    private static readonly string SessionId = Guid.NewGuid().ToString("N");
    private static readonly Stopwatch Uptime = Stopwatch.StartNew();
    private static string CurrentLog => Path.Combine(Root, "arya-" + DateTime.UtcNow.ToString("yyyyMMdd") + ".jsonl");

    public static string DirectoryPath => Root;

    public static void Start()
    {
        Directory.CreateDirectory(Root);
        Record("application.start", new
        {
            sessionId = SessionId,
            version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(),
            processId = Environment.ProcessId,
            os = Environment.OSVersion.VersionString,
            framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            culture = System.Globalization.CultureInfo.CurrentCulture.Name
        });
        CleanupOldLogs();
    }

    public static void Record(string name, object? details = null, string level = "info")
    {
        try
        {
            Directory.CreateDirectory(Root);
            var entry = JsonSerializer.Serialize(new
            {
                atUtc = DateTimeOffset.UtcNow,
                sessionId = SessionId,
                elapsedMs = Uptime.ElapsedMilliseconds,
                level,
                eventName = name,
                details
            });
            lock (Gate)
            {
                var path = CurrentLog;
                if (File.Exists(path) && new FileInfo(path).Length > 10 * 1024 * 1024)
                    path = Path.Combine(Root, "arya-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".jsonl");
                File.AppendAllText(path, entry + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch { /* Diagnostics must never crash the application. */ }
    }

    public static void Exception(string area, Exception exception, string level = "error") =>
        Record("exception", new
        {
            area,
            type = exception.GetType().FullName,
            exception.Message,
            exception.StackTrace,
            inner = exception.InnerException?.ToString()
        }, level);

    public static object GetSummary()
    {
        try
        {
            var files = Directory.Exists(Root) ? Directory.GetFiles(Root, "*.jsonl") : [];
            long bytes = files.Sum(x => new FileInfo(x).Length);
            var last = files.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            var recent = last is null ? 0 : File.ReadLines(last).TakeLast(2000).Count();
            return new { directory = Root, sessionId = SessionId, uptimeSeconds = (long)Uptime.Elapsed.TotalSeconds, logFiles = files.Length, bytes, recentEvents = recent };
        }
        catch (Exception ex) { return new { directory = Root, sessionId = SessionId, error = ex.Message }; }
    }

    public static string CreateBundle()
    {
        Directory.CreateDirectory(Root);
        var target = Path.Combine(Root, "Arya-Diagnostics-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".zip");
        using var archive = ZipFile.Open(target, ZipArchiveMode.Create);
        foreach (var file in Directory.GetFiles(Root, "*.jsonl"))
            archive.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Optimal);
        var summary = JsonSerializer.Serialize(GetSummary(), new JsonSerializerOptions { WriteIndented = true });
        using var writer = new StreamWriter(archive.CreateEntry("summary.json").Open(), new UTF8Encoding(false));
        writer.Write(summary);
        return target;
    }

    private static void CleanupOldLogs()
    {
        try
        {
            foreach (var file in Directory.GetFiles(Root, "*.jsonl")
                .OrderByDescending(File.GetLastWriteTimeUtc).Skip(14))
                File.Delete(file);
        }
        catch { }
    }
}
