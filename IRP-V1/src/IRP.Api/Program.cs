using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using IRP.Api;

var builder = WebApplication.CreateBuilder(args);
var signingKey = builder.Configuration["Jwt:SigningKey"] ?? throw new InvalidOperationException("Jwt:SigningKey is required.");
if (signingKey.Length < 32 || signingKey.StartsWith("CHANGE_", StringComparison.Ordinal))
    throw new InvalidOperationException("Set Jwt:SigningKey to a random secret of at least 32 characters.");
var databaseConnection = builder.Configuration.GetConnectionString("Irp")
    ?? throw new InvalidOperationException("ConnectionStrings:Irp is required.");
if (Uri.TryCreate(databaseConnection, UriKind.Absolute, out var databaseUri)
    && (databaseUri.Scheme == "postgres" || databaseUri.Scheme == "postgresql"))
{
    var userInfo = databaseUri.UserInfo.Split(':', 2);
    var npgsql = new Npgsql.NpgsqlConnectionStringBuilder
    {
        Host = databaseUri.Host,
        Port = databaseUri.IsDefaultPort ? 5432 : databaseUri.Port,
        Database = Uri.UnescapeDataString(databaseUri.AbsolutePath.TrimStart('/')),
        Username = Uri.UnescapeDataString(userInfo[0]),
        Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "",
        SslMode = Npgsql.SslMode.Require,
        GssEncryptionMode = Npgsql.GssEncryptionMode.Disable,
        Timeout = 15,
        CommandTimeout = 30
    };
    databaseConnection = npgsql.ConnectionString;
}
builder.Services.AddDbContext<IrpDb>(o => o.UseNpgsql(databaseConnection, npgsql => npgsql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(2), null)));
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"]).AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => {
    o.TokenValidationParameters = new TokenValidationParameters { ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"], ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"], ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30) };
});
builder.Services.AddAuthorization(o => o.AddPolicy("Admin", p => p.RequireRole("Admin")));
builder.Services.AddEndpointsApiExplorer();
var app = builder.Build();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        if (string.Equals(context.File.Name, "index.html", StringComparison.OrdinalIgnoreCase))
        {
            context.Context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            context.Context.Response.Headers.Pragma = "no-cache";
            context.Context.Response.Headers.Expires = "0";
        }
    }
});
await using (var scope = app.Services.CreateAsyncScope()) {
    var db = scope.ServiceProvider.GetRequiredService<IrpDb>();
    await db.Database.EnsureCreatedAsync();
    await db.Database.ExecuteSqlRawAsync("""
        ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "IdentityMode" character varying(12) NOT NULL DEFAULT 'name';
        ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "LicensePlate" character varying(40) NULL;
        ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "LicensePlateNormalized" character varying(40) NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_Devices_LicensePlateNormalized" ON "Devices" ("LicensePlateNormalized") WHERE "LicensePlateNormalized" IS NOT NULL;
        """);
    await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"CompanySettings\" (\"Id\" integer PRIMARY KEY, \"Language\" character varying(8) NOT NULL, \"CalendarType\" character varying(16) NOT NULL, \"CompanyName\" character varying(200) NOT NULL, \"WeightUnit\" character varying(16) NOT NULL, \"CurrencyUnit\" character varying(16) NOT NULL, \"RetentionPercent\" numeric(5,2) NOT NULL, \"UpdatedAtUtc\" timestamp with time zone NOT NULL);");
    if (!await db.CompanySettings.AnyAsync())
    {
        db.CompanySettings.Add(new CompanySettings());
        await db.SaveChangesAsync();
    }
    var username = app.Configuration["IRP_ADMIN_USERNAME"];
    var password = app.Configuration["IRP_ADMIN_PASSWORD"];
    if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password) && !await db.Users.AnyAsync()) {
        var user = new AppUser { Username = username.Trim(), Role = "Admin" };
        user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>().HashPassword(user, password);
        db.Users.Add(user); await db.SaveChangesAsync();
    }
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "IRP API" }));
app.MapPost("/api/auth/login", async (LoginInput input, IrpDb db, IPasswordHasher<AppUser> hasher, IConfiguration cfg) => {
    if (input is null || string.IsNullOrWhiteSpace(input.Username) || string.IsNullOrEmpty(input.Password))
        return Results.Unauthorized();
    var username = input.Username.Trim();
    var user = await db.Users.SingleOrDefaultAsync(x => x.Username == username && x.IsActive);
    if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed) return Results.Unauthorized();
    var now = DateTime.UtcNow; var expires = now.AddHours(8);
    var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.Username), new Claim(ClaimTypes.Role, user.Role) };
    var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg["Jwt:SigningKey"]!));
    var token = new JwtSecurityToken(cfg["Jwt:Issuer"], cfg["Jwt:Audience"], claims, now, expires, new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
    return Results.Ok(new TokenOutput(new JwtSecurityTokenHandler().WriteToken(token), user.Username, user.Role, expires));
});

