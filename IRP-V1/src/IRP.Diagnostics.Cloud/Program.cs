using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var connectionString = BuildConnectionString(
    builder.Configuration.GetConnectionString("Diagnostics") ??
    builder.Configuration["DATABASE_URL"] ??
    throw new InvalidOperationException("DATABASE_URL must be configured."));

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 256 * 1024);
builder.Services.AddSingleton(new DiagnosticsStore(connectionString));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

var app = builder.Build();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "arya-diagnostics" }));
app.MapGet("/health/ready", async (DiagnosticsStore store, CancellationToken ct) =>
{
    try
    {
        await store.EnsureReadyAsync(ct);
        return Results.Ok(new { status = "ready", storage = "postgresql" });
    }
    catch (Exception ex)
    {
        app.Logger.LogError(
            "Diagnostics PostgreSQL readiness check failed ({ExceptionType}).",
            ex.GetType().Name);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/v1/diagnostics/screenshots", async (
    DiagnosticScreenshot screenshot, DiagnosticsStore store, HttpContext context, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(screenshot.EventId) || screenshot.EventId.Length > 64 ||
        !Regex.IsMatch(screenshot.EventId, "^[a-fA-F0-9-]+$") ||
        string.IsNullOrWhiteSpace(screenshot.SessionId) || screenshot.SessionId.Length > 64 ||
        string.IsNullOrWhiteSpace(screenshot.Version) || screenshot.Version.Length > 40 ||
        string.IsNullOrWhiteSpace(screenshot.Page) || !Regex.IsMatch(screenshot.Page, "^[a-z-]{2,40}$") ||
        string.IsNullOrWhiteSpace(screenshot.ImageBase64) || screenshot.ImageBase64.Length > 180_000)
        return Results.BadRequest(new { error = "Invalid screenshot metadata or image size." });

    byte[] image;
    try { image = Convert.FromBase64String(screenshot.ImageBase64); }
    catch (FormatException) { return Results.BadRequest(new { error = "Invalid image encoding." }); }

    if (image.Length is < 100 or > 128 * 1024 ||
        image[0] != 0xFF || image[1] != 0xD8 || image[2] != 0xFF)
        return Results.BadRequest(new { error = "Only JPEG images up to 128 KB are accepted." });

    var accepted = await store.InsertScreenshotAsync(screenshot, image,
        HashIp(context.Connection.RemoteIpAddress?.ToString()), cancellationToken);
    return Results.Ok(new { accepted, bytes = image.Length });
});

app.MapPost("/v1/diagnostics/ingest", async (
    DiagnosticBatch batch, DiagnosticsStore store, HttpContext context, CancellationToken cancellationToken) =>
{
    if (batch.Events is null || batch.Events.Count is < 1 or > 50)
        return Results.BadRequest(new { error = "Batch must contain between 1 and 50 events." });
    if (string.IsNullOrWhiteSpace(batch.SessionId) || batch.SessionId.Length > 64 ||
        string.IsNullOrWhiteSpace(batch.Version) || batch.Version.Length > 40)
        return Results.BadRequest(new { error = "Invalid session metadata." });

    foreach (var item in batch.Events)
    {
        if (string.IsNullOrWhiteSpace(item.EventId) || item.EventId.Length > 64 ||
            !Regex.IsMatch(item.EventId, "^[a-fA-F0-9-]+$") ||
            string.IsNullOrWhiteSpace(item.EventName) || item.EventName.Length > 100 ||
            !Regex.IsMatch(item.EventName, "^[A-Za-z0-9_.-]+$") ||
            item.Level is not ("critical" or "error" or "warning" or "info" or "debug") ||
            item.Version.Length > 40 || item.SessionId.Length > 64)
            return Results.BadRequest(new { error = "An event contains invalid metadata." });
    }

    var accepted = await store.InsertBatchAsync(batch, HashIp(context.Connection.RemoteIpAddress?.ToString()), cancellationToken);
    return Results.Ok(new { accepted, duplicateSafe = true });
});

