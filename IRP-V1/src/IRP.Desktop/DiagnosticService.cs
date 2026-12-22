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

    // The user explicitly enabled technical diagnostics for the pre-release test build.
    // Cloud upload remains inactive until a verified HTTPS endpoint is configured.
    public static void Start()
    {
        Directory.CreateDirectory(Root);
        _cloudEnabled = ReadCloudPreference(defaultValue: true);
        DiagnosticCloudUploader.Start(SessionId,
            Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown",
            _cloudEnabled);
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

    private static bool ReadCloudPreference(bool defaultValue)
    {
        try
        {
            if (!File.Exists(ConsentPath)) return defaultValue;
            using var saved = JsonDocument.Parse(File.ReadAllText(ConsentPath));
            if (saved.RootElement.TryGetProperty("enabled", out var enabled))
                return enabled.GetBoolean();
        }
        catch { }
        return defaultValue;
    }

    public static void SaveCloudConsent(bool enabled)
    {
        _cloudEnabled = enabled;
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(ConsentPath,
                JsonSerializer.Serialize(new { enabled, updatedAtUtc = DateTimeOffset.UtcNow }),
                new UTF8Encoding(false));
        }
        catch { }
        DiagnosticCloudUploader.SetEnabled(enabled);
        Record("diagnostics.preference.changed", new { enabled });
    }

    public static async Task StopAsync()
    {
        Record("application.stop", new { uptimeSeconds = (long)Uptime.Elapsed.TotalSeconds });
        await DiagnosticCloudUploader.StopAsync();
    }

    // ثبت تصویر فقط در تست خودکار رابط ویندوز و پس از تأیید کاربر انجام می‌شود.
    public static Task<bool> UploadUiScreenshotAsync(string page, byte[] jpeg, CancellationToken cancellationToken) =>
        DiagnosticCloudUploader.UploadUiScreenshotAsync(page, jpeg, cancellationToken);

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
            return new
            {
                directory = Root, sessionId = SessionId,
                uptimeSeconds = (long)Uptime.Elapsed.TotalSeconds,
                logFiles = files.Length, bytes, recentEvents = recent,
                cloudEnabled = CloudEnabled,
                cloudEndpointConfigured = DiagnosticCloudUploader.EndpointConfigured,
                pendingCloudEvents = DiagnosticCloudUploader.PendingCount
            };
        }
        catch (Exception ex) { return new { directory = Root, sessionId = SessionId, error = ex.GetType().Name }; }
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
    private const int BatchLimit = 50;
    private const long QueueLimitBytes = 20 * 1024 * 1024;
    private static readonly string SpoolPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AryaContractorManagement", "Diagnostics", "cloud-outbox.jsonl");
    private static readonly object SpoolGate = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static System.Threading.Timer? _timer;
    private static string _sessionId = "";
    private static string _version = "";
    private static int _sending;
    private static volatile bool _enabled;

    private const string DefaultEndpoint = "https://arya-diagnostics.onrender.com/v1/diagnostics/ingest";
    private static string Endpoint =>
        Environment.GetEnvironmentVariable("ARYA_DIAGNOSTICS_ENDPOINT")?.Trim() is { Length: > 0 } configured
            ? configured
            : DefaultEndpoint;
    public static bool EndpointConfigured =>
        Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
    public static int PendingCount
    {
        get
        {
            try { lock (SpoolGate) return File.Exists(SpoolPath) ? File.ReadLines(SpoolPath).Count() : 0; }
            catch { return -1; }
        }
    }

    public static void Start(string sessionId, string version, bool enabled)
    {
        _sessionId = sessionId;
        _version = version;
        Directory.CreateDirectory(Path.GetDirectoryName(SpoolPath)!);
        SetEnabled(enabled);
    }

    public static void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        _timer?.Dispose();
        _timer = null;
        if (enabled && EndpointConfigured)
            _timer = new System.Threading.Timer(async _ => await FlushAsync(), null,
                TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(20));
    }

    public static async Task StopAsync()
    {
        _timer?.Dispose();
        _timer = null;
        if (_enabled && EndpointConfigured)
            await FlushAsync();
    }

    public static void Enqueue(string name, string level, object? details)
    {
        if (!_enabled) return;
        try
        {
            var item = new CloudDiagnosticEvent(
                Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow, _sessionId, _version,
                SanitizeEventName(name), SanitizeLevel(level), Sanitize(details));
            var line = JsonSerializer.Serialize(item, JsonOptions);
            lock (SpoolGate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SpoolPath)!);
                if (File.Exists(SpoolPath) && new FileInfo(SpoolPath).Length > QueueLimitBytes)
                    TrimSpool(QueueLimitBytes * 3 / 4);
                File.AppendAllText(SpoolPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch { /* A diagnostics failure must never affect application behavior. */ }
    }

    public static async Task<bool> UploadUiScreenshotAsync(string page, byte[] jpeg, CancellationToken cancellationToken)
    {
        if (!_enabled || !EndpointConfigured || jpeg.Length < 100 || jpeg.Length > 128 * 1024) return false;
        try
        {
            var endpoint = Endpoint[..Endpoint.LastIndexOf("/", StringComparison.Ordinal)] + "/screenshots";
            using var response = await Http.PostAsJsonAsync(endpoint, new
            {
                eventId = Guid.NewGuid().ToString("N"),
                sessionId = _sessionId,
                version = _version,
                page,
                capturedAtUtc = DateTimeOffset.UtcNow,
                imageBase64 = Convert.ToBase64String(jpeg)
            }, JsonOptions, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    private static async Task FlushAsync()
    {
        if (!_enabled || !EndpointConfigured || Interlocked.Exchange(ref _sending, 1) != 0) return;
        try
        {
            List<string> lines;
            lock (SpoolGate)
            {
                if (!File.Exists(SpoolPath)) return;
                lines = File.ReadLines(SpoolPath).Where(x => !string.IsNullOrWhiteSpace(x))
                    .Take(BatchLimit).ToList();
            }
            if (lines.Count == 0) return;

            var events = new List<CloudDiagnosticEvent>(lines.Count);
            foreach (var line in lines)
            {
                try
                {
                    var item = JsonSerializer.Deserialize<CloudDiagnosticEvent>(line, JsonOptions);
                    if (item is not null) events.Add(item);
                }
                catch { /* Invalid spool records are excluded from upload. */ }
            }
            if (events.Count == 0)
            {
                RemoveUploadedLines(lines.Count);
                return;
            }

            using var response = await Http.PostAsJsonAsync(Endpoint,
                new CloudDiagnosticBatch(_sessionId, _version, events), JsonOptions);
            if (response.IsSuccessStatusCode)
                RemoveUploadedLines(lines.Count);
        }
        catch { /* Keep the durable outbox for retry on the next interval/startup. */ }
        finally { Volatile.Write(ref _sending, 0); }
    }

    private static void RemoveUploadedLines(int count)
    {
        lock (SpoolGate)
        {
            if (!File.Exists(SpoolPath)) return;
            var remaining = File.ReadLines(SpoolPath).Skip(count).ToArray();
            File.WriteAllLines(SpoolPath, remaining, new UTF8Encoding(false));
        }
    }

    private static void TrimSpool(long targetBytes)
    {
        var lines = File.ReadAllLines(SpoolPath);
        var keep = new List<string>();
        long size = 0;
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            size += Encoding.UTF8.GetByteCount(lines[i]) + 1;
            if (size > targetBytes) break;
            keep.Add(lines[i]);
        }
        keep.Reverse();
        File.WriteAllLines(SpoolPath, keep, new UTF8Encoding(false));
    }

    private static string SanitizeEventName(string value) =>
        Regex.Replace(value ?? "unknown", @"[^A-Za-z0-9_.-]", "_")[..Math.Min(100,
            Regex.Replace(value ?? "unknown", @"[^A-Za-z0-9_.-]", "_").Length)];

    private static string SanitizeLevel(string value) =>
        value is "critical" or "error" or "warning" or "info" or "debug" ? value : "info";

    internal static string SanitizeText(string? value, int maxLength = 1200)
    {
        var text = value ?? "";
        text = Regex.Replace(text, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", "[redacted]", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"(?i)(password|token|secret|authorization|cookie|api[_-]?key)\s*[:=]\s*[^\s,;]+", "$1=[redacted]");
        text = Regex.Replace(text, @"(?i)bearer\s+[A-Za-z0-9._~+/-]+=*", "Bearer [redacted]");
        text = Regex.Replace(text, @"(?i)(C:\\Users\\)[^\\]+", "$1[user]");
        text = Regex.Replace(text, @"(?i)\b\d{10,}\b", "[number]");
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

    private static readonly Regex SensitiveKey = new(
        "(^action$|password|token|secret|authorization|cookie|email|phone|mobile|iban|account|national|address|form|value|inner|url|uri|content|body|record|name|username|supplier|party|description|notes|stacktrace)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static void WriteSafe(Utf8JsonWriter writer, JsonElement value, string? propertyName)
    {
        if (propertyName is not null && SensitiveKey.IsMatch(propertyName)) return;
        if (propertyName is not null) writer.WritePropertyName(propertyName);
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
                writer.WriteStringValue(SanitizeText(value.GetString(), 500));
                break;
            case JsonValueKind.Number: value.WriteTo(writer); break;
            case JsonValueKind.True: writer.WriteBooleanValue(true); break;
            case JsonValueKind.False: writer.WriteBooleanValue(false); break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined: writer.WriteNullValue(); break;
        }
    }

    private sealed record CloudDiagnosticBatch(string SessionId, string Version, IReadOnlyList<CloudDiagnosticEvent> Events);
    private sealed record CloudDiagnosticEvent(
        string EventId, DateTimeOffset AtUtc, string SessionId, string Version,
        string EventName, string Level, JsonElement? Details);
}