var api = app.MapGroup("/api").RequireAuthorization();

api.MapGet("/settings", async (IrpDb db) =>
    await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1));

api.MapPut("/settings", async (CompanySettingsInput input, IrpDb db) =>
{
    if (input.Language is not ("fa" or "en" or "ar"))
        return Results.BadRequest("Invalid language.");
    if (input.CalendarType is not ("jalali" or "gregorian" or "hijri"))
        return Results.BadRequest("Invalid calendar type.");
    if (input.WeightUnit is not ("ton" or "kg" or "custom"))
        return Results.BadRequest("Invalid weight unit.");
    if (input.CurrencyUnit is not ("rial" or "toman"))
        return Results.BadRequest("Invalid currency unit.");
    if (string.IsNullOrWhiteSpace(input.CompanyName) || input.CompanyName.Trim().Length > 200)
        return Results.BadRequest("Company name is required and must be at most 200 characters.");
    if (input.RetentionPercent < 0 || input.RetentionPercent > 100)
        return Results.BadRequest("Retention percent must be between 0 and 100.");

    var settings = await db.CompanySettings.SingleAsync(x => x.Id == 1);
    settings.Language = input.Language;
    settings.CalendarType = input.CalendarType;
    settings.CompanyName = input.CompanyName.Trim();
    settings.WeightUnit = input.WeightUnit;
    settings.CurrencyUnit = input.CurrencyUnit;
    settings.RetentionPercent = input.RetentionPercent;
    settings.UpdatedAtUtc = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return Results.Ok(settings);
}).RequireAuthorization("Admin");