app.Run();

static string BuildConnectionString(string value)
{
    if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
        (uri.Scheme != "postgres" && uri.Scheme != "postgresql"))
        return value;

    var userInfo = uri.UserInfo.Split(':', 2);
    var builder = new NpgsqlConnectionStringBuilder
    {
        Host = uri.Host,
        Port = uri.IsDefaultPort ? 5432 : uri.Port,
        Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
        Username = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : "",
        Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "",
        // Render's fromDatabase Blueprint reference supplies the private-network URL.
        // Prefer TLS when available, but do not require it on Render's internal network.
        SslMode = uri.Query.Contains("sslmode=require", StringComparison.OrdinalIgnoreCase)
            ? SslMode.Require
            : SslMode.Prefer,
        Timeout = 10,
        CommandTimeout = 10,
        Pooling = true,
        MaxPoolSize = 10
    };
    return builder.ConnectionString;
}

static string HashIp(string? value)
{
    if (string.IsNullOrWhiteSpace(value)) return "unknown";
    var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
    return Convert.ToHexString(bytes)[..16];
}

internal sealed class DiagnosticsStore(string connectionString)
{
    private const string CreateTableSql = """
        CREATE SCHEMA IF NOT EXISTS diagnostics;
        CREATE TABLE IF NOT EXISTS diagnostics.diagnostic_events (
            event_id varchar(64) PRIMARY KEY,
            session_id varchar(64) NOT NULL,
            version varchar(40) NOT NULL,
            event_name varchar(100) NOT NULL,
            level varchar(12) NOT NULL,
            event_at_utc timestamptz NOT NULL,
            received_at_utc timestamptz NOT NULL DEFAULT now(),
            client_ip_hash varchar(16) NOT NULL,
            details jsonb NULL
        );
        CREATE INDEX IF NOT EXISTS ix_diagnostic_events_received_at
            ON diagnostics.diagnostic_events (received_at_utc DESC);
        CREATE INDEX IF NOT EXISTS ix_diagnostic_events_level_received
            ON diagnostics.diagnostic_events (level, received_at_utc DESC);
        """;

