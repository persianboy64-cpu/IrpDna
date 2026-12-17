using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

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

    private static readonly string ConsentPath = Path.Combine(Root, "cloud-consent.json");
    private static bool _cloudEnabled;

    public static string DirectoryPath => Root;
    public static bool CloudEnabled => _cloudEnabled;

    public static bool RequestCloudConsent()
    {
        try
        {
            if (File.Exists(ConsentPath))
            {
                using var saved = JsonDocument.Parse(File.ReadAllText(ConsentPath));
                if (saved.RootElement.TryGetProperty("enabled", out var enabled))
                    return enabled.GetBoolean();
            }
        }
        catch { }

        var choice = FormMessageBox.Show(
            "برای بهبود پایداری آریا، گزارش فنی نشست شامل زمان ورود و خروج، صفحه‌های بازشده، نوع عملیات ثبت/ویرایش/حذف، مسیر درخواست‌های سرور، مدت پاسخ و خطاهای فنی می‌تواند از طریق HTTPS به سرور پشتیبانی ارسال شود.\n\nمقادیر فرم‌ها، فایل‌های Excel، نام اشخاص، رمزها، توکن‌ها و محتوای رکوردهای کاری ارسال نمی‌شوند. گزارش محلی در رایانه باقی می‌ماند.\n\nآیا با ارسال این اطلاعات فنی موافق هستید؟",
            "حریم خصوصی و گزارش خطایابی آریا", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        var consent = choice == DialogResult.Yes;
        SaveCloudConsent(consent);
        return consent;
    }

    public static void SaveCloudConsent(bool enabled)
    {
        _cloudEnabled = enabled;
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(ConsentPath, JsonSerializer.Serialize(new { enabled, updatedAtUtc = DateTimeOffset.UtcNow }),
                new UTF8Encoding(false));
        }
        catch { }
        DiagnosticCloudUploader.SetEnabled(enabled);
        Record("diagnostics.consent.changed", new { enabled });
    }

    public static void Start(bool cloudEnabled)
    {
        Directory.CreateDirectory(Root);
        _cloudEnabled = cloudEnabled;
        DiagnosticCloudUploader.Start(SessionId, Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown", cloudEnabled);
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

    public static async Task StopAsync()
    {
        Record("application.stop", new { uptimeSeconds = (long)Uptime.Elapsed.TotalSeconds });
        await DiagnosticCloudUploader.StopAsync();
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
            DiagnosticCloudUploader.Enqueue(name, level, details);
        }
        catch { /* Diagnostics must never crash the application. */ }
    }

    public static void Exception(string area, Exception exception, string level = "error") =>
        Record("exception", new
        {
            area,
            type = exception.GetType().FullName,
            message = DiagnosticCloudUploader.SanitizeText(exception.Message, 800),
            stackTrace = exception.StackTrace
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

internal static class DiagnosticCloudUploader
{
    private const string Endpoint = "https://irp-v1-preview.onrender.com/diagnostics/ingest";
    private const int QueueLimit = 2000;
    private static readonly ConcurrentQueue<CloudDiagnosticEvent> Queue = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static System.Threading.Timer? _timer;
    private static string _sessionId = "";
    private static string _version = "";
    private static int _sending;
    private static volatile bool _enabled;

    public static void Start(string sessionId, string version, bool enabled)
    {
        _sessionId = sessionId;
        _version = version;
        SetEnabled(enabled);
    }

    public static void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (enabled)
            _timer ??= new System.Threading.Timer(async _ => await FlushAsync(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20));
        else
        {
            _timer?.Dispose();
            _timer = null;
            while (Queue.TryDequeue(out _)) { }
        }
    }

    public static async Task StopAsync()
    {
        _timer?.Dispose();
        _timer = null;
        if (_enabled)
        {
            for (var attempt = 0; attempt < 3 && !Queue.IsEmpty; attempt++)
                await FlushAsync();
        }
    }

    public static void Enqueue(string name, string level, object? details)
    {
        if (!_enabled) return;
        try
        {
            var safeDetails = Sanitize(details);
            while (Queue.Count >= QueueLimit) Queue.TryDequeue(out _);
            Queue.Enqueue(new CloudDiagnosticEvent(DateTimeOffset.UtcNow, name, level, safeDetails));
        }
        catch { }
    }

    private static async Task FlushAsync()
    {
        if (!_enabled || Interlocked.Exchange(ref _sending, 1) != 0) return;
        try
        {
            var batch = new List<CloudDiagnosticEvent>(50);
            while (batch.Count < 50 && Queue.TryDequeue(out var item)) batch.Add(item);
            if (batch.Count == 0) return;

            try
            {
                using var response = await Http.PostAsJsonAsync(Endpoint,
                    new CloudDiagnosticBatch(_sessionId, _version, batch), JsonOptions);
                if (!response.IsSuccessStatusCode)
                    foreach (var item in batch) Queue.Enqueue(item);
            }
            catch
            {
                foreach (var item in batch) Queue.Enqueue(item);
            }
        }
        catch { }
        finally { Volatile.Write(ref _sending, 0); }
    }

    internal static string SanitizeText(string? value, int maxLength = 1200)
    {
        var text = value ?? "";
        text = Regex.Replace(text, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", "[email]", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"(?i)(password|token|secret|authorization)\s*[:=]\s*[^\s,;]+", "$1=[redacted]");
        text = Regex.Replace(text, @"(?i)(C:\\Users\\)[^\\]+", "$1[user]");
        if (text.Length > maxLength) text = text[..maxLength];
        return text;
    }

    private static JsonElement? Sanitize(object? details)
    {
        if (details is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(details));
            return CleanElement(doc.RootElement);
        }
        catch { return null; }
    }

    private static JsonElement CleanElement(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteSafe(writer, element, null);
        using var result = JsonDocument.Parse(stream.ToArray());
        return result.RootElement.Clone();
    }

    private static void WriteSafe(Utf8JsonWriter writer, JsonElement value, string? propertyName)
    {
        if (propertyName is not null && Regex.IsMatch(propertyName,
            "(password|token|secret|authorization|cookie|email|phone|mobile|iban|account|national|address|form|value|inner|url|uri)", RegexOptions.IgnoreCase))
        {
            writer.WriteString(propertyName, "[redacted]");
            return;
        }

        if (propertyName is not null && value.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Number)
            writer.WritePropertyName(propertyName);

        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject())
                    WriteSafe(writer, property.Value, property.Name);
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray()) WriteSafe(writer, item, null);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                var text = SanitizeText(value.GetString(), 1200);
                if (propertyName is null) writer.WriteStringValue(text); else writer.WriteString(propertyName, text);
                break;
            case JsonValueKind.Number:
                value.WriteTo(writer);
                break;
            case JsonValueKind.True:
                if (propertyName is null) writer.WriteBooleanValue(true); else writer.WriteBoolean(propertyName, true);
                break;
            case JsonValueKind.False:
                if (propertyName is null) writer.WriteBooleanValue(false); else writer.WriteBoolean(propertyName, false);
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                if (propertyName is null) writer.WriteNullValue(); else writer.WriteNull(propertyName);
                break;
        }
    }

    private sealed record CloudDiagnosticBatch(string SessionId, string Version, IReadOnlyList<CloudDiagnosticEvent> Events);
    private sealed record CloudDiagnosticEvent(DateTimeOffset AtUtc, string EventName, string Level, JsonElement? Details);
}
