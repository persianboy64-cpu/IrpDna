using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var projectId = builder.Configuration["GOOGLE_CLOUD_PROJECT"]
    ?? builder.Configuration["GCP_PROJECT"]
    ?? throw new InvalidOperationException("GOOGLE_CLOUD_PROJECT must be configured.");
var collectionName = builder.Configuration["DIAGNOSTICS_COLLECTION"] ?? "diagnosticEvents";

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 256 * 1024);
builder.Services.AddSingleton(_ => FirestoreDb.Create(projectId));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

var app = builder.Build();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "arya-diagnostics" }));

app.MapPost("/v1/diagnostics/ingest", async (
    DiagnosticBatch batch, FirestoreDb firestore, HttpContext context, CancellationToken cancellationToken) =>
{
    if (batch.Events is null || batch.Events.Count is < 1 or > 50)
        return Results.BadRequest(new { error = "Batch must contain between 1 and 50 events." });
    if (string.IsNullOrWhiteSpace(batch.SessionId) || batch.SessionId.Length > 64 ||
        string.IsNullOrWhiteSpace(batch.Version) || batch.Version.Length > 40)
        return Results.BadRequest(new { error = "Invalid session metadata." });

    var collection = firestore.Collection(collectionName);
    var batchWriter = firestore.StartBatch();
    var accepted = 0;
    foreach (var item in batch.Events)
    {
        if (string.IsNullOrWhiteSpace(item.EventId) || item.EventId.Length > 64 ||
            !Regex.IsMatch(item.EventId, "^[a-fA-F0-9-]+$") ||
            string.IsNullOrWhiteSpace(item.EventName) || item.EventName.Length > 100 ||
            !Regex.IsMatch(item.EventName, "^[A-Za-z0-9_.-]+$") ||
            item.Level is not ("critical" or "error" or "warning" or "info" or "debug"))
            return Results.BadRequest(new { error = "An event contains invalid metadata." });

        var details = item.Details is null ? null : SafeValue(item.Details.RootElement);
        var document = collection.Document(item.EventId);
        batchWriter.Set(document, new Dictionary<string, object?>
        {
            ["eventId"] = item.EventId,
            ["sessionId"] = batch.SessionId,
            ["version"] = batch.Version,
            ["eventName"] = item.EventName,
            ["level"] = item.Level,
            ["atUtc"] = item.AtUtc.UtcDateTime,
            ["receivedAtUtc"] = FieldValue.ServerTimestamp,
            ["clientIpHash"] = HashIp(context.Connection.RemoteIpAddress?.ToString()),
            ["details"] = details
        }, SetOptions.MergeAll);
        accepted++;
    }

    await batchWriter.CommitAsync(cancellationToken);
    return Results.Ok(new { accepted, duplicateSafe = true });
});

app.Run();

static object? SafeValue(JsonElement element, string? key = null)
{
    if (key is not null && Regex.IsMatch(key,
        "(password|token|secret|authorization|cookie|email|phone|mobile|iban|account|national|address|form|value|inner|url|uri|content|body|record|name|username|supplier|party|description|notes|stacktrace)",
        RegexOptions.IgnoreCase))
        return null;

    return element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject()
            .Where(p => !Regex.IsMatch(p.Name,
                "(password|token|secret|authorization|cookie|email|phone|mobile|iban|account|national|address|form|value|inner|url|uri|content|body|record|name|username|supplier|party|description|notes|stacktrace)",
                RegexOptions.IgnoreCase))
            .Take(40).ToDictionary(p => p.Name, p => SafeValue(p.Value, p.Name)),
        JsonValueKind.Array => element.EnumerateArray().Take(40).Select(x => SafeValue(x)).ToArray(),
        JsonValueKind.String => Redact(element.GetString()),
        JsonValueKind.Number when element.TryGetInt64(out var number) => number,
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };
}

static string Redact(string? value)
{
    var text = value ?? "";
    text = Regex.Replace(text, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", "[redacted]", RegexOptions.IgnoreCase);
    text = Regex.Replace(text, @"(?i)(password|token|secret|authorization|cookie|api[_-]?key)\s*[:=]\s*[^\s,;]+", "$1=[redacted]");
    text = Regex.Replace(text, @"(?i)bearer\s+[A-Za-z0-9._~+/-]+=*", "Bearer [redacted]");
    return text.Length > 500 ? text[..500] : text;
}

static string HashIp(string? value)
{
    if (string.IsNullOrWhiteSpace(value)) return "unknown";
    var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));
    return Convert.ToHexString(bytes)[..16];
}

internal sealed record DiagnosticBatch(string SessionId, string Version, List<DiagnosticEvent> Events);
internal sealed record DiagnosticEvent(
    string EventId, DateTimeOffset AtUtc, string SessionId, string Version,
    string EventName, string Level, JsonElement? Details);