    public async Task EnsureReadyAsync(CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(CreateTableSql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> InsertScreenshotAsync(DiagnosticScreenshot screenshot, byte[] image, string ipHash, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);

        await using (var schema = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS diagnostics;
            CREATE TABLE IF NOT EXISTS diagnostics.diagnostic_screenshots (
                event_id varchar(64) PRIMARY KEY,
                session_id varchar(64) NOT NULL,
                version varchar(40) NOT NULL,
                page varchar(40) NOT NULL,
                captured_at_utc timestamptz NOT NULL,
                received_at_utc timestamptz NOT NULL DEFAULT now(),
                client_ip_hash varchar(16) NOT NULL,
                image_jpeg bytea NOT NULL,
                image_bytes integer NOT NULL
            );
            DELETE FROM diagnostics.diagnostic_screenshots
            WHERE received_at_utc < now() - interval '30 days';
            """, connection))
        {
            await schema.ExecuteNonQueryAsync(ct);
        }

        // Use RETURNING instead of ExecuteNonQuery over a multi-statement batch.
        // Npgsql can report an aggregate affected-row count for the DDL/cleanup
        // statements rather than the screenshot INSERT, breaking idempotency checks.
        await using var command = new NpgsqlCommand("""
            INSERT INTO diagnostics.diagnostic_screenshots
                (event_id, session_id, version, page, captured_at_utc, client_ip_hash, image_jpeg, image_bytes)
            VALUES
                (@event_id, @session_id, @version, @page, @captured_at_utc, @client_ip_hash, @image_jpeg, @image_bytes)
            ON CONFLICT (event_id) DO NOTHING
            RETURNING 1;
            """, connection);
        command.Parameters.AddWithValue("event_id", screenshot.EventId);
        command.Parameters.AddWithValue("session_id", screenshot.SessionId);
        command.Parameters.AddWithValue("version", screenshot.Version);
        command.Parameters.AddWithValue("page", screenshot.Page);
        command.Parameters.AddWithValue("captured_at_utc", screenshot.CapturedAtUtc.UtcDateTime);
        command.Parameters.AddWithValue("client_ip_hash", ipHash);
        command.Parameters.AddWithValue("image_jpeg", NpgsqlDbType.Bytea, image);
        command.Parameters.AddWithValue("image_bytes", image.Length);
        return await command.ExecuteScalarAsync(ct) is int inserted ? inserted : 0;
    }

    public async Task<int> InsertBatchAsync(DiagnosticBatch batch, string ipHash, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var schema = new NpgsqlCommand(CreateTableSql, connection, transaction))
            await schema.ExecuteNonQueryAsync(ct);

        var accepted = 0;
        foreach (var item in batch.Events)
        {
            var details = item.Details is null ? null : DiagnosticsSanitizer.SafeValue(item.Details.Value);
            var json = details is null ? null : JsonSerializer.Serialize(details);
            await using var command = new NpgsqlCommand("""
                INSERT INTO diagnostics.diagnostic_events
                    (event_id, session_id, version, event_name, level, event_at_utc, client_ip_hash, details)
                VALUES
                    (@event_id, @session_id, @version, @event_name, @level, @event_at_utc, @client_ip_hash, @details)
                ON CONFLICT (event_id) DO NOTHING;
                """, connection, transaction);
            command.Parameters.AddWithValue("event_id", item.EventId);
            command.Parameters.AddWithValue("session_id", batch.SessionId);
            command.Parameters.AddWithValue("version", item.Version);
            command.Parameters.AddWithValue("event_name", item.EventName);
            command.Parameters.AddWithValue("level", item.Level);
            command.Parameters.AddWithValue("event_at_utc", item.AtUtc.UtcDateTime);
            command.Parameters.AddWithValue("client_ip_hash", ipHash);
            command.Parameters.Add(new NpgsqlParameter("details", NpgsqlDbType.Jsonb)
            {
                Value = json is null ? DBNull.Value : json
            });
            accepted += await command.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return accepted;
    }
}

internal sealed record DiagnosticScreenshot(
    string EventId, string SessionId, string Version, string Page,
    DateTimeOffset CapturedAtUtc, string ImageBase64);

internal sealed record DiagnosticBatch(string SessionId, string Version, List<DiagnosticEvent> Events);
internal sealed record DiagnosticEvent(
    string EventId, DateTimeOffset AtUtc, string SessionId, string Version,
    string EventName, string Level, JsonElement? Details);


internal static class DiagnosticsSanitizer
{
    private static bool IsSensitiveKey(string key) =>
        Regex.IsMatch(key,
            "(^action$|password|token|secret|authorization|cookie|email|phone|mobile|iban|account|national|address|form|value|inner|url|uri|content|body|record|name|username|supplier|party|description|notes|stacktrace)",
            RegexOptions.IgnoreCase);

    private static string Redact(string? value)
    {
        var text = value ?? "";
        text = Regex.Replace(text, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", "[redacted]", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"(?i)(password|token|secret|authorization|cookie|api[_-]?key)\s*[:=]\s*[^\s,;]+", "$1=[redacted]");
        text = Regex.Replace(text, @"(?i)bearer\s+[A-Za-z0-9._~+/-]+=*", "Bearer [redacted]");
        return text.Length > 500 ? text[..500] : text;
    }

    public static object? SafeValue(JsonElement element, string? key = null)
    {
        if (key is not null && IsSensitiveKey(key)) return null;
        return element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject()
                .Where(p => !IsSensitiveKey(p.Name))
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
}