api.MapGet("/contractors", async (IrpDb db) => await db.Contractors.OrderBy(x => x.Name).ToListAsync());
api.MapPost("/contractors", async (ContractorInput input, IrpDb db) => {
    if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("نام پیمانکار الزامی است.");
    var entity = new Contractor { Name = input.Name.Trim() }; db.Contractors.Add(entity);
    try { await db.SaveChangesAsync(); } catch (DbUpdateException) { return Results.Conflict("این پیمانکار قبلاً ثبت شده است."); }
    return Results.Created($"/api/contractors/{entity.Id}", entity);
});
api.MapGet("/devices", async (IrpDb db) => await db.Devices.Include(x => x.Contractor).OrderBy(x => x.Code).ToListAsync());
api.MapPost("/devices", async (DeviceInput input, IrpDb db) => {
    var code = input.Code?.Trim();
    var mode = (input.IdentityMode ?? "name").Trim().ToLowerInvariant();
    var plate = input.LicensePlate?.Trim();
    if (string.IsNullOrWhiteSpace(code)) return Results.BadRequest("کد دستگاه الزامی است.");
    if (mode is not ("name" or "plate")) return Results.BadRequest("روش شناسایی دستگاه معتبر نیست.");
    if (mode == "name" && string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("نام یا مدل دستگاه الزامی است.");
    if (mode == "plate" && string.IsNullOrWhiteSpace(plate)) return Results.BadRequest("برای روش شناسایی با پلاک، شماره پلاک الزامی است.");
    if (input.ContractorId is int cid && !await db.Contractors.AnyAsync(x => x.Id == cid)) return Results.BadRequest("پیمانکار معتبر نیست.");
    var normalizedPlate = mode == "plate" ? DevicePlateNormalizer.Normalize(plate!) : null;
    if (mode == "plate" && string.IsNullOrWhiteSpace(normalizedPlate)) return Results.BadRequest("شماره پلاک معتبر نیست.");
    if (await db.Devices.AnyAsync(x => x.Code == code)) return Results.Conflict("این کد دستگاه قبلاً ثبت شده است.");
    if (normalizedPlate is not null && await db.Devices.AnyAsync(x => x.LicensePlateNormalized == normalizedPlate))
        return Results.Conflict("این شماره پلاک قبلاً برای دستگاه دیگری ثبت شده است.");
    var entity = new Device {
        Code = code,
        Name = string.IsNullOrWhiteSpace(input.Name) ? plate! : input.Name.Trim(),
        Type = input.Type?.Trim() ?? "",
        WorkRole = input.WorkRole?.Trim() ?? "",
        ContractorId = input.ContractorId,
        IdentityMode = mode,
        LicensePlate = mode == "plate" ? plate : null,
        LicensePlateNormalized = normalizedPlate
    };
    db.Devices.Add(entity);
    try { await db.SaveChangesAsync(); }
    catch (DbUpdateException) { return Results.Conflict("کد دستگاه یا شماره پلاک تکراری است؛ اطلاعات را بررسی کنید."); }
    return Results.Created($"/api/devices/{entity.Id}", entity);
});
api.MapPost("/rates", async (RateInput input, IrpDb db) => {
    if (input.Amount < 0 || string.IsNullOrWhiteSpace(input.RateType)) return Results.BadRequest("نوع تعرفه و مبلغ معتبر الزامی است.");
    var companySettings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    var storedAmount = companySettings.CurrencyUnit == "toman" ? input.Amount * 10m : input.Amount;
    var entity = new Rate { EffectiveDate = input.EffectiveDate, DeviceCode = input.DeviceCode.Trim(), RateType = input.RateType.Trim(), Amount = storedAmount };
    db.Rates.Add(entity); await db.SaveChangesAsync(); return Results.Created($"/api/rates/{entity.Id}", entity);
});
api.MapGet("/rates", async (IrpDb db) => await db.Rates.OrderByDescending(x => x.EffectiveDate).ToListAsync());
api.MapPost("/operations/weight", async (WeightInput input, IrpDb db) => {
    var device = await db.Devices.SingleOrDefaultAsync(x => x.Code == input.DeviceCode && x.IsActive);
    if (device is null) return Results.BadRequest("دستگاه فعال با این کد یافت نشد.");
    if (input.Weight < 0 || input.Services < 0 || string.IsNullOrWhiteSpace(input.BaseName)) return Results.BadRequest("وزن، خدمات یا مبنا معتبر نیست.");
    var rate = await db.Rates.Where(x => x.EffectiveDate <= input.OperationDate && x.RateType == "وزنی" && (x.DeviceCode == input.DeviceCode || x.DeviceCode == "")).OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.DeviceCode != "").FirstOrDefaultAsync();
    var unitRate = rate?.Amount ?? 0m;
    var companySettings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    var storedWeight = companySettings.WeightUnit == "kg" ? input.Weight / 1000m : input.Weight;
    var entity = new WeightOperation { OperationDate = input.OperationDate, DeviceCode = input.DeviceCode, BaseName = input.BaseName.Trim(), WorkGroup = input.WorkGroup?.Trim() ?? "", Weight = storedWeight, Services = input.Services, UnitRate = unitRate, Amount = storedWeight * unitRate, SourceReference = input.SourceReference };
    db.WeightOperations.Add(entity); await db.SaveChangesAsync(); return Results.Created($"/api/operations/weight/{entity.Id}", entity);
});
api.MapGet("/operations/weight", async (DateOnly? from, DateOnly? to, string? deviceCode, IrpDb db) => {
    var q = db.WeightOperations.AsNoTracking();
    if (from is not null) q = q.Where(x => x.OperationDate >= from);
    if (to is not null) q = q.Where(x => x.OperationDate <= to);
    if (!string.IsNullOrWhiteSpace(deviceCode)) q = q.Where(x => x.DeviceCode == deviceCode);
    return await q.OrderByDescending(x => x.OperationDate).ThenByDescending(x => x.Id).Take(500).ToListAsync();
});
api.MapPost("/operations/hours", async (HoursInput input, IrpDb db) => {
    if (!await db.Devices.AnyAsync(x => x.Code == input.DeviceCode && x.IsActive)) return Results.BadRequest("دستگاه فعال یافت نشد.");
    if (input.RegularHours < 0 || input.OvertimeHours < 0) return Results.BadRequest("ساعات نمی‌تواند منفی باشد.");
    var entity = new HourOperation { OperationDate = input.OperationDate, DeviceCode = input.DeviceCode, RegularHours = input.RegularHours, OvertimeHours = input.OvertimeHours };
    db.HourOperations.Add(entity); await db.SaveChangesAsync(); return Results.Created($"/api/operations/hours/{entity.Id}", entity);
});
api.MapGet("/reports/daily", async (IrpDb db) => {
    return await db.WeightOperations.AsNoTracking()
        .GroupBy(x => x.OperationDate)
        .Select(g => new { Date = g.Key, Weight = g.Sum(x => x.Weight), Services = g.Sum(x => x.Services) })
        .OrderByDescending(x => x.Date).Take(30).OrderBy(x => x.Date).ToListAsync();
});
api.MapGet("/reports/summary", async (DateOnly? from, DateOnly? to, IrpDb db) => {
    var w = db.WeightOperations.AsNoTracking(); var h = db.HourOperations.AsNoTracking();
    if (from is not null) { w = w.Where(x => x.OperationDate >= from); h = h.Where(x => x.OperationDate >= from); }
    if (to is not null) { w = w.Where(x => x.OperationDate <= to); h = h.Where(x => x.OperationDate <= to); }
    var weights = await w.GroupBy(_ => 1).Select(g => new { Weight = g.Sum(x => x.Weight), Services = g.Sum(x => x.Services), Amount = g.Sum(x => x.Amount), Rows = g.Count() }).FirstOrDefaultAsync();
    var hours = await h.GroupBy(_ => 1).Select(g => new { Regular = g.Sum(x => x.RegularHours), Overtime = g.Sum(x => x.OvertimeHours), Amount = g.Sum(x => x.Amount) }).FirstOrDefaultAsync();
    var gross = (weights?.Amount ?? 0m) + (hours?.Amount ?? 0m);
    var settings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    var retention = decimal.Round(gross * settings.RetentionPercent / 100m, 2);
    return Results.Ok(new { Weight = weights?.Weight ?? 0m, Services = weights?.Services ?? 0, WeightRows = weights?.Rows ?? 0, RegularHours = hours?.Regular ?? 0m, OvertimeHours = hours?.Overtime ?? 0m, GrossAmount = gross, RetentionPercent = settings.RetentionPercent, RetentionAmount = retention, Retention10Percent = retention, NetAmount = gross - retention, CurrencyUnit = settings.CurrencyUnit, WeightUnit = settings.WeightUnit, AmountScope = "مبالغ این گزارش فعلاً فقط شامل عملیات وزنی است؛ محاسبه مبلغ ساعتی هنوز تکمیل نشده است." });
});
api.MapPost("/import/weight-xlsx", async (HttpRequest request, IrpDb db) => {
    if (!request.HasFormContentType) return Results.BadRequest("فایل باید به‌صورت multipart/form-data ارسال شود.");
    var form = await request.ReadFormAsync(); var file = form.Files.GetFile("file");
    if (file is null || file.Length == 0) return Results.BadRequest("فایل خالی یا نامعتبر است.");
    if (file.Length > 20 * 1024 * 1024) return Results.BadRequest("حداکثر اندازه فایل ۲۰ مگابایت است.");
    using var stream = file.OpenReadStream(); using var book = new XLWorkbook(stream);
    var sheet = book.Worksheets.FirstOrDefault(); if (sheet is null) return Results.BadRequest("کاربرگ یافت نشد.");
    var header = sheet.Row(1).CellsUsed().ToDictionary(c => c.GetString().Trim(), c => c.Address.ColumnNumber);
    var required = new[] { "تاریخ", "کد دستگاه", "مبنا", "وزن", "خدمات", "گروه کاری" };
    var missing = required.Where(x => !header.ContainsKey(x)).ToArray();
    if (missing.Length > 0) return Results.BadRequest(new { message = "ستون‌های الزامی وجود ندارند.", missing });
    var settings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    var errors = new List<string>(); var rows = new List<WeightOperation>();
    var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
    for (var r = 2; r <= lastRow; r++) {
        try {
            var dateText = sheet.Cell(r, header["تاریخ"]).GetString().Trim();
            if (!DateOnly.TryParse(dateText, out var date)) throw new FormatException("تاریخ باید میلادی ISO (yyyy-MM-dd) باشد.");
            var code = sheet.Cell(r, header["کد دستگاه"]).GetString().Trim();
            if (!await db.Devices.AnyAsync(x => x.Code == code && x.IsActive)) throw new FormatException($"دستگاه {code} تعریف نشده است.");
            var weight = sheet.Cell(r, header["وزن"]).GetValue<decimal>();
            var services = sheet.Cell(r, header["خدمات"]).GetValue<int>();
            var baseName = sheet.Cell(r, header["مبنا"]).GetString().Trim();
            var group = sheet.Cell(r, header["گروه کاری"]).GetString().Trim();
            if (weight < 0 || services < 0 || baseName.Length == 0) throw new FormatException("وزن، خدمات یا مبنا نامعتبر است.");
            var rate = await db.Rates.Where(x => x.EffectiveDate <= date && x.RateType == "وزنی" && (x.DeviceCode == code || x.DeviceCode == "")).OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.DeviceCode != "").FirstOrDefaultAsync();
            var storedWeight = settings.WeightUnit == "kg" ? weight / 1000m : weight;
            rows.Add(new WeightOperation { OperationDate = date, DeviceCode = code, BaseName = baseName, WorkGroup = group, Weight = storedWeight, Services = services, UnitRate = rate?.Amount ?? 0m, Amount = storedWeight * (rate?.Amount ?? 0m) });
        } catch (Exception ex) { errors.Add($"ردیف {r}: {ex.Message}"); }
    }
    if (errors.Count > 0) return Results.BadRequest(new { imported = 0, errors });
    db.WeightOperations.AddRange(rows); await db.SaveChangesAsync();
    return Results.Ok(new { imported = rows.Count, totalWeight = settings.WeightUnit == "kg" ? rows.Sum(x => x.Weight) * 1000m : rows.Sum(x => x.Weight), totalServices = rows.Sum(x => x.Services) });
}).DisableAntiforgery();
api.MapGet("/import/weight-template-xlsx", () => {
    using var book = new XLWorkbook(); var ws = book.Worksheets.Add("ورود عملیات");
    var headers = new[] { "تاریخ", "کد دستگاه", "مبنا", "وزن", "خدمات", "گروه کاری" };
    for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
    ws.Cell(2, 1).Value = "2026-12-08"; ws.Cell(2, 2).Value = "DEVICE-001"; ws.Cell(2, 3).Value = "کلینکر";
    ws.Cell(2, 4).Value = 0; ws.Cell(2, 5).Value = 0; ws.Cell(2, 6).Value = "";
    ws.Columns().AdjustToContents(); using var ms = new MemoryStream(); book.SaveAs(ms);
    return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "IRP-Import-Template.xlsx");
});
api.MapGet("/export/weight-xlsx", async (DateOnly? from, DateOnly? to, IrpDb db) => {
    var q = db.WeightOperations.AsNoTracking();
    if (from is not null) q = q.Where(x => x.OperationDate >= from);
    if (to is not null) q = q.Where(x => x.OperationDate <= to);
    var rows = await q.OrderBy(x => x.OperationDate).ToListAsync();
    var settings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    using var book = new XLWorkbook(); var ws = book.Worksheets.Add("عملیات وزنی");
    var headers = new[] { "تاریخ", "کد دستگاه", "مبنا", "گروه کاری", "وزن", "خدمات", "نرخ", "مبلغ" };
    for (var i=0;i<headers.Length;i++) ws.Cell(1,i+1).Value = headers[i];
    for (var i=0;i<rows.Count;i++) { var x=rows[i]; ws.Cell(i+2,1).Value=x.OperationDate.ToString("yyyy-MM-dd"); ws.Cell(i+2,2).Value=x.DeviceCode; ws.Cell(i+2,3).Value=x.BaseName; ws.Cell(i+2,4).Value=x.WorkGroup; ws.Cell(i+2,5).Value=settings.WeightUnit == "kg" ? x.Weight * 1000m : x.Weight; ws.Cell(i+2,6).Value=x.Services; ws.Cell(i+2,7).Value=settings.CurrencyUnit == "toman" ? x.UnitRate / 10m : x.UnitRate; ws.Cell(i+2,8).Value=settings.CurrencyUnit == "toman" ? x.Amount / 10m : x.Amount; }
    ws.Columns().AdjustToContents(); using var ms = new MemoryStream(); book.SaveAs(ms);
    return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "IRP-Weight-Operations.xlsx");
});
app.Run();

public partial class Program { }

public sealed record CompanySettingsInput(string Language, string CalendarType, string CompanyName, string WeightUnit, string CurrencyUnit, decimal RetentionPercent);
