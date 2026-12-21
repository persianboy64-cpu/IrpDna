using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using IRP.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
var signingKey = builder.Configuration["Jwt:SigningKey"] ?? throw new InvalidOperationException("Jwt:SigningKey is required.");
if (signingKey.Length < 32 || signingKey.StartsWith("CHANGE_", StringComparison.Ordinal))
    throw new InvalidOperationException("Set Jwt:SigningKey to a random secret of at least 32 characters.");
var databaseConnection = builder.Configuration.GetConnectionString("Irp")
    ?? throw new InvalidOperationException("ConnectionStrings:Irp is required.");
var postgres = new Npgsql.NpgsqlConnectionStringBuilder(databaseConnection)
{
    Pooling = true,
    MinPoolSize = 2,
    MaxPoolSize = 80,
    Timeout = 10,
    CommandTimeout = 30,
    KeepAlive = 30,
    SslMode = Npgsql.SslMode.Disable
};
databaseConnection = postgres.ConnectionString;
builder.Services.AddDbContextPool<IrpDb>(o =>
    o.UseNpgsql(databaseConnection, npgsql => npgsql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(2), null)),
    poolSize: 128);
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"]).AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => {
    o.TokenValidationParameters = new TokenValidationParameters { ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"], ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"], ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30) };
});
builder.Services.AddAuthorization(o => o.AddPolicy("Admin", p => p.RequireRole("Admin")));
builder.Services.AddEndpointsApiExplorer();
var app = builder.Build();
app.UseResponseCompression();
app.UseCors();
app.UseAuthentication();
var previewAuthBypass = builder.Configuration.GetValue<bool>("IRP_PREVIEW_AUTH_BYPASS");
app.Use(async (context, next) =>
{
    if (previewAuthBypass && context.Request.Path.StartsWithSegments("/api"))
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "0"),
            new Claim(ClaimTypes.Name, "preview-user"),
            new Claim(ClaimTypes.Role, "Manager")
        };
        context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "IRP-Preview"));
    }
    await next();
});
app.UseAuthorization();
app.Use(async (context, next) =>
{
    var requestId = Guid.NewGuid().ToString("N");
    context.Response.Headers["X-Request-ID"] = requestId;
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("IRP.Requests");
    var timer = Stopwatch.StartNew();
    try
    {
        await next();
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Unhandled request {Method} {Path}; RequestId={RequestId}",
            context.Request.Method, context.Request.Path, requestId);
        if (context.Response.HasStarted) throw;
        context.Response.Clear();
        var rootException = ex.GetBaseException();
        var transientDatabaseFailure = rootException is Npgsql.NpgsqlException
            or System.Data.Common.DbException or TimeoutException or IOException
            || ex is DbUpdateException;
        if (rootException is System.Data.Common.DbException || ex is DbUpdateException)
            logger.LogError(ex, "ARYA_DATABASE_REQUEST_FAILED; RequestId={RequestId}; Method={Method}; Path={Path}",
                requestId, context.Request.Method, context.Request.Path);
        context.Response.StatusCode = transientDatabaseFailure
            ? StatusCodes.Status503ServiceUnavailable
            : StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new
        {
            message = transientDatabaseFailure
                ? "ارتباط با پایگاه داده موقتاً برقرار نیست. چند لحظه دیگر دوباره تلاش کنید."
                : "خطای داخلی رخ داده است. شناسه پیگیری را برای پشتیبانی ارسال کنید.",
            requestId
        });
    }
    finally
    {
        timer.Stop();
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            var level = timer.ElapsedMilliseconds >= 1500 || context.Response.StatusCode >= 500
                ? LogLevel.Warning : LogLevel.Information;
            logger.Log(level, "API {Method} {Path} returned {StatusCode} in {ElapsedMs}ms; RequestId={RequestId}",
                context.Request.Method, context.Request.Path, context.Response.StatusCode,
                timer.ElapsedMilliseconds, requestId);
            IrpDiagnostics.Record(new IrpRequestSample(
                DateTimeOffset.UtcNow, requestId, context.Request.Method,
                context.Request.Path.Value ?? "/", context.Response.StatusCode,
                timer.ElapsedMilliseconds));
        }
    }
});
app.Use(async (context, next) =>
{
    var isApiWrite = context.Request.Path.StartsWithSegments("/api") &&
        (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method) ||
         HttpMethods.IsPatch(context.Request.Method) || HttpMethods.IsDelete(context.Request.Method));
    if (isApiWrite)
    {
        var path = context.Request.Path.Value ?? "";
        var publicLogin = path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase);
        var selfService = path.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase);
        if (!publicLogin && !selfService)
        {
            var role = context.User.FindFirst(ClaimTypes.Role)?.Value ?? "";
            var adminOnly = path.StartsWith("/api/users", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/api/admin", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/api/settings", StringComparison.OrdinalIgnoreCase);
            var operatorAllowed = path.StartsWith("/api/operations", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/api/import/scale-preview-xlsx", StringComparison.OrdinalIgnoreCase);
            var allowed = string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
                || (!adminOnly && string.Equals(role, "Manager", StringComparison.OrdinalIgnoreCase))
                || (!adminOnly && string.Equals(role, "Operator", StringComparison.OrdinalIgnoreCase) && operatorAllowed);
            if (!allowed)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("سطح دسترسی برای این عملیات کافی نیست.");
                return;
            }
        }
    }
    await next();
});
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
    {
    await db.Database.ExecuteSqlRawAsync("""
        ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "OwnerName" character varying(200) NULL;
        CREATE INDEX IF NOT EXISTS "IX_Devices_ContractorId" ON "Devices" ("ContractorId");
        ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "IdentityMode" character varying(12) NOT NULL DEFAULT 'name';
        ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "LicensePlate" character varying(40) NULL;
        ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "LicensePlateNormalized" character varying(40) NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_Devices_LicensePlateNormalized" ON "Devices" ("LicensePlateNormalized") WHERE "LicensePlateNormalized" IS NOT NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "Address" character varying(500) NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "Phone" character varying(40) NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "NationalId" character varying(20) NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "BankName" character varying(100) NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "AccountNumber" character varying(50) NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "Iban" character varying(34) NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "ContractStartDate" date NULL;
        ALTER TABLE "Contractors" ADD COLUMN IF NOT EXISTS "ContractEndDate" date NULL;
        CREATE TABLE IF NOT EXISTS "ContractorStatusHistories" (
            "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "ContractorId" integer NOT NULL REFERENCES "Contractors"("Id") ON DELETE CASCADE,
            "IsActive" boolean NOT NULL,
            "EffectiveFrom" date NOT NULL,
            "CreatedAtUtc" timestamp with time zone NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_ContractorStatusHistories_ContractorId_EffectiveFrom" ON "ContractorStatusHistories" ("ContractorId", "EffectiveFrom" DESC);
        """);
    await db.Database.ExecuteSqlRawAsync("""
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "LoadingDeviceCode" character varying(100) NOT NULL DEFAULT '';
        CREATE TABLE IF NOT EXISTS "BaseMappings" ("Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "CargoType" character varying(200) NOT NULL, "Pella" character varying(100) NOT NULL, "MatchKey" character varying(1000) NOT NULL, "BaseName" character varying(200) NOT NULL DEFAULT '', "UpdatedAtUtc" timestamp with time zone NOT NULL);
        ALTER TABLE "BaseMappings" ADD COLUMN IF NOT EXISTS "Origin" character varying(200) NOT NULL DEFAULT '';
        ALTER TABLE "BaseMappings" ADD COLUMN IF NOT EXISTS "Destination" character varying(200) NOT NULL DEFAULT '';
        ALTER TABLE "BaseMappings" ALTER COLUMN "BaseName" SET DEFAULT '';
        ALTER TABLE "BaseMappings" ALTER COLUMN "MatchKey" TYPE character varying(1000);
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_BaseMappings_MatchKey" ON "BaseMappings" ("MatchKey");
        CREATE TABLE IF NOT EXISTS "RawScaleRecords" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "ServiceNumber" integer NOT NULL DEFAULT 0, "CargoType" character varying(200) NOT NULL, "OperationDate" date NOT NULL, "OperationTime" time without time zone NOT NULL, "Weight" numeric(18,3) NOT NULL, "VehiclePlate" character varying(40) NOT NULL, "VehiclePlateNormalized" character varying(40) NOT NULL, "Pella" character varying(100) NOT NULL, "BaseName" character varying(200) NOT NULL, "CarrierDeviceCode" character varying(100) NOT NULL, "LoadingDeviceCode" character varying(100) NOT NULL, "CreatedAtUtc" timestamp with time zone NOT NULL);
        ALTER TABLE "RawScaleRecords" ADD COLUMN IF NOT EXISTS "ServiceNumber" integer NOT NULL DEFAULT 0;
        ALTER TABLE "RawScaleRecords" ADD COLUMN IF NOT EXISTS "Origin" character varying(200) NOT NULL DEFAULT '';
        ALTER TABLE "RawScaleRecords" ADD COLUMN IF NOT EXISTS "Destination" character varying(200) NOT NULL DEFAULT '';
        CREATE INDEX IF NOT EXISTS "IX_RawScaleRecords_OperationDate_VehiclePlateNormalized" ON "RawScaleRecords" ("OperationDate","VehiclePlateNormalized");
        """);
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS "Pellas" ("Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "Name" character varying(100) NOT NULL, "IsActive" boolean NOT NULL DEFAULT TRUE, "CreatedAtUtc" timestamp with time zone NOT NULL, "UpdatedAtUtc" timestamp with time zone NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_Pellas_Name" ON "Pellas" ("Name");
        CREATE TABLE IF NOT EXISTS "BaseCategories" ("Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "Name" character varying(150) NOT NULL, "IsActive" boolean NOT NULL DEFAULT TRUE, "CreatedAtUtc" timestamp with time zone NOT NULL, "UpdatedAtUtc" timestamp with time zone NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_BaseCategories_Name" ON "BaseCategories" ("Name");
        ALTER TABLE "BaseMappings" ADD COLUMN IF NOT EXISTS "BaseCategoryId" integer NULL;
        ALTER TABLE "RawScaleRecords" ADD COLUMN IF NOT EXISTS "BaseCategoryName" character varying(150) NOT NULL DEFAULT '';
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "BaseCategoryName" character varying(150) NOT NULL DEFAULT '';
        """);
    await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"CompanySettings\" (\"Id\" integer PRIMARY KEY, \"Language\" character varying(8) NOT NULL, \"CalendarType\" character varying(16) NOT NULL, \"CompanyName\" character varying(200) NOT NULL, \"WeightUnit\" character varying(16) NOT NULL, \"CurrencyUnit\" character varying(16) NOT NULL, \"RetentionPercent\" numeric(5,2) NOT NULL, \"UpdatedAtUtc\" timestamp with time zone NOT NULL);");
    await db.Database.ExecuteSqlRawAsync("""
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "OperationTime" time without time zone NULL;
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "CargoType" character varying(200) NOT NULL DEFAULT '';
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "Origin" character varying(200) NOT NULL DEFAULT '';
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "Pella" character varying(100) NOT NULL DEFAULT '';
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "Destination" character varying(200) NOT NULL DEFAULT '';
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "StartTime" time without time zone NULL;
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "EndTime" time without time zone NULL;
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "BreakHours" numeric(10,2) NOT NULL DEFAULT 0;
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "WorkType" character varying(100) NOT NULL DEFAULT '';
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "IsApproved" boolean NOT NULL DEFAULT FALSE;
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "Notes" text NULL;
        ALTER TABLE "Rates" ADD COLUMN IF NOT EXISTS "IdentifierType" character varying(30) NOT NULL DEFAULT 'نوع دستگاه';
        ALTER TABLE "Rates" ADD COLUMN IF NOT EXISTS "IdentifierValue" character varying(200) NOT NULL DEFAULT '';
        ALTER TABLE "Rates" ADD COLUMN IF NOT EXISTS "RegularHours" numeric(10,2) NOT NULL DEFAULT 0;
        UPDATE "Rates" SET "IdentifierType"='نوع دستگاه', "IdentifierValue"='*' WHERE "IdentifierValue"='';
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "RegularRate" numeric(18,2) NOT NULL DEFAULT 0;
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "OvertimeRate" numeric(18,2) NOT NULL DEFAULT 0;
        ALTER TABLE "HourOperations" ADD COLUMN IF NOT EXISTS "TotalHours" numeric(10,2) NOT NULL DEFAULT 0;
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "LoadingUnitRate" numeric(18,2) NOT NULL DEFAULT 0;
        ALTER TABLE "WeightOperations" ADD COLUMN IF NOT EXISTS "LoadingAmount" numeric(18,2) NOT NULL DEFAULT 0;

        UPDATE "HourOperations" SET "TotalHours" = "RegularHours" + "OvertimeHours" WHERE "TotalHours" = 0;

        CREATE INDEX IF NOT EXISTS "IX_Rates_IdentifierType_IdentifierValue_EffectiveDate" ON "Rates" ("IdentifierType","IdentifierValue","EffectiveDate");

        ALTER TABLE "FuelOperations" ADD COLUMN IF NOT EXISTS "FuelType" character varying(100) NOT NULL DEFAULT 'سوخت دولتی از شرکت نفت';
                CREATE TABLE IF NOT EXISTS "FuelTypes" (
            "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "Name" character varying(100) NOT NULL,
            "IsActive" boolean NOT NULL DEFAULT TRUE,
            "CreatedAtUtc" timestamp with time zone NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_FuelTypes_Name" ON "FuelTypes" ("Name");
        CREATE TABLE IF NOT EXISTS "FuelPurchases" (
            "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "OperationDate" date NOT NULL,
            "FuelType" character varying(100) NOT NULL,
            "Quantity" numeric(18,3) NOT NULL,
            "UnitPrice" numeric(18,2) NOT NULL DEFAULT 0,
            "TotalAmount" numeric(18,2) NOT NULL DEFAULT 0,
            "Supplier" character varying(200) NULL,
            "InvoiceNumber" character varying(100) NULL,
            "Notes" text NULL,
            "CreatedAtUtc" timestamp with time zone NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_FuelPurchases_OperationDate_FuelType" ON "FuelPurchases" ("OperationDate","FuelType");
        CREATE TABLE IF NOT EXISTS "FinancialTransactions" (
            "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "TransactionDate" date NOT NULL,
            "Direction" character varying(20) NOT NULL,
            "Category" character varying(100) NOT NULL,
            "Amount" numeric(18,2) NOT NULL,
            "Party" character varying(200) NULL,
            "Account" character varying(100) NULL,
            "Reference" character varying(100) NULL,
            "Description" text NULL,
            "CreatedAtUtc" timestamp with time zone NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_FinancialTransactions_TransactionDate_Direction_Category" ON "FinancialTransactions" ("TransactionDate","Direction","Category");
        """);
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS "FuelOperations" (
            "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "OperationDate" date NOT NULL,
            "DeviceCode" character varying(100) NOT NULL,
            "Purchase" numeric(18,3) NOT NULL DEFAULT 0,
            "Consumption" numeric(18,3) NOT NULL DEFAULT 0,
            "CreatedAtUtc" timestamp with time zone NOT NULL
        );
        """);
    await db.Database.ExecuteSqlRawAsync("""
        CREATE INDEX IF NOT EXISTS "IX_FuelOperations_OperationDate_DeviceCode"
        ON "FuelOperations" ("OperationDate", "DeviceCode");
        CREATE TABLE IF NOT EXISTS "OperationAuditEntries" (
            "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "EntityType" character varying(30) NOT NULL,
            "EntityId" bigint NOT NULL,
            "Action" character varying(20) NOT NULL,
            "Username" character varying(80) NOT NULL DEFAULT 'system',
            "OccurredAtUtc" timestamp with time zone NOT NULL,
            "BeforeJson" text NULL,
            "AfterJson" text NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_OperationAuditEntries_OccurredAtUtc_Id"
            ON "OperationAuditEntries" ("OccurredAtUtc", "Id");
        """);
    }
    // Expand legacy two-field mappings to exact four-field keys and preserve
    // their previous category for every historical combination already recorded.
    var legacyMappings = await db.BaseMappings.Where(x => x.Origin == "" && x.Destination == "").ToListAsync();
    foreach (var legacy in legacyMappings)
    {
        legacy.MatchKey = ScaleMatchKey(legacy.CargoType, "", legacy.Pella, "");
        legacy.BaseName = "";
    }
    await db.SaveChangesAsync();
    foreach (var legacy in legacyMappings.Where(x => x.BaseCategoryId is not null))
    {
        var categoryName = await db.BaseCategories.Where(x => x.Id == legacy.BaseCategoryId && x.IsActive).Select(x => x.Name).FirstOrDefaultAsync();
        if (string.IsNullOrWhiteSpace(categoryName)) continue;
        var historical = await db.WeightOperations.AsNoTracking()
            .Where(x => x.CargoType == legacy.CargoType && x.Pella == legacy.Pella && x.BaseCategoryName == categoryName)
            .Select(x => new { x.Origin, x.Destination }).Distinct().ToListAsync();
        var rawHistorical = await db.RawScaleRecords.AsNoTracking()
            .Where(x => x.CargoType == legacy.CargoType && x.Pella == legacy.Pella && x.BaseCategoryName == categoryName)
            .Select(x => new { x.Origin, x.Destination }).Distinct().ToListAsync();
        foreach (var pair in historical.Concat(rawHistorical).DistinctBy(x => ScaleMatchKey(legacy.CargoType, x.Origin, legacy.Pella, x.Destination)))
        {
            var key = ScaleMatchKey(legacy.CargoType, pair.Origin, legacy.Pella, pair.Destination);
            if (await db.BaseMappings.AnyAsync(x => x.MatchKey == key)) continue;
            db.BaseMappings.Add(new BaseMapping { CargoType = legacy.CargoType, Origin = pair.Origin, Pella = legacy.Pella, Destination = pair.Destination, MatchKey = key, BaseName = "", BaseCategoryId = legacy.BaseCategoryId });
        }
    }
    await db.SaveChangesAsync();

    if (!await db.CompanySettings.AnyAsync())
    {
        db.CompanySettings.Add(new CompanySettings());
        await db.SaveChangesAsync();
    }
    if (!await db.FuelTypes.AnyAsync())
    {
        db.FuelTypes.AddRange(
            new FuelTypeDefinition { Name = "سوخت دولتی از شرکت نفت" },
            new FuelTypeDefinition { Name = "سوخت دولتی از جایگاه خاص" },
            new FuelTypeDefinition { Name = "سوخت آزاد" });
        await db.SaveChangesAsync();
    }
    // Seed a persistent, internally consistent Windows acceptance dataset once.
    if (!await db.WeightOperations.AnyAsync() && !await db.Contractors.AnyAsync())
    {
        var contractors = new[]
        {
            new Contractor { Name = "پیمانکار نمونه آریا ۱", Phone = "09120000001", IsActive = true },
            new Contractor { Name = "پیمانکار نمونه آریا ۲", Phone = "09120000002", IsActive = true },
            new Contractor { Name = "پیمانکار نمونه آریا ۳", Phone = "09120000003", IsActive = true }
        };
        db.Contractors.AddRange(contractors);
        await db.SaveChangesAsync();
        var devices = new[]
        {
            new Device { Code = "ARYA-TR-001", Name = "کامیون نمونه ۱", Type = "کامیون", WorkRole = "بارگیرنده", ContractorId = contractors[0].Id },
            new Device { Code = "ARYA-TR-002", Name = "کامیون نمونه ۲", Type = "کامیون", WorkRole = "بارگیرنده", ContractorId = contractors[1].Id },
            new Device { Code = "ARYA-EX-001", Name = "بیل نمونه ۱", Type = "بیل", WorkRole = "بارکننده", ContractorId = contractors[2].Id },
            new Device { Code = "ARYA-LD-001", Name = "لودر نمونه ۱", Type = "لودر", WorkRole = "بارکننده", ContractorId = contractors[0].Id }
        };
        db.Devices.AddRange(devices);
        db.Pellas.AddRange(new Pella { Name = "پله آزمایشی ۱" }, new Pella { Name = "پله آزمایشی ۲" });
        db.BaseCategories.AddRange(new BaseCategory { Name = "سنگ آهک" }, new BaseCategory { Name = "مارن" }, new BaseCategory { Name = "باطله" });
        db.Rates.AddRange(
            new Rate { EffectiveDate = new DateOnly(2026, 1, 1), IdentifierType = "نوع دستگاه", IdentifierValue = "*", DeviceCode = "", RateType = "وزنی", Amount = 85000m },
            new Rate { EffectiveDate = new DateOnly(2026, 1, 1), IdentifierType = "نوع دستگاه", IdentifierValue = "*", DeviceCode = "", RateType = "ساعتی", Amount = 1200000m });
        foreach (var category in new[] { "سنگ آهک", "مارن", "باطله" })
        {
            db.Rates.AddRange(
                new Rate { EffectiveDate = new DateOnly(2026, 1, 1), IdentifierType = "دسته‌بندی", IdentifierValue = category, RateType = "بارگیرنده", Amount = 85000m },
                new Rate { EffectiveDate = new DateOnly(2026, 1, 1), IdentifierType = "دسته‌بندی", IdentifierValue = category, RateType = "بارکننده", Amount = 25000m });
        }
        foreach (var deviceType in new[] { "کامیون", "بیل", "لودر" })
        {
            db.Rates.AddRange(
                new Rate { EffectiveDate = new DateOnly(2026, 1, 1), IdentifierType = "نوع دستگاه", IdentifierValue = deviceType, RateType = "موظفی", RegularHours = 8m, Amount = 1200000m },
                new Rate { EffectiveDate = new DateOnly(2026, 1, 1), IdentifierType = "نوع دستگاه", IdentifierValue = deviceType, RateType = "اضافه‌کاری", Amount = 1500000m });
        }
        await db.SaveChangesAsync();

        var weightRows = new List<WeightOperation>(300);
        var hourRows = new List<HourOperation>(90);
        var fuelRows = new List<FuelOperation>(90);
        var fuelTypesForSeed = new[] { "سوخت دولتی از شرکت نفت", "سوخت دولتی از جایگاه خاص", "سوخت آزاد" };
        var carriers = new[] { "ARYA-TR-001", "ARYA-TR-002" };
        var loaders = new[] { "ARYA-EX-001", "ARYA-LD-001" };
        for (var i = 0; i < 300; i++)
        {
            var date = new DateOnly(2026, 1, 1).AddDays(i % 330);
            var weight = 18m + (i % 13) * 1.25m;
            var baseName = i % 3 == 0 ? "سنگ آهک" : i % 3 == 1 ? "مارن" : "باطله";
            weightRows.Add(new WeightOperation
            {
                OperationDate = date, OperationTime = new TimeOnly(7 + (i % 10), (i * 7) % 60),
                CargoType = baseName, Origin = i % 2 == 0 ? "معدن شمالی" : "معدن جنوبی",
                Pella = i % 2 == 0 ? "پله آزمایشی ۱" : "پله آزمایشی ۲",
                Destination = "کارخانه سیمان", DeviceCode = carriers[i % carriers.Length],
                LoadingDeviceCode = loaders[i % loaders.Length], BaseName = baseName,
                BaseCategoryName = baseName, WorkGroup = "عملیات آزمایشی",
                Weight = weight, Services = 1 + (i % 4), UnitRate = 85000m, LoadingUnitRate = 25000m, LoadingAmount = weight * 25000m, Amount = weight * 110000m
            });
            if (i < 90)
            {
                hourRows.Add(new HourOperation
                {
                    OperationDate = date, DeviceCode = devices[i % devices.Length].Code,
                    StartTime = new TimeOnly(7, 0), EndTime = new TimeOnly(16, 0),
                    BreakHours = 1m, WorkType = i % 2 == 0 ? "موظفی" : "اضافه‌کار",
                    IsApproved = true, Notes = "داده آزمایشی پایدار",
                    RegularHours = 8m, OvertimeHours = i % 2 == 0 ? 0m : 1m,
                    TotalHours = i % 2 == 0 ? 8m : 9m,
                    Amount = i % 2 == 0 ? 9600000m : 11100000m
                });
                fuelRows.Add(new FuelOperation
                {
                    OperationDate = date, DeviceCode = devices[i % devices.Length].Code,
                    FuelType = fuelTypesForSeed[i % fuelTypesForSeed.Length],
                    Purchase = 0m, Consumption = 35m + (i % 18)
                });
            }
        }
        db.WeightOperations.AddRange(weightRows);
        db.HourOperations.AddRange(hourRows);
        db.FuelOperations.AddRange(fuelRows);
        db.FuelPurchases.AddRange(
            new FuelPurchase { OperationDate = new DateOnly(2026, 1, 1), FuelType = fuelTypesForSeed[0], Quantity = 5000m, UnitPrice = 30000m, TotalAmount = 150000000m, Supplier = "شرکت نفت - داده آزمایشی", Notes = "شارژ اولیه مخزن آزمایشی" },
            new FuelPurchase { OperationDate = new DateOnly(2026, 1, 1), FuelType = fuelTypesForSeed[1], Quantity = 3000m, UnitPrice = 30000m, TotalAmount = 90000000m, Supplier = "جایگاه خاص - داده آزمایشی", Notes = "شارژ اولیه مخزن آزمایشی" },
            new FuelPurchase { OperationDate = new DateOnly(2026, 1, 1), FuelType = fuelTypesForSeed[2], Quantity = 3000m, UnitPrice = 30000m, TotalAmount = 90000000m, Supplier = "بازار آزاد - داده آزمایشی", Notes = "شارژ اولیه مخزن آزمایشی" });
        db.FinancialTransactions.AddRange(
            new FinancialTransaction { TransactionDate = new DateOnly(2026, 1, 1), Direction = "expense", Category = "خرید سوخت آزمایشی", Amount = 150000000m, Party = "شرکت نفت", Description = "ثبت نمونه برای آزمایش حسابداری" },
            new FinancialTransaction { TransactionDate = new DateOnly(2026, 1, 1), Direction = "expense", Category = "خرید سوخت آزمایشی", Amount = 90000000m, Party = "جایگاه خاص", Description = "ثبت نمونه برای آزمایش حسابداری" },
            new FinancialTransaction { TransactionDate = new DateOnly(2026, 1, 1), Direction = "expense", Category = "خرید سوخت آزمایشی", Amount = 90000000m, Party = "بازار آزاد", Description = "ثبت نمونه برای آزمایش حسابداری" });
        await db.SaveChangesAsync();
    }

    var username = app.Configuration["IRP_ADMIN_USERNAME"];
    var password = app.Configuration["IRP_ADMIN_PASSWORD"];
    if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password) && !await db.Users.AnyAsync()) {
        var user = new AppUser { Username = username.Trim(), Role = "Admin" };
        user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>().HashPassword(user, password);
        db.Users.Add(user); await db.SaveChangesAsync();
    }
    if (!await db.OperationAuditEntries.AnyAsync())
    {
        var legacyEvents = new List<OperationAuditEntry>();
        foreach (var x in await db.WeightOperations.AsNoTracking().ToListAsync())
            legacyEvents.Add(OperationAudit.Create("weight", x.Id, "legacy", "system", null,
                new { x.OperationDate, x.DeviceCode, x.BaseName, x.BaseCategoryName, x.WorkGroup, x.Weight, x.Services, x.UnitRate, x.Amount, x.SourceReference }, x.CreatedAtUtc));
        foreach (var x in await db.HourOperations.AsNoTracking().ToListAsync())
            legacyEvents.Add(OperationAudit.Create("hours", x.Id, "legacy", "system", null,
                new { x.OperationDate, x.DeviceCode, x.RegularHours, x.OvertimeHours, x.Amount }, x.CreatedAtUtc));
        foreach (var x in await db.FuelOperations.AsNoTracking().ToListAsync())
            legacyEvents.Add(OperationAudit.Create("fuel", x.Id, "legacy", "system", null,
                new { x.OperationDate, x.DeviceCode, x.Purchase, x.Consumption }, x.CreatedAtUtc));
        if (legacyEvents.Count > 0)
        {
            db.OperationAuditEntries.AddRange(legacyEvents);
            await db.SaveChangesAsync();
        }
    }
}

app.MapGet("/health", () => Results.Ok(new { status = "alive", service = "IRP API" }));
app.MapGet("/health/ready", async (IrpDb db, CancellationToken cancellationToken) =>
{
    try
    {
        var connected = await db.Database.CanConnectAsync(cancellationToken);
        return connected
            ? Results.Ok(new { status = "ready", database = "connected" })
            : Results.Json(new { status = "not_ready", database = "unavailable" }, statusCode: 503);
    }
    catch
    {
        return Results.Json(new { status = "not_ready", database = "unavailable" }, statusCode: 503);
    }
});
app.MapPost("/api/auth/login", async (LoginInput input, IrpDb db, IPasswordHasher<AppUser> hasher, IConfiguration cfg) => {
    if (cfg.GetValue<bool>("IRP_PREVIEW_AUTH_BYPASS"))
        return Results.Json(new { message = "ورود در حالت آزمایشی غیرفعال است." }, statusCode: StatusCodes.Status403Forbidden);
    if (input is null || string.IsNullOrWhiteSpace(input.Username) || string.IsNullOrEmpty(input.Password))
        return Results.Unauthorized();
    var username = input.Username.Trim();
    var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Username == username && x.IsActive);
    if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed) return Results.Unauthorized();
    var now = DateTime.UtcNow; var expires = now.AddHours(8);
    var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.Username), new Claim(ClaimTypes.Role, user.Role) };
    var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg["Jwt:SigningKey"]!));
    var token = new JwtSecurityToken(cfg["Jwt:Issuer"], cfg["Jwt:Audience"], claims, now, expires, new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
    return Results.Ok(new TokenOutput(new JwtSecurityTokenHandler().WriteToken(token), user.Username, user.Role, expires));
});

app.MapGet("/api/auth/preview-status", (IConfiguration cfg) =>
    Results.Ok(new { enabled = cfg.GetValue<bool>("IRP_PREVIEW_AUTH_BYPASS") })
).AllowAnonymous();

var api = app.MapGroup("/api").RequireAuthorization();

api.MapGet("/diagnostics/recent", (int? take) =>
{
    var count = Math.Clamp(take ?? 100, 1, 500);
    return Results.Ok(new
    {
        generatedAtUtc = DateTimeOffset.UtcNow,
        samples = IrpDiagnostics.Recent(count),
        totals = IrpDiagnostics.Snapshot()
    });
}).RequireAuthorization();

api.MapGet("/diagnostics/benchmark", async (IrpDb db, CancellationToken cancellationToken) =>
{
    var results = new List<long>();
    var connection = db.Database.GetDbConnection();
    var wasOpen = connection.State == System.Data.ConnectionState.Open;
    try
    {
        if (!wasOpen) await connection.OpenAsync(cancellationToken);
        for (var i = 0; i < 5; i++)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            var sw = Stopwatch.StartNew();
            await command.ExecuteScalarAsync(cancellationToken);
            sw.Stop();
            results.Add(sw.ElapsedMilliseconds);
        }
        var ordered = results.OrderBy(x => x).ToArray();
        return Results.Ok(new
        {
            database = "ok",
            samples = results,
            minMs = ordered[0],
            medianMs = ordered[ordered.Length / 2],
            maxMs = ordered[^1],
            measuredAtUtc = DateTimeOffset.UtcNow
        });
    }
    catch (Exception ex)
    {
        return Results.Problem(
            title: "Database benchmark failed",
            detail: "Database connectivity or command execution failed. Check server logs using the request timestamp.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    finally
    {
        if (!wasOpen && connection.State == System.Data.ConnectionState.Open)
            await connection.CloseAsync();
    }
}).RequireAuthorization();

api.MapGet("/users", async (IrpDb db) =>
    await db.Users.AsNoTracking().OrderBy(x => x.Username)
        .Select(x => new { x.Id, x.Username, x.Role, x.IsActive }).ToListAsync()
).RequireAuthorization("Admin");

api.MapPost("/users", async (UserCreateInput input, IrpDb db, IPasswordHasher<AppUser> hasher) =>
{
    var username = input.Username?.Trim();
    var role = input.Role?.Trim();
    if (string.IsNullOrWhiteSpace(username) || username.Length > 80 || username.Any(char.IsWhiteSpace))
        return Results.BadRequest("نام کاربری باید ۱ تا ۸۰ نویسه و بدون فاصله باشد.");
    if (input.Password is null || input.Password.Length < 10)
        return Results.BadRequest("رمز عبور باید حداقل ۱۰ نویسه باشد.");
    if (role is not ("Admin" or "Manager" or "Operator" or "Viewer"))
        return Results.BadRequest("نقش کاربر معتبر نیست.");
    if (await db.Users.AnyAsync(x => x.Username == username))
        return Results.Conflict("این نام کاربری قبلاً ثبت شده است.");
    var user = new AppUser { Username = username, Role = role, IsActive = true };
    user.PasswordHash = hasher.HashPassword(user, input.Password);
    db.Users.Add(user);
    await db.SaveChangesAsync();
    return Results.Created($"/api/users/{user.Id}", new { user.Id, user.Username, user.Role, user.IsActive });
}).RequireAuthorization("Admin");

api.MapPut("/users/{id:int}", async (int id, UserUpdateInput input, IrpDb db, ClaimsPrincipal principal) =>
{
    var user = await db.Users.SingleOrDefaultAsync(x => x.Id == id);
    if (user is null) return Results.NotFound();
    var username = input.Username?.Trim();
    var role = input.Role?.Trim();
    if (string.IsNullOrWhiteSpace(username) || username.Length > 80 || username.Any(char.IsWhiteSpace))
        return Results.BadRequest("نام کاربری باید ۱ تا ۸۰ نویسه و بدون فاصله باشد.");
    if (role is not ("Admin" or "Manager" or "Operator" or "Viewer"))
        return Results.BadRequest("نقش کاربر معتبر نیست.");
    if (await db.Users.AnyAsync(x => x.Id != id && x.Username == username))
        return Results.Conflict("این نام کاربری قبلاً ثبت شده است.");
    if (user.Role == "Admin" && role != "Admin" && user.IsActive &&
        await db.Users.CountAsync(x => x.IsActive && x.Role == "Admin") <= 1)
        return Results.Conflict("حداقل یک مدیر فعال باید در سامانه باقی بماند.");
    user.Username = username;
    user.Role = role;
    await db.SaveChangesAsync();
    return Results.Ok(new { user.Id, user.Username, user.Role, user.IsActive });
}).RequireAuthorization("Admin");

api.MapPut("/users/{id:int}/status", async (int id, UserStatusInput input, IrpDb db, ClaimsPrincipal principal) =>
{
    var user = await db.Users.SingleOrDefaultAsync(x => x.Id == id);
    if (user is null) return Results.NotFound();
    var currentId = int.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var parsed) ? parsed : 0;
    if (!input.IsActive && currentId == id)
        return Results.BadRequest("امکان غیرفعال‌کردن حساب کاربری خودتان وجود ندارد.");
    if (!input.IsActive && user.Role == "Admin" &&
        await db.Users.CountAsync(x => x.IsActive && x.Role == "Admin") <= 1)
        return Results.Conflict("حداقل یک مدیر فعال باید در سامانه باقی بماند.");
    user.IsActive = input.IsActive;
    await db.SaveChangesAsync();
    return Results.Ok(new { user.Id, user.Username, user.Role, user.IsActive });
}).RequireAuthorization("Admin");

api.MapPost("/users/{id:int}/password", async (int id, UserResetPasswordInput input, IrpDb db, IPasswordHasher<AppUser> hasher) =>
{
    if (input.NewPassword is null || input.NewPassword.Length < 10)
        return Results.BadRequest("رمز عبور باید حداقل ۱۰ نویسه باشد.");
    var user = await db.Users.SingleOrDefaultAsync(x => x.Id == id);
    if (user is null) return Results.NotFound();
    user.PasswordHash = hasher.HashPassword(user, input.NewPassword);
    await db.SaveChangesAsync();
    return Results.NoContent();
}).RequireAuthorization("Admin");

api.MapPost("/auth/change-password", async (UserPasswordInput input, IrpDb db, IPasswordHasher<AppUser> hasher, ClaimsPrincipal principal) =>
{
    var id = int.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var parsed) ? parsed : 0;
    var user = await db.Users.SingleOrDefaultAsync(x => x.Id == id && x.IsActive);
    if (user is null) return Results.Unauthorized();
    if (input.NewPassword is null || input.NewPassword.Length < 10)
        return Results.BadRequest("رمز عبور جدید باید حداقل ۱۰ نویسه باشد.");
    if (hasher.VerifyHashedPassword(user, user.PasswordHash, input.CurrentPassword) == PasswordVerificationResult.Failed)
        return Results.BadRequest("رمز عبور فعلی صحیح نیست.");
    user.PasswordHash = hasher.HashPassword(user, input.NewPassword);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

api.MapGet("/admin/backup", async (IrpDb db) =>
{
    var backup = new
    {
        format = "arya-json-backup-v1",
        createdAtUtc = DateTime.UtcNow,
        settings = await db.CompanySettings.AsNoTracking().ToListAsync(),
        contractors = await db.Contractors.AsNoTracking().ToListAsync(),
        contractorStatusHistories = await db.ContractorStatusHistories.AsNoTracking().ToListAsync(),
        devices = await db.Devices.AsNoTracking().ToListAsync(),
        rates = await db.Rates.AsNoTracking().ToListAsync(),
        weightOperations = await db.WeightOperations.AsNoTracking().ToListAsync(),
        hourOperations = await db.HourOperations.AsNoTracking().ToListAsync(),
        fuelOperations = await db.FuelOperations.AsNoTracking().ToListAsync(),
        fuelPurchases = await db.FuelPurchases.AsNoTracking().ToListAsync(),
        fuelTypes = await db.FuelTypes.AsNoTracking().ToListAsync(),
        financialTransactions = await db.FinancialTransactions.AsNoTracking().ToListAsync(),
        pellas = await db.Pellas.AsNoTracking().ToListAsync(),
        baseCategories = await db.BaseCategories.AsNoTracking().ToListAsync(),
        baseMappings = await db.BaseMappings.AsNoTracking().ToListAsync(),
        rawScaleRecords = await db.RawScaleRecords.AsNoTracking().ToListAsync(),
        users = await db.Users.AsNoTracking().Select(x => new { x.Id, x.Username, x.Role, x.IsActive }).ToListAsync()
    };
    var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(backup, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    return Results.File(bytes, "application/json; charset=utf-8", $"Arya-Backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
}).RequireAuthorization("Admin");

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

api.MapGet("/contractors", async (IrpDb db) => await db.Contractors.AsNoTracking().OrderBy(x => x.Name).Select(x=>new { x.Id,x.Name,x.Address,x.Phone,x.NationalId,x.BankName,x.AccountNumber,x.Iban,x.ContractStartDate,x.ContractEndDate,x.IsActive,canDelete=!db.Devices.Where(d=>d.ContractorId==x.Id).Any(d=>db.WeightOperations.Any(o=>o.DeviceCode==d.Code)||db.HourOperations.Any(o=>o.DeviceCode==d.Code)||db.FuelOperations.Any(o=>o.DeviceCode==d.Code)||db.RawScaleRecords.Any(o=>o.CarrierDeviceCode==d.Code||o.LoadingDeviceCode==d.Code)) }).ToListAsync());
api.MapPost("/contractors", async (ContractorInput input, IrpDb db) => {
    var error = ValidateContractor(input);
    if (error is not null) return Results.BadRequest(error);
    var start = input.ContractStartDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
    var entity = new Contractor { Name = input.Name.Trim(), Address = Clean(input.Address), Phone = Clean(input.Phone), NationalId = Clean(input.NationalId), BankName = Clean(input.BankName), AccountNumber = Clean(input.AccountNumber), Iban = NormalizeIban(input.Iban), ContractStartDate = input.ContractStartDate, ContractEndDate = input.ContractEndDate, IsActive = true };
    db.Contractors.Add(entity);
    try {
        await db.SaveChangesAsync();
        db.ContractorStatusHistories.Add(new ContractorStatusHistory { ContractorId = entity.Id, IsActive = true, EffectiveFrom = start });
        await db.SaveChangesAsync();
    } catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED"); return Results.Conflict("این پیمانکار قبلاً ثبت شده یا اطلاعات ثبت‌شده نامعتبر است."); }
    return Results.Created($"/api/contractors/{entity.Id}", entity);
});
api.MapPut("/contractors/{id:int}", async (int id, ContractorInput input, IrpDb db) => {
    var error = ValidateContractor(input);
    if (error is not null) return Results.BadRequest(error);
    var entity = await db.Contractors.SingleOrDefaultAsync(x => x.Id == id);
    if (entity is null) return Results.NotFound();
    entity.Name = input.Name.Trim(); entity.Address = Clean(input.Address); entity.Phone = Clean(input.Phone);
    entity.NationalId = Clean(input.NationalId); entity.BankName = Clean(input.BankName); entity.AccountNumber = Clean(input.AccountNumber);
    entity.Iban = NormalizeIban(input.Iban); entity.ContractStartDate = input.ContractStartDate; entity.ContractEndDate = input.ContractEndDate;
    try { await db.SaveChangesAsync(); }
    catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED"); return Results.Conflict("نام پیمانکار یا اطلاعات ثبت‌شده تکراری/نامعتبر است."); }
    return Results.Ok(entity);
});
api.MapPut("/contractors/{id:int}/status", async (int id, ContractorStatusInput input, IrpDb db) => {
    var entity = await db.Contractors.SingleOrDefaultAsync(x => x.Id == id);
    if (entity is null) return Results.NotFound();
    if (entity.ContractStartDate is DateOnly start && input.EffectiveFrom < start) return Results.BadRequest("تاریخ تغییر وضعیت نمی‌تواند قبل از شروع قرارداد باشد.");
    if (entity.ContractEndDate is DateOnly end && input.EffectiveFrom > end) return Results.BadRequest("تاریخ تغییر وضعیت نمی‌تواند بعد از پایان قرارداد باشد.");
    var sameDay = await db.ContractorStatusHistories.FirstOrDefaultAsync(x => x.ContractorId == id && x.EffectiveFrom == input.EffectiveFrom);
    if (sameDay is null) db.ContractorStatusHistories.Add(new ContractorStatusHistory { ContractorId = id, IsActive = input.IsActive, EffectiveFrom = input.EffectiveFrom });
    else sameDay.IsActive = input.IsActive;
    var today = DateOnly.FromDateTime(DateTime.UtcNow);
    var current = await db.ContractorStatusHistories.Where(x => x.ContractorId == id && x.EffectiveFrom <= today).OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Id).FirstOrDefaultAsync();
    entity.IsActive = current?.IsActive ?? input.IsActive;
    await db.SaveChangesAsync();
    return Results.Ok(new { entity.Id, entity.IsActive, input.EffectiveFrom });
});
api.MapGet("/contractors/{id:int}/status-history", async (int id, IrpDb db) => {
    if (!await db.Contractors.AnyAsync(x => x.Id == id)) return Results.NotFound();
    return Results.Ok(await db.ContractorStatusHistories.AsNoTracking().Where(x => x.ContractorId == id).OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Id).ToListAsync());
});
api.MapDelete("/contractors/{id:int}", async (int id, IrpDb db) => {
    var entity=await db.Contractors.SingleOrDefaultAsync(x=>x.Id==id); if(entity is null)return Results.NotFound();
    var assignedCodes=await db.Devices.Where(x=>x.ContractorId==id).Select(x=>x.Code).ToListAsync();
    if(await db.WeightOperations.AnyAsync(x=>assignedCodes.Contains(x.DeviceCode))||await db.HourOperations.AnyAsync(x=>assignedCodes.Contains(x.DeviceCode))||await db.FuelOperations.AnyAsync(x=>assignedCodes.Contains(x.DeviceCode))||await db.RawScaleRecords.AnyAsync(x=>assignedCodes.Contains(x.CarrierDeviceCode)||assignedCodes.Contains(x.LoadingDeviceCode)))return Results.Conflict("این پیمانکار از طریق دستگاه‌های متصل سابقه عملیات دارد؛ حذف مجاز نیست و باید غیرفعال شود.");
    var assignedDevices=await db.Devices.Where(x=>x.ContractorId==id).ToListAsync();
    foreach(var device in assignedDevices)device.ContractorId=null;
    if(await db.ContractorStatusHistories.AnyAsync(x=>x.ContractorId==id))db.ContractorStatusHistories.RemoveRange(db.ContractorStatusHistories.Where(x=>x.ContractorId==id));
    db.Contractors.Remove(entity);await db.SaveChangesAsync();return Results.NoContent();
});
api.MapGet("/devices", async (IrpDb db) => await db.Devices.AsNoTracking().OrderBy(x => x.Code).Select(x => new { x.Id, x.Code, x.Name, x.Type, x.WorkRole, x.ContractorId, x.OwnerName, x.IdentityMode, x.LicensePlate, x.LicensePlateNormalized, x.IsActive, canDelete=!db.WeightOperations.Any(o=>o.DeviceCode==x.Code)&&!db.HourOperations.Any(o=>o.DeviceCode==x.Code)&&!db.FuelOperations.Any(o=>o.DeviceCode==x.Code)&&!db.RawScaleRecords.Any(o=>o.CarrierDeviceCode==x.Code||o.LoadingDeviceCode==x.Code), contractor = x.Contractor == null ? null : new { x.Contractor.Name } }).ToListAsync());
api.MapPost("/devices", async (DeviceInput input, IrpDb db) => {
    var code = input.Code?.Trim();
    var mode = (input.IdentityMode ?? "name").Trim().ToLowerInvariant();
    var plate = input.LicensePlate?.Trim();
    if (string.IsNullOrWhiteSpace(code)) return Results.BadRequest("کد دستگاه الزامی است.");
    if (mode is not ("name" or "plate")) return Results.BadRequest("روش شناسایی دستگاه معتبر نیست.");
    if (mode == "name" && string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("نام یا مدل دستگاه الزامی است.");
    if (mode == "plate" && string.IsNullOrWhiteSpace(plate)) return Results.BadRequest("برای روش شناسایی با پلاک، شماره پلاک الزامی است.");
    if (input.ContractorId is int cid && !await db.Contractors.AnyAsync(x => x.Id == cid)) return Results.BadRequest("پیمانکار معتبر نیست.");
    if (input.OwnerName?.Trim().Length > 200) return Results.BadRequest("نام مالک حداکثر ۲۰۰ نویسه باشد.");
    if (input.OwnerName?.Trim().Length > 200) return Results.BadRequest("نام مالک حداکثر ۲۰۰ نویسه باشد.");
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
        OwnerName = string.IsNullOrWhiteSpace(input.OwnerName) ? null : input.OwnerName.Trim(),
        IdentityMode = mode,
        LicensePlate = mode == "plate" ? plate : null,
        LicensePlateNormalized = normalizedPlate
    };
    db.Devices.Add(entity);
    try { await db.SaveChangesAsync(); }
    catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED"); return Results.Conflict("کد دستگاه یا شماره پلاک تکراری است؛ اطلاعات را بررسی کنید."); }
    return Results.Created($"/api/devices/{entity.Id}", entity);
});
api.MapPut("/devices/{id:int}", async (int id, DeviceInput input, IrpDb db) => {
    var entity = await db.Devices.SingleOrDefaultAsync(x => x.Id == id);
    if (entity is null) return Results.NotFound();
    var code = input.Code?.Trim(); var mode = (input.IdentityMode ?? "name").Trim().ToLowerInvariant(); var plate = input.LicensePlate?.Trim();
    if(entity.Code!=code && (await db.WeightOperations.AnyAsync(x=>x.DeviceCode==entity.Code)||await db.HourOperations.AnyAsync(x=>x.DeviceCode==entity.Code)||await db.FuelOperations.AnyAsync(x=>x.DeviceCode==entity.Code)||await db.RawScaleRecords.AnyAsync(x=>x.CarrierDeviceCode==entity.Code||x.LoadingDeviceCode==entity.Code)))return Results.Conflict("کد دستگاه دارای سابقه عملیات است و برای حفظ سوابق قابل تغییر نیست.");
    if (string.IsNullOrWhiteSpace(code) || mode is not ("name" or "plate") || (mode == "name" && string.IsNullOrWhiteSpace(input.Name)) || (mode == "plate" && string.IsNullOrWhiteSpace(plate))) return Results.BadRequest("اطلاعات شناسایی دستگاه کامل نیست.");
    if (input.ContractorId is int cid && !await db.Contractors.AnyAsync(x => x.Id == cid)) return Results.BadRequest("پیمانکار معتبر نیست.");
    var normalized = mode == "plate" ? DevicePlateNormalizer.Normalize(plate!) : null;
    if (await db.Devices.AnyAsync(x => x.Id != id && x.Code == code)) return Results.Conflict("کد دستگاه تکراری است.");
    if (normalized is not null && await db.Devices.AnyAsync(x => x.Id != id && x.LicensePlateNormalized == normalized)) return Results.Conflict("شماره پلاک تکراری است.");
    entity.Code=code; entity.Name=string.IsNullOrWhiteSpace(input.Name)?plate!:input.Name.Trim(); entity.Type=input.Type.Trim(); entity.WorkRole=input.WorkRole.Trim(); entity.ContractorId=input.ContractorId; entity.OwnerName=string.IsNullOrWhiteSpace(input.OwnerName)?null:input.OwnerName.Trim(); entity.IdentityMode=mode; entity.LicensePlate=mode=="plate"?plate:null; entity.LicensePlateNormalized=normalized;
    try { await db.SaveChangesAsync(); } catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED"); return Results.Conflict("کد یا پلاک تکراری است."); }
    return Results.Ok(entity);
});
api.MapPut("/devices/{id:int}/status", async (int id, DeviceStatusInput input, IrpDb db) => {
    var entity=await db.Devices.SingleOrDefaultAsync(x=>x.Id==id); if(entity is null)return Results.NotFound();
    entity.IsActive=input.IsActive; await db.SaveChangesAsync(); return Results.Ok(new {entity.Id,entity.IsActive});
});
api.MapDelete("/devices/{id:int}", async (int id, IrpDb db) => {
    var entity=await db.Devices.SingleOrDefaultAsync(x=>x.Id==id); if(entity is null)return Results.NotFound();
    var used=await db.WeightOperations.AnyAsync(x=>x.DeviceCode==entity.Code)||await db.HourOperations.AnyAsync(x=>x.DeviceCode==entity.Code)||await db.FuelOperations.AnyAsync(x=>x.DeviceCode==entity.Code)||await db.RawScaleRecords.AnyAsync(x=>x.CarrierDeviceCode==entity.Code||x.LoadingDeviceCode==entity.Code);
    if(used)return Results.Conflict("این دستگاه سابقه کارکرد دارد؛ حذف مجاز نیست و باید غیرفعال شود.");
    db.Rates.RemoveRange(db.Rates.Where(x=>x.DeviceCode==entity.Code));
    db.Devices.Remove(entity); await db.SaveChangesAsync(); return Results.NoContent();
});
static string? ValidateRateInput(RateInput input)
{
    if (input.Amount < 0 || input.RegularHours < 0) return "مبلغ و ساعت موظفی نمی‌توانند منفی باشند.";
    if (input.IdentifierType is not ("دسته‌بندی" or "نوع دستگاه" or "نوع کارکرد")) return "نوع شناسه تعرفه معتبر نیست.";
    if (string.IsNullOrWhiteSpace(input.IdentifierValue)) return "شناسه تعرفه الزامی است.";
    if (input.IdentifierType == "دسته‌بندی" && input.RateType is not ("بارکننده" or "بارگیرنده")) return "برای شناسه دسته‌بندی، نوع تعرفه باید بارکننده یا بارگیرنده باشد.";
    if (input.IdentifierType != "دسته‌بندی" && input.RateType is not ("موظفی" or "اضافه‌کاری")) return "برای تعرفه ساعتی، نوع تعرفه باید موظفی یا اضافه‌کاری باشد.";
    if (input.IdentifierType == "دسته‌بندی" && input.RegularHours != 0) return "ساعت موظفی فقط برای تعرفه‌های ساعتی قابل ثبت است.";
    if (input.IdentifierType != "دسته‌بندی" && input.RateType == "موظفی" && input.RegularHours <= 0) return "برای تعرفه موظفی، تعداد ساعات موظفی روزانه باید بیشتر از صفر باشد.";
    if (input.RateType == "اضافه‌کاری" && input.RegularHours != 0) return "برای تعرفه اضافه‌کاری، ساعت موظفی باید صفر باشد.";
    return null;
}
static async Task<Rate?> FindCategoryRateAsync(IrpDb db, DateOnly date, string category, string role, string deviceCode)
{
    if (string.IsNullOrWhiteSpace(category) || role is not ("بارکننده" or "بارگیرنده")) return null;
    return await db.Rates.AsNoTracking().Where(x => x.EffectiveDate <= date && x.IdentifierType == "دسته‌بندی" &&
        x.IdentifierValue == category && x.RateType == role && (x.DeviceCode == deviceCode || x.DeviceCode == ""))
        .OrderByDescending(x => x.DeviceCode == deviceCode).ThenByDescending(x => x.EffectiveDate).FirstOrDefaultAsync();
}
static async Task<IResult> SaveRateAsync(RateInput input, int? id, IrpDb db)
{
    var error = ValidateRateInput(input);
    if (error is not null) return Results.BadRequest(error);
    var deviceCode = input.DeviceCode?.Trim() ?? "";
    if (deviceCode.Length > 0 && !await db.Devices.AnyAsync(x => x.Code == deviceCode)) return Results.BadRequest("کد دستگاه در فهرست دستگاه‌ها وجود ندارد.");
    if (input.IdentifierType == "دسته‌بندی" && !await db.BaseCategories.AnyAsync(x => x.Name == input.IdentifierValue.Trim() && x.IsActive)) return Results.BadRequest("دسته‌بندی انتخاب‌شده فعال نیست یا وجود ندارد.");
    if (input.IdentifierType == "نوع دستگاه" && !await db.Devices.AnyAsync(x => x.Type == input.IdentifierValue.Trim())) return Results.BadRequest("نوع دستگاه انتخاب‌شده در فهرست دستگاه‌ها وجود ندارد.");
    if (input.IdentifierType == "نوع کارکرد" && !await db.HourOperations.AnyAsync(x => x.WorkType == input.IdentifierValue.Trim())) return Results.BadRequest("نوع کارکرد انتخاب‌شده در سوابق ساعات کارکرد وجود ندارد.");
    var settings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    var storedAmount = settings.CurrencyUnit == "toman" ? input.Amount * 10m : input.Amount;
    var entity = id is int rateId ? await db.Rates.SingleOrDefaultAsync(x => x.Id == rateId) : new Rate();
    if (entity is null) return Results.NotFound();
    if (id is not null)
    {
        var used = entity.DeviceCode == ""
            ? await db.WeightOperations.AnyAsync(x => x.OperationDate >= entity.EffectiveDate) || await db.HourOperations.AnyAsync(x => x.OperationDate >= entity.EffectiveDate)
            : await db.WeightOperations.AnyAsync(x => (x.DeviceCode == entity.DeviceCode || x.LoadingDeviceCode == entity.DeviceCode) && x.OperationDate >= entity.EffectiveDate) || await db.HourOperations.AnyAsync(x => x.DeviceCode == entity.DeviceCode && x.OperationDate >= entity.EffectiveDate);
        if (used) return Results.Conflict("این تعرفه در سوابق کارکرد قابل استفاده بوده است؛ برای تغییر نرخ، یک تعرفه جدید با تاریخ اعتبار جدید ثبت کنید.");
    }
    entity.EffectiveDate=input.EffectiveDate; entity.IdentifierType=input.IdentifierType; entity.IdentifierValue=input.IdentifierValue.Trim();
    entity.DeviceCode=deviceCode; entity.RateType=input.RateType; entity.RegularHours=input.RegularHours; entity.Amount=storedAmount;
    if (await db.Rates.AnyAsync(x => x.Id != entity.Id && x.EffectiveDate == entity.EffectiveDate && x.IdentifierType == entity.IdentifierType && x.IdentifierValue == entity.IdentifierValue && x.DeviceCode == entity.DeviceCode && x.RateType == entity.RateType))
        return Results.Conflict("برای همین تاریخ، شناسه، کد دستگاه و نوع تعرفه قبلاً نرخ ثبت شده است.");
    if (id is null) db.Rates.Add(entity);
    await db.SaveChangesAsync();
    return id is null ? Results.Created($"/api/rates/{entity.Id}", entity) : Results.Ok(entity);
}
api.MapPost("/rates", (RateInput input, IrpDb db) => SaveRateAsync(input, null, db));
api.MapGet("/rates", async (IrpDb db) => await db.Rates.AsNoTracking().OrderByDescending(x => x.EffectiveDate).ThenBy(x => x.IdentifierType).ThenBy(x => x.IdentifierValue).ToListAsync());
api.MapPut("/rates/{id:int}", (int id, RateInput input, IrpDb db) => SaveRateAsync(input, id, db));
api.MapDelete("/rates/{id:int}", async (int id, IrpDb db) => {
    var entity=await db.Rates.SingleOrDefaultAsync(x=>x.Id==id); if(entity is null)return Results.NotFound();
    var later=entity.DeviceCode==""
      ? await db.WeightOperations.AnyAsync(x=>x.OperationDate>=entity.EffectiveDate)||await db.HourOperations.AnyAsync(x=>x.OperationDate>=entity.EffectiveDate)
      : await db.WeightOperations.AnyAsync(x=>(x.DeviceCode==entity.DeviceCode||x.LoadingDeviceCode==entity.DeviceCode)&&x.OperationDate>=entity.EffectiveDate)||await db.HourOperations.AnyAsync(x=>x.DeviceCode==entity.DeviceCode&&x.OperationDate>=entity.EffectiveDate);
    if(later)return Results.Conflict("این تعرفه ممکن است در محاسبه کارکردهای ثبت‌شده استفاده شده باشد؛ حذف مجاز نیست.");
    db.Rates.Remove(entity); await db.SaveChangesAsync(); return Results.NoContent();
});

api.MapPost("/operations/weight", async (WeightInput input, IrpDb db, ClaimsPrincipal principal) => {
    var device=await db.Devices.Include(x=>x.Contractor).SingleOrDefaultAsync(x=>x.Code==input.DeviceCode&&x.IsActive);
    if(device is null)return Results.BadRequest("دستگاه فعال با این کد یافت نشد.");
    if(device.Contractor is not null&&!await ContractorAllowsOperationAsync(db,device.Contractor,input.OperationDate))return Results.BadRequest("پیمانکار این دستگاه در تاریخ انتخاب‌شده فعال نیست یا قرارداد او اعتبار ندارد.");
    var cargo=input.CargoType?.Trim()??"";var origin=input.Origin?.Trim()??"";var pella=input.Pella?.Trim()??"";var destination=input.Destination?.Trim()??"";
    if(new[]{cargo,origin,pella,destination}.Any(string.IsNullOrWhiteSpace))return Results.BadRequest("نوع بار، مبدأ، پله و مقصد برای تعیین دسته‌بندی الزامی هستند.");
    var mappingKey=ScaleMatchKey(cargo,origin,pella,destination);
    var mapping=await db.BaseMappings.SingleOrDefaultAsync(x=>x.MatchKey==mappingKey);
    if(mapping?.BaseCategoryId is not int categoryId)return Results.BadRequest("برای ترکیب نوع بار، مبدأ، پله و مقصد انتخاب‌شده هنوز دسته‌بندی تعریف نشده است.");
    var category=await db.BaseCategories.Where(x=>x.Id==categoryId&&x.IsActive).Select(x=>x.Name).FirstOrDefaultAsync();
    if(string.IsNullOrWhiteSpace(category))return Results.BadRequest("دسته‌بندی این ترکیب غیرفعال است؛ دسته‌بندی فعال دیگری تخصیص دهید.");
    var rate=await FindCategoryRateAsync(db,input.OperationDate,category,device.WorkRole,device.Code);
    if(rate is null)return Results.BadRequest($"تعرفه دسته‌بندی «{category}» برای نقش «{device.WorkRole}» و دستگاه «{device.Code}» ثبت نشده است.");
    if(input.Weight<0||input.Services<0)return Results.BadRequest("وزن یا خدمات معتبر نیست.");
    var settings=await db.CompanySettings.AsNoTracking().SingleAsync(x=>x.Id==1);
    var weight=settings.WeightUnit=="kg"?input.Weight/1000m:input.Weight;
    var entity=new WeightOperation{OperationDate=input.OperationDate,OperationTime=input.OperationTime,DeviceCode=input.DeviceCode,BaseName="",BaseCategoryName=category,WorkGroup=cargo,CargoType=cargo,Origin=origin,Pella=pella,Destination=destination,Weight=weight,Services=input.Services,UnitRate=rate.Amount,Amount=weight*rate.Amount,SourceReference=input.SourceReference};
    db.WeightOperations.Add(entity);await db.SaveChangesAsync();
    db.OperationAuditEntries.Add(OperationAudit.Create("weight",entity.Id,"create",principal.Identity?.Name,null,new{entity.OperationDate,entity.OperationTime,entity.DeviceCode,entity.BaseCategoryName,entity.WorkGroup,entity.CargoType,entity.Origin,entity.Pella,entity.Destination,entity.Weight,entity.Services,entity.UnitRate,entity.Amount,entity.SourceReference},entity.CreatedAtUtc));
    await db.SaveChangesAsync();return Results.Created($"/api/operations/weight/{entity.Id}",entity);
});
api.MapPut("/operations/weight/{id:long}", async (long id, WeightInput input, IrpDb db, ClaimsPrincipal principal) => {
    var entity=await db.WeightOperations.SingleOrDefaultAsync(x=>x.Id==id);if(entity is null)return Results.NotFound();
    var device=await db.Devices.Include(x=>x.Contractor).SingleOrDefaultAsync(x=>x.Code==input.DeviceCode);
    if(device is null)return Results.BadRequest("دستگاه یافت نشد.");
    if(device.Contractor is not null&&!await ContractorAllowsOperationAsync(db,device.Contractor,input.OperationDate))return Results.BadRequest("پیمانکار در تاریخ عملیات مجاز نیست.");
    var cargo=input.CargoType?.Trim()??"";var origin=input.Origin?.Trim()??"";var pella=input.Pella?.Trim()??"";var destination=input.Destination?.Trim()??"";
    if(new[]{cargo,origin,pella,destination}.Any(string.IsNullOrWhiteSpace))return Results.BadRequest("نوع بار، مبدأ، پله و مقصد برای تعیین دسته‌بندی الزامی هستند.");
    var mappingKey=ScaleMatchKey(cargo,origin,pella,destination);
    var mapping=await db.BaseMappings.SingleOrDefaultAsync(x=>x.MatchKey==mappingKey);
    if(mapping?.BaseCategoryId is not int categoryId)return Results.BadRequest("برای ترکیب نوع بار، مبدأ، پله و مقصد انتخاب‌شده هنوز دسته‌بندی تعریف نشده است.");
    var category=await db.BaseCategories.Where(x=>x.Id==categoryId&&x.IsActive).Select(x=>x.Name).FirstOrDefaultAsync();
    if(string.IsNullOrWhiteSpace(category))return Results.BadRequest("دسته‌بندی این ترکیب غیرفعال است؛ دسته‌بندی فعال دیگری تخصیص دهید.");
    var rate=await FindCategoryRateAsync(db,input.OperationDate,category,device.WorkRole,device.Code);
    if(rate is null)return Results.BadRequest($"تعرفه دسته‌بندی «{category}» برای نقش «{device.WorkRole}» و دستگاه «{device.Code}» ثبت نشده است.");
    if(input.Weight<0||input.Services<0)return Results.BadRequest("اطلاعات عملیات معتبر نیست.");
    var before=new{entity.OperationDate,entity.OperationTime,entity.DeviceCode,entity.BaseCategoryName,entity.WorkGroup,entity.CargoType,entity.Origin,entity.Pella,entity.Destination,entity.Weight,entity.Services,entity.UnitRate,entity.Amount,entity.SourceReference};
    var settings=await db.CompanySettings.AsNoTracking().SingleAsync(x=>x.Id==1);var weight=settings.WeightUnit=="kg"?input.Weight/1000m:input.Weight;
    entity.OperationDate=input.OperationDate;entity.OperationTime=input.OperationTime;entity.DeviceCode=input.DeviceCode;entity.BaseName="";entity.BaseCategoryName=category;entity.WorkGroup=cargo;entity.CargoType=cargo;entity.Origin=origin;entity.Pella=pella;entity.Destination=destination;entity.Weight=weight;entity.Services=input.Services;entity.UnitRate=rate.Amount;entity.Amount=weight*rate.Amount;entity.SourceReference=input.SourceReference;
    db.OperationAuditEntries.Add(OperationAudit.Create("weight",entity.Id,"update",principal.Identity?.Name,before,new{entity.OperationDate,entity.OperationTime,entity.DeviceCode,entity.BaseCategoryName,entity.WorkGroup,entity.CargoType,entity.Origin,entity.Pella,entity.Destination,entity.Weight,entity.Services,entity.UnitRate,entity.Amount,entity.SourceReference}));
    await db.SaveChangesAsync();return Results.Ok(entity);
});
api.MapDelete("/operations/weight/{id:long}", async (long id, IrpDb db, ClaimsPrincipal principal) => {
    var entity = await db.WeightOperations.SingleOrDefaultAsync(x => x.Id == id);
    if (entity is null) return Results.NotFound();
    db.OperationAuditEntries.Add(OperationAudit.Create("weight", entity.Id, "delete", principal.Identity?.Name,
        new { entity.OperationDate, entity.OperationTime, entity.DeviceCode, entity.BaseName, entity.BaseCategoryName, entity.WorkGroup, entity.CargoType, entity.Origin, entity.Pella, entity.Destination, entity.Weight, entity.Services, entity.UnitRate, entity.Amount, entity.SourceReference }, null));
    db.WeightOperations.Remove(entity);
    await db.SaveChangesAsync();
    return Results.NoContent();
});
api.MapGet("/operations/hours", async (DateOnly? from, DateOnly? to, string? deviceCode, IrpDb db) => {
    var q=db.HourOperations.AsNoTracking();if(from is not null)q=q.Where(x=>x.OperationDate>=from);if(to is not null)q=q.Where(x=>x.OperationDate<=to);if(!string.IsNullOrWhiteSpace(deviceCode))q=q.Where(x=>x.DeviceCode==deviceCode);
    return await q.OrderByDescending(x=>x.OperationDate).ThenByDescending(x=>x.Id).ToListAsync();
});
api.MapPut("/operations/hours/{id:long}", async (long id, HoursInput input, IrpDb db, ClaimsPrincipal principal) => {
    var entity=await db.HourOperations.SingleOrDefaultAsync(x=>x.Id==id);if(entity is null)return Results.NotFound();
    await using var tx=await db.Database.BeginTransactionAsync();
    var device=await db.Devices.Include(x=>x.Contractor).SingleOrDefaultAsync(x=>x.Code==input.DeviceCode);if(device is null)return Results.BadRequest("دستگاه یافت نشد.");
    if(device.Contractor is not null&&!await ContractorAllowsOperationAsync(db,device.Contractor,input.OperationDate))return Results.BadRequest("پیمانکار در تاریخ عملیات مجاز نیست.");
    if(input.BreakHours<0||input.RegularHours<0||input.OvertimeHours<0)return Results.BadRequest("ساعات و توقف نمی‌توانند منفی باشند.");
    if(input.StartTime.HasValue!=input.EndTime.HasValue)return Results.BadRequest("ساعت شروع و پایان باید هر دو وارد شوند.");
    var total=input.RegularHours+input.OvertimeHours;
    if(input.StartTime.HasValue&&input.EndTime.HasValue){var sm=input.StartTime.Value.Hour*60+input.StartTime.Value.Minute;var em=input.EndTime.Value.Hour*60+input.EndTime.Value.Minute;var span=(em-sm+1440)%1440;if(span==0||input.BreakHours>span/60m)return Results.BadRequest("بازه زمانی یا مدت توقف معتبر نیست.");total=span/60m-input.BreakHours;}
    if(total<=0)return Results.BadRequest("مجموع ساعات کارکرد باید بیشتر از صفر باشد.");
    var oldDate=entity.OperationDate;var oldCode=entity.DeviceCode;
    var before=new{entity.OperationDate,entity.DeviceCode,entity.StartTime,entity.EndTime,entity.BreakHours,entity.WorkType,entity.IsApproved,entity.Notes,entity.RegularHours,entity.OvertimeHours,entity.RegularRate,entity.OvertimeRate,entity.Amount};
    entity.OperationDate=input.OperationDate;entity.DeviceCode=input.DeviceCode;entity.RegularHours=0;entity.OvertimeHours=0;entity.TotalHours=total;entity.StartTime=input.StartTime;entity.EndTime=input.EndTime;entity.BreakHours=input.BreakHours;entity.WorkType=input.WorkType?.Trim()??"";entity.IsApproved=input.IsApproved;entity.Notes=input.Notes?.Trim();
    await db.SaveChangesAsync();
    var err=await RecalculateDailyHoursAsync(db,oldDate,oldCode);
    if(err is null)err=await RecalculateDailyHoursAsync(db,input.OperationDate,input.DeviceCode);
    if(err is not null){await tx.RollbackAsync();return Results.BadRequest(err);}
    db.OperationAuditEntries.Add(OperationAudit.Create("hours",entity.Id,"update",principal.Identity?.Name,before,new{entity.OperationDate,entity.DeviceCode,entity.StartTime,entity.EndTime,entity.BreakHours,entity.WorkType,entity.IsApproved,entity.Notes,entity.RegularHours,entity.OvertimeHours,entity.RegularRate,entity.OvertimeRate,entity.Amount}));
    await db.SaveChangesAsync();await tx.CommitAsync();return Results.Ok(entity);
});
api.MapDelete("/operations/hours/{id:long}", async (long id, IrpDb db, ClaimsPrincipal principal) => {
    var entity=await db.HourOperations.SingleOrDefaultAsync(x=>x.Id==id);if(entity is null)return Results.NotFound();
    await using var tx=await db.Database.BeginTransactionAsync();
    var date=entity.OperationDate;var code=entity.DeviceCode;
    db.OperationAuditEntries.Add(OperationAudit.Create("hours",entity.Id,"delete",principal.Identity?.Name,new{entity.OperationDate,entity.DeviceCode,entity.StartTime,entity.EndTime,entity.BreakHours,entity.WorkType,entity.IsApproved,entity.Notes,entity.RegularHours,entity.OvertimeHours,entity.RegularRate,entity.OvertimeRate,entity.Amount},null));
    db.HourOperations.Remove(entity);await db.SaveChangesAsync();
    var err=await RecalculateDailyHoursAsync(db,date,code);if(err is not null){await tx.RollbackAsync();return Results.BadRequest(err);}
    await tx.CommitAsync();return Results.NoContent();
});
api.MapGet("/operations/fuel", async (DateOnly? from, DateOnly? to, string? deviceCode, IrpDb db) =>
{
    var deviceFilter=string.IsNullOrWhiteSpace(deviceCode)?null:deviceCode.Trim();
    return await db.Database.SqlQuery<FuelBalanceRow>($"""
        SELECT f."Id", f."OperationDate", f."DeviceCode", f."FuelType", f."Purchase", f."Consumption",
               ROUND(
                   COALESCE((SELECT SUM(p."Quantity") FROM "FuelPurchases" p
                             WHERE p."FuelType"=f."FuelType" AND p."OperationDate"<=f."OperationDate"),0)
                   - COALESCE((SELECT SUM(c."Consumption") FROM "FuelOperations" c
                               WHERE c."FuelType"=f."FuelType" AND c."OperationDate"<=f."OperationDate"),0),
                   3
               ) AS "Balance"
        FROM "FuelOperations" f
        WHERE f."DeviceCode" = COALESCE({deviceFilter}, f."DeviceCode")
          AND f."OperationDate" >= COALESCE({from}, f."OperationDate")
          AND f."OperationDate" <= COALESCE({to}, f."OperationDate")
        ORDER BY f."OperationDate" DESC, f."Id" DESC
        """).ToListAsync();
});

api.MapPost("/operations/fuel", async (FuelInput input, IrpDb db, ClaimsPrincipal principal) =>
{
    if (input.Consumption <= 0 || input.Purchase < 0)
        return Results.BadRequest("مقدار مصرف باید بیشتر از صفر باشد.");
    var fuelType=input.FuelType?.Trim()??"";
    if(!await db.FuelTypes.AnyAsync(x=>x.Name==fuelType&&x.IsActive))return Results.BadRequest("نوع سوخت تعریف‌شده یا فعال نیست.");
    var stockIn=await db.FuelPurchases.Where(x=>x.FuelType==fuelType).SumAsync(x=>(decimal?)x.Quantity)??0m;
    var stockOut=await db.FuelOperations.Where(x=>x.FuelType==fuelType).SumAsync(x=>(decimal?)x.Consumption)??0m;
    if(stockIn-stockOut<input.Consumption)return Results.BadRequest("موجودی این نوع سوخت در مخزن کافی نیست.");
    var device = await db.Devices.Include(x => x.Contractor).SingleOrDefaultAsync(x => x.Code == input.DeviceCode);
    if (device is null) return Results.BadRequest("دستگاه انتخاب‌شده یافت نشد.");
    if (device.Contractor is not null && !await ContractorAllowsOperationAsync(db, device.Contractor, input.OperationDate))
        return Results.BadRequest("پیمانکار در تاریخ عملیات مجاز نیست.");
    var entity = new FuelOperation { OperationDate = input.OperationDate, DeviceCode = device.Code, Purchase = 0m, Consumption = input.Consumption, FuelType = input.FuelType?.Trim() ?? "سوخت دولتی از شرکت نفت" };
    db.FuelOperations.Add(entity);
    await db.SaveChangesAsync();
    db.OperationAuditEntries.Add(OperationAudit.Create("fuel", entity.Id, "create", principal.Identity?.Name, null,
        new { entity.OperationDate, entity.DeviceCode, entity.FuelType, entity.Purchase, entity.Consumption }, entity.CreatedAtUtc));
    await db.SaveChangesAsync();
    return Results.Created($"/api/operations/fuel/{entity.Id}", entity);
});
api.MapPut("/operations/fuel/{id:long}", async (long id, FuelInput input, IrpDb db, ClaimsPrincipal principal) =>
{
    var entity = await db.FuelOperations.SingleOrDefaultAsync(x => x.Id == id);
    if (entity is null) return Results.NotFound();
    if (input.Consumption <= 0 || input.Purchase < 0)
        return Results.BadRequest("مقدار مصرف باید بیشتر از صفر باشد.");
    var fuelType=input.FuelType?.Trim()??"";
    if(!await db.FuelTypes.AnyAsync(x=>x.Name==fuelType&&x.IsActive))return Results.BadRequest("نوع سوخت تعریف‌شده یا فعال نیست.");
    var stockIn=await db.FuelPurchases.Where(x=>x.FuelType==fuelType).SumAsync(x=>(decimal?)x.Quantity)??0m;
    var stockOut=await db.FuelOperations.Where(x=>x.FuelType==fuelType&&x.Id!=id).SumAsync(x=>(decimal?)x.Consumption)??0m;
    if(stockIn-stockOut<input.Consumption)return Results.BadRequest("موجودی این نوع سوخت در مخزن کافی نیست.");
    var device = await db.Devices.Include(x => x.Contractor).SingleOrDefaultAsync(x => x.Code == input.DeviceCode);
    if (device is null) return Results.BadRequest("دستگاه انتخاب‌شده یافت نشد.");
    if (device.Contractor is not null && !await ContractorAllowsOperationAsync(db, device.Contractor, input.OperationDate))
        return Results.BadRequest("پیمانکار در تاریخ عملیات مجاز نیست.");
    var before = new { entity.OperationDate, entity.DeviceCode, entity.FuelType, entity.Purchase, entity.Consumption };
    entity.OperationDate = input.OperationDate; entity.DeviceCode = device.Code;
    entity.Purchase = 0m; entity.Consumption = input.Consumption; entity.FuelType = input.FuelType?.Trim() ?? "سوخت دولتی از شرکت نفت";
    db.OperationAuditEntries.Add(OperationAudit.Create("fuel", entity.Id, "update", principal.Identity?.Name, before,
        new { entity.OperationDate, entity.DeviceCode, entity.FuelType, entity.Purchase, entity.Consumption }));
    await db.SaveChangesAsync();
    return Results.Ok(entity);
});
api.MapDelete("/operations/fuel/{id:long}", async (long id, IrpDb db, ClaimsPrincipal principal) =>
{
    var entity = await db.FuelOperations.SingleOrDefaultAsync(x => x.Id == id);
    if (entity is null) return Results.NotFound();
    db.OperationAuditEntries.Add(OperationAudit.Create("fuel", entity.Id, "delete", principal.Identity?.Name,
        new { entity.OperationDate, entity.DeviceCode, entity.FuelType, entity.Purchase, entity.Consumption }, null));
    db.FuelOperations.Remove(entity);
    await db.SaveChangesAsync();
    return Results.NoContent();
});
api.MapGet("/fuel/types", async (IrpDb db) => await db.FuelTypes.AsNoTracking().Where(x=>x.IsActive).OrderBy(x=>x.Name).Select(x=>new { x.Id,x.Name,x.IsActive,canDelete=!db.FuelOperations.Any(o=>o.FuelType==x.Name)&&!db.FuelPurchases.Any(p=>p.FuelType==x.Name) }).ToListAsync());
api.MapPost("/fuel/types", async (FuelTypeInput input, IrpDb db) =>
{
    var name=input.Name?.Trim()??"";if(string.IsNullOrWhiteSpace(name)||name.Length>100)return Results.BadRequest("نام نوع سوخت معتبر نیست.");
    if(await db.FuelTypes.AnyAsync(x=>x.Name.ToUpper()==name.ToUpper()))return Results.Conflict("این نوع سوخت قبلاً تعریف شده است.");
    var entity=new FuelTypeDefinition{Name=name};db.FuelTypes.Add(entity);await db.SaveChangesAsync();return Results.Created($"/api/fuel/types/{entity.Id}",entity);
});
api.MapPut("/fuel/types/{id:int}", async (int id, FuelTypeInput input, IrpDb db) =>
{
    var entity=await db.FuelTypes.FindAsync(id);if(entity is null)return Results.NotFound();var name=input.Name?.Trim()??"";
    if(string.IsNullOrWhiteSpace(name)||name.Length>100)return Results.BadRequest("نام نوع سوخت معتبر نیست.");
    if(await db.FuelTypes.AnyAsync(x=>x.Id!=id&&x.Name.ToUpper()==name.ToUpper()))return Results.Conflict("این نوع سوخت قبلاً تعریف شده است.");
    var oldName=entity.Name;entity.Name=name;
    var operations=await db.FuelOperations.Where(x=>x.FuelType==oldName).ToListAsync();foreach(var row in operations)row.FuelType=name;
    var purchases=await db.FuelPurchases.Where(x=>x.FuelType==oldName).ToListAsync();foreach(var row in purchases)row.FuelType=name;
    await db.SaveChangesAsync();return Results.Ok(entity);
});
api.MapDelete("/fuel/types/{id:int}", async (int id, IrpDb db) => { var entity=await db.FuelTypes.FindAsync(id);if(entity is null)return Results.NotFound();if(await db.FuelOperations.AnyAsync(x=>x.FuelType==entity.Name)||await db.FuelPurchases.AnyAsync(x=>x.FuelType==entity.Name))return Results.Conflict("این نوع سوخت در خرید یا مصرف ثبت‌شده استفاده شده و قابل حذف نیست.");db.FuelTypes.Remove(entity);await db.SaveChangesAsync();return Results.NoContent(); });
api.MapGet("/fuel/purchases", async (DateOnly? from, DateOnly? to, IrpDb db) =>
{
    var q=db.FuelPurchases.AsNoTracking();if(from is not null)q=q.Where(x=>x.OperationDate>=from);if(to is not null)q=q.Where(x=>x.OperationDate<=to);
    return await q.OrderByDescending(x=>x.OperationDate).ThenByDescending(x=>x.Id).ToListAsync();
});
api.MapPost("/fuel/purchases", async (FuelPurchaseInput input, IrpDb db, ClaimsPrincipal principal) =>
{
    var type=input.FuelType?.Trim()??"";if(string.IsNullOrWhiteSpace(type)||input.Quantity<=0||input.UnitPrice<0)return Results.BadRequest("نوع سوخت، مقدار مثبت و قیمت معتبر الزامی است.");
    if(!await db.FuelTypes.AnyAsync(x=>x.Name==type&&x.IsActive))return Results.BadRequest("نوع سوخت تعریف‌شده یا فعال نیست.");
    var entity=new FuelPurchase{OperationDate=input.OperationDate,FuelType=type,Quantity=input.Quantity,UnitPrice=input.UnitPrice,TotalAmount=input.Quantity*input.UnitPrice,Supplier=input.Supplier?.Trim(),InvoiceNumber=input.InvoiceNumber?.Trim(),Notes=input.Notes?.Trim()};
    db.FuelPurchases.Add(entity);await db.SaveChangesAsync();
    db.FinancialTransactions.Add(new FinancialTransaction{TransactionDate=input.OperationDate,Direction="expense",Category="سوخت",Amount=entity.TotalAmount,Party=entity.Supplier,Account="صندوق",Reference="FUELPURCHASE:"+entity.Id,Description="خرید سوخت مخزن - "+entity.FuelType+" - "+(entity.InvoiceNumber??"")});
    db.OperationAuditEntries.Add(OperationAudit.Create("fuel-purchase",entity.Id,"create",principal.Identity?.Name,null,entity,entity.CreatedAtUtc));await db.SaveChangesAsync();return Results.Created($"/api/fuel/purchases/{entity.Id}",entity);
});
api.MapDelete("/fuel/purchases/{id:long}", async (long id, IrpDb db, ClaimsPrincipal principal) =>
{
    var entity=await db.FuelPurchases.FindAsync(id);if(entity is null)return Results.NotFound();
    var remainingPurchases=await db.FuelPurchases.Where(x=>x.FuelType==entity.FuelType&&x.Id!=id).SumAsync(x=>(decimal?)x.Quantity)??0m;
    var totalConsumption=await db.FuelOperations.Where(x=>x.FuelType==entity.FuelType).SumAsync(x=>(decimal?)x.Consumption)??0m;
    if(remainingPurchases<totalConsumption)return Results.BadRequest("این خرید در تأمین مصرف ثبت‌شده استفاده شده و حذف آن موجودی مخزن را منفی می‌کند.");
    var linked=await db.FinancialTransactions.Where(x=>x.Direction=="expense"&&x.Category=="سوخت"&&x.TransactionDate==entity.OperationDate&&x.Reference=="FUELPURCHASE:"+entity.Id).ToListAsync();
    db.FinancialTransactions.RemoveRange(linked);
    db.OperationAuditEntries.Add(OperationAudit.Create("fuel-purchase",entity.Id,"delete",principal.Identity?.Name,entity,null));
    db.FuelPurchases.Remove(entity);await db.SaveChangesAsync();return Results.NoContent();
});
api.MapGet("/fuel/inventory", async (IrpDb db) =>
{
    var purchases=await db.FuelPurchases.AsNoTracking().GroupBy(x=>x.FuelType).Select(g=>new{fuelType=g.Key,purchased=g.Sum(x=>x.Quantity)}).ToListAsync();
    var consumed=await db.FuelOperations.AsNoTracking().GroupBy(x=>x.FuelType).Select(g=>new{fuelType=g.Key,consumed=g.Sum(x=>x.Consumption)}).ToListAsync();
    var types=await db.FuelTypes.AsNoTracking().Where(x=>x.IsActive).Select(x=>x.Name).ToListAsync();
    return Results.Ok(types.Select(type=>new{fuelType=type,purchased=purchases.Where(x=>x.fuelType==type).Select(x=>x.purchased).FirstOrDefault(),consumed=consumed.Where(x=>x.fuelType==type).Select(x=>x.consumed).FirstOrDefault(),balance=purchases.Where(x=>x.fuelType==type).Select(x=>x.purchased).FirstOrDefault()-consumed.Where(x=>x.fuelType==type).Select(x=>x.consumed).FirstOrDefault()}).Append(new{fuelType="مجموع مخزن",purchased=purchases.Sum(x=>x.purchased),consumed=consumed.Sum(x=>x.consumed),balance=purchases.Sum(x=>x.purchased)-consumed.Sum(x=>x.consumed)}));
});
api.MapGet("/finance/transactions", async (DateOnly? from, DateOnly? to, IrpDb db) =>
{
    var q=db.FinancialTransactions.AsNoTracking();if(from is not null)q=q.Where(x=>x.TransactionDate>=from);if(to is not null)q=q.Where(x=>x.TransactionDate<=to);
    return await q.OrderByDescending(x=>x.TransactionDate).ThenByDescending(x=>x.Id).ToListAsync();
});
api.MapPost("/finance/transactions", async (FinancialTransactionInput input, IrpDb db, ClaimsPrincipal principal) =>
{
    var direction=input.Direction?.Trim().ToLowerInvariant()??"";if(direction!="income"&&direction!="expense")return Results.BadRequest("نوع تراکنش معتبر نیست.");
    if(string.IsNullOrWhiteSpace(input.Category)||input.Amount<=0)return Results.BadRequest("دسته‌بندی و مبلغ مثبت الزامی است.");
    var entity=new FinancialTransaction{TransactionDate=input.TransactionDate,Direction=direction,Category=input.Category.Trim(),Amount=input.Amount,Party=input.Party?.Trim(),Account=string.IsNullOrWhiteSpace(input.Account)?"صندوق":input.Account.Trim(),Reference=input.Reference?.Trim(),Description=input.Description?.Trim()};
    db.FinancialTransactions.Add(entity);await db.SaveChangesAsync();db.OperationAuditEntries.Add(OperationAudit.Create("finance",entity.Id,"create",principal.Identity?.Name,null,entity,entity.CreatedAtUtc));await db.SaveChangesAsync();return Results.Created($"/api/finance/transactions/{entity.Id}",entity);
});
api.MapDelete("/finance/transactions/{id:long}", async (long id, IrpDb db, ClaimsPrincipal principal) =>
{
    var entity=await db.FinancialTransactions.FindAsync(id);if(entity is null)return Results.NotFound();
    db.OperationAuditEntries.Add(OperationAudit.Create("finance",entity.Id,"delete",principal.Identity?.Name,entity,null));
    db.FinancialTransactions.Remove(entity);await db.SaveChangesAsync();return Results.NoContent();
});
api.MapGet("/finance/journal", async (DateOnly? from, DateOnly? to, IrpDb db) =>
{
    var q=db.FinancialTransactions.AsNoTracking();if(from is not null)q=q.Where(x=>x.TransactionDate>=from);if(to is not null)q=q.Where(x=>x.TransactionDate<=to);
    var rows=await q.OrderBy(x=>x.TransactionDate).ThenBy(x=>x.Id).ToListAsync();
    return Results.Ok(rows.SelectMany(x=>new[]{
        new{date=x.TransactionDate,reference=x.Reference,party=x.Party,account=x.Direction=="income"?(x.Account??"صندوق"):x.Category,debit=x.Direction=="income"?x.Amount:0m,credit=x.Direction=="income"?0m:x.Amount,description=x.Description},
        new{date=x.TransactionDate,reference=x.Reference,party=x.Party,account=x.Direction=="income"?x.Category:(x.Account??"صندوق"),debit=x.Direction=="income"?0m:x.Amount,credit=x.Direction=="income"?x.Amount:0m,description=x.Description}
    }));
});
api.MapGet("/finance/trial-balance", async (IrpDb db) =>
{
    var rows=await db.FinancialTransactions.AsNoTracking().ToListAsync();
    var lines=rows.SelectMany(x=>new[]{
        new{account=x.Direction=="income"?(x.Account??"صندوق"):x.Category,debit=x.Direction=="income"?x.Amount:0m,credit=x.Direction=="income"?0m:x.Amount},
        new{account=x.Direction=="income"?x.Category:(x.Account??"صندوق"),debit=x.Direction=="income"?0m:x.Amount,credit=x.Direction=="income"?x.Amount:0m}
    });
    return Results.Ok(lines.GroupBy(x=>x.account).Select(g=>new{account=g.Key,debit=g.Sum(x=>x.debit),credit=g.Sum(x=>x.credit),balance=g.Sum(x=>x.debit)-g.Sum(x=>x.credit)}).OrderBy(x=>x.account));
});
api.MapGet("/finance/summary", async (IrpDb db) =>
{
    var rows=await db.FinancialTransactions.AsNoTracking().ToListAsync();var income=rows.Where(x=>x.Direction=="income").Sum(x=>x.Amount);var expense=rows.Where(x=>x.Direction=="expense").Sum(x=>x.Amount);
    return Results.Ok(new{income,expense,balance=income-expense,count=rows.Count});
});
api.MapGet("/operations/history", async (DateTime? fromUtc, DateTime? toUtc, string? entityType, string? action, string? search, int? take, int? skip, IrpDb db) =>
{
    var q = db.OperationAuditEntries.AsNoTracking();
    if (fromUtc is not null) q = q.Where(x => x.OccurredAtUtc >= fromUtc);
    if (toUtc is not null) q = q.Where(x => x.OccurredAtUtc <= toUtc);
    if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(x => x.EntityType == entityType);
    if (!string.IsNullOrWhiteSpace(action)) q = q.Where(x => x.Action == action);
    if (!string.IsNullOrWhiteSpace(search))
    {
        var term = search.Trim();
        q = q.Where(x => x.Username.Contains(term) || x.BeforeJson!.Contains(term) || x.AfterJson!.Contains(term));
    }
    var total = await q.CountAsync();
    var rows = await q.OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id)
        .Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 200, 1, 1000))
        .Select(x => new { x.Id, x.EntityType, x.EntityId, x.Action, x.Username, x.OccurredAtUtc, x.BeforeJson, x.AfterJson })
        .ToListAsync();
    return Results.Ok(new { total, rows });
});

api.MapGet("/operations/weight", async (DateOnly? from, DateOnly? to, string? deviceCode, IrpDb db) => {
    var q = db.WeightOperations.AsNoTracking();
    if (from is not null) q = q.Where(x => x.OperationDate >= from);
    if (to is not null) q = q.Where(x => x.OperationDate <= to);
    if (!string.IsNullOrWhiteSpace(deviceCode)) q = q.Where(x => x.DeviceCode == deviceCode);
    return await q.OrderByDescending(x => x.OperationDate).ThenByDescending(x => x.Id).ToListAsync();
});
api.MapPost("/operations/hours", async (HoursInput input, IrpDb db, ClaimsPrincipal principal) => {
    var device = await db.Devices.Include(x => x.Contractor).SingleOrDefaultAsync(x => x.Code == input.DeviceCode && x.IsActive);
    if (device is null) return Results.BadRequest("دستگاه فعال یافت نشد.");
    if (device.Contractor is not null && !await ContractorAllowsOperationAsync(db, device.Contractor, input.OperationDate)) return Results.BadRequest("پیمانکار این دستگاه در تاریخ انتخاب‌شده فعال نیست یا قرارداد او اعتبار ندارد.");
    if (input.RegularHours < 0 || input.OvertimeHours < 0 || input.BreakHours < 0) return Results.BadRequest("ساعات و توقف نمی‌توانند منفی باشند.");
    if (input.StartTime.HasValue != input.EndTime.HasValue) return Results.BadRequest("ساعت شروع و پایان باید هر دو وارد شوند.");
    var totalHours=input.RegularHours+input.OvertimeHours;
    if(input.StartTime.HasValue&&input.EndTime.HasValue){var sm=input.StartTime.Value.Hour*60+input.StartTime.Value.Minute;var em=input.EndTime.Value.Hour*60+input.EndTime.Value.Minute;var span=(em-sm+1440)%1440;if(span==0||input.BreakHours>span/60m)return Results.BadRequest("بازه زمانی یا مدت توقف معتبر نیست.");totalHours=span/60m-input.BreakHours;}
    if(totalHours<=0)return Results.BadRequest("مجموع ساعات کارکرد باید بیشتر از صفر باشد.");
    await using var tx=await db.Database.BeginTransactionAsync();
    var entity=new HourOperation{OperationDate=input.OperationDate,DeviceCode=input.DeviceCode,RegularHours=0,TotalHours=totalHours,StartTime=input.StartTime,EndTime=input.EndTime,BreakHours=input.BreakHours,WorkType=input.WorkType?.Trim()??"",IsApproved=input.IsApproved,Notes=input.Notes?.Trim()};
    db.HourOperations.Add(entity);await db.SaveChangesAsync();
    var calcError=await RecalculateDailyHoursAsync(db,input.OperationDate,input.DeviceCode);
    if(calcError is not null){await tx.RollbackAsync();return Results.BadRequest(calcError);}
    db.OperationAuditEntries.Add(OperationAudit.Create("hours",entity.Id,"create",principal.Identity?.Name,null,new{entity.OperationDate,entity.DeviceCode,entity.StartTime,entity.EndTime,entity.BreakHours,entity.WorkType,entity.IsApproved,entity.Notes,entity.RegularHours,entity.OvertimeHours,entity.RegularRate,entity.OvertimeRate,entity.Amount},entity.CreatedAtUtc));
    await db.SaveChangesAsync();await tx.CommitAsync();return Results.Created($"/api/operations/hours/{entity.Id}",entity);
});
api.MapGet("/reports/contractor-monthly", async (DateOnly? from, DateOnly? to, IrpDb db) =>
    Results.Ok(await BuildContractorReportAsync(db, from, to)));

api.MapGet("/reports/contractor-monthly-xlsx", async (DateOnly? from, DateOnly? to, IrpDb db) =>
{
    var rows = await BuildContractorReportAsync(db, from, to);
    using var book = new XLWorkbook();
    var ws = book.Worksheets.Add("گزارش پیمانکاران");
    var headers = new[] { "پیمانکار", "کد ملی", "وزن", "خدمات", "ساعات موظفی", "اضافه‌کاری", "مبلغ وزنی", "مبلغ ساعتی", "ناخالص", "کسور حسن انجام کار", "خالص پرداختی", "خرید سوخت", "مصرف سوخت" };
    for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
    var rowIndex = 2;
    foreach (var row in rows)
    {
        ws.Cell(rowIndex, 1).Value = row.ContractorName;
        ws.Cell(rowIndex, 2).Value = row.NationalId ?? "";
        ws.Cell(rowIndex, 3).Value = (double)row.Weight;
        ws.Cell(rowIndex, 4).Value = row.Services;
        ws.Cell(rowIndex, 5).Value = (double)row.RegularHours;
        ws.Cell(rowIndex, 6).Value = (double)row.OvertimeHours;
        ws.Cell(rowIndex, 7).Value = (double)row.WeightAmount;
        ws.Cell(rowIndex, 8).Value = (double)row.HoursAmount;
        ws.Cell(rowIndex, 9).Value = (double)row.GrossAmount;
        ws.Cell(rowIndex, 10).Value = (double)row.RetentionAmount;
        ws.Cell(rowIndex, 11).Value = (double)row.NetAmount;
        ws.Cell(rowIndex, 12).Value = (double)row.FuelPurchase;
        ws.Cell(rowIndex, 13).Value = (double)row.FuelConsumption;
        rowIndex++;
    }
    ws.Row(1).Style.Font.Bold = true;
    ws.SheetView.FreezeRows(1);
    ws.Columns().AdjustToContents();
    using var stream = new MemoryStream();
    book.SaveAs(stream);
    return Results.File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Arya-Contractor-Monthly-Report.xlsx");
});

api.MapGet("/reports/base-categories", async (DateOnly? from, DateOnly? to, IrpDb db) => { var q=db.WeightOperations.AsNoTracking();if(from is not null)q=q.Where(x=>x.OperationDate>=from);if(to is not null)q=q.Where(x=>x.OperationDate<=to);return await q.GroupBy(x=>x.BaseCategoryName).Select(g=>new {Category=g.Key,Weight=g.Sum(x=>x.Weight),Services=g.Sum(x=>x.Services),Amount=g.Sum(x=>x.Amount),Rows=g.Count()}).OrderByDescending(x=>x.Weight).ToListAsync(); });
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
    var weights = await w.GroupBy(_ => 1).Select(g => new { Weight = g.Sum(x => x.Weight), Services = g.Sum(x => x.Services), Amount = g.Sum(x => x.Amount), Rows = g.Count() }).SingleOrDefaultAsync();
    var hours = await h.GroupBy(_ => 1).Select(g => new { Regular = g.Sum(x => x.RegularHours), Overtime = g.Sum(x => x.OvertimeHours), Amount = g.Sum(x => x.Amount) }).SingleOrDefaultAsync();
    var gross = (weights?.Amount ?? 0m) + (hours?.Amount ?? 0m);
    var settings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    var retention = decimal.Round(gross * settings.RetentionPercent / 100m, 2);
    return Results.Ok(new { Weight = weights?.Weight ?? 0m, Services = weights?.Services ?? 0, WeightRows = weights?.Rows ?? 0, RegularHours = hours?.Regular ?? 0m, OvertimeHours = hours?.Overtime ?? 0m, GrossAmount = gross, RetentionPercent = settings.RetentionPercent, RetentionAmount = retention, Retention10Percent = retention, NetAmount = gross - retention, CurrencyUnit = settings.CurrencyUnit, WeightUnit = settings.WeightUnit, AmountScope = "مبالغ این گزارش فعلاً فقط شامل عملیات وزنی است؛ محاسبه مبلغ ساعتی هنوز تکمیل نشده است." });
});

api.MapGet("/reports/dashboard/periods", async (IrpDb db) => {
    var dates = new HashSet<DateOnly>();
    dates.UnionWith(await db.WeightOperations.AsNoTracking().Select(x => x.OperationDate).Distinct().ToListAsync());
    dates.UnionWith(await db.HourOperations.AsNoTracking().Select(x => x.OperationDate).Distinct().ToListAsync());
    dates.UnionWith(await db.FuelOperations.AsNoTracking().Select(x => x.OperationDate).Distinct().ToListAsync());
    return Results.Ok(new { Dates = dates.OrderBy(x => x).Select(x => x.ToString("yyyy-MM-dd")).ToArray() });
});

api.MapGet("/reports/dashboard", async (DateOnly? from, DateOnly? to, string? deviceCode, string? baseCategoryName, string? pella, int? contractorId, int? jalaliMonth, IrpDb db) => {
 var w=db.WeightOperations.AsNoTracking();if(from is not null)w=w.Where(x=>x.OperationDate>=from);if(to is not null)w=w.Where(x=>x.OperationDate<=to);if(!string.IsNullOrWhiteSpace(deviceCode))w=w.Where(x=>x.DeviceCode==deviceCode);if(!string.IsNullOrWhiteSpace(baseCategoryName))w=w.Where(x=>x.BaseCategoryName==baseCategoryName);
 var contractorCodes = contractorId is int selectedContractorId
     ? await db.Devices.AsNoTracking().Where(x => x.ContractorId == selectedContractorId).Select(x => x.Code).ToListAsync()
     : null;
 if (contractorCodes is not null) w = w.Where(x => contractorCodes.Contains(x.DeviceCode));

 List<DateOnly>? jalaliMonthDates = null;
 if (jalaliMonth is >= 1 and <= 12) {
     var allOperationDates = new HashSet<DateOnly>();
     allOperationDates.UnionWith(await db.WeightOperations.AsNoTracking().Select(x => x.OperationDate).Distinct().ToListAsync());
     allOperationDates.UnionWith(await db.HourOperations.AsNoTracking().Select(x => x.OperationDate).Distinct().ToListAsync());
     allOperationDates.UnionWith(await db.FuelOperations.AsNoTracking().Select(x => x.OperationDate).Distinct().ToListAsync());
     var calendar = new System.Globalization.PersianCalendar();
     jalaliMonthDates = allOperationDates.Where(d => d.Year is >= 1300 and <= 1500 ? d.Month == jalaliMonth.Value : calendar.GetMonth(d.ToDateTime(TimeOnly.MinValue)) == jalaliMonth.Value).ToList();
     w = w.Where(x => jalaliMonthDates.Contains(x.OperationDate));
 }
 if (!string.IsNullOrWhiteSpace(pella)) w = w.Where(x => x.Pella == pella);
 var totals=await w.GroupBy(_=>1).Select(g=>new{Weight=g.Sum(x=>x.Weight),Services=g.Sum(x=>x.Services),Amount=g.Sum(x=>x.Amount),Rows=g.Count()}).SingleOrDefaultAsync();
 var daily=await w.GroupBy(x=>x.OperationDate).Select(g=>new{Date=g.Key,Weight=g.Sum(x=>x.Weight),Services=g.Sum(x=>x.Services)}).OrderBy(x=>x.Date).ToListAsync();
 var bases=await w.GroupBy(x=>x.BaseCategoryName).Select(g=>new{Category=g.Key,Weight=g.Sum(x=>x.Weight),Services=g.Sum(x=>x.Services)}).OrderByDescending(x=>x.Weight).ToListAsync();
 var deviceRows=await w.GroupBy(x=>x.DeviceCode).Select(g=>new{Code=g.Key,Weight=g.Sum(x=>x.Weight),Services=g.Sum(x=>x.Services)}).OrderByDescending(x=>x.Weight).Take(8).ToListAsync();
 var deviceNames=await db.Devices.AsNoTracking().ToDictionaryAsync(x=>x.Code,x=>x.Name);var deviceData=deviceRows.Select(x=>new{x.Code,Name=deviceNames.GetValueOrDefault(x.Code,x.Code),x.Weight,x.Services}).ToList();
 var h=db.HourOperations.AsNoTracking();var f=db.FuelOperations.AsNoTracking();if (contractorCodes is not null) { h = h.Where(x => contractorCodes.Contains(x.DeviceCode)); f = f.Where(x => contractorCodes.Contains(x.DeviceCode)); }if(from is not null){h=h.Where(x=>x.OperationDate>=from);f=f.Where(x=>x.OperationDate>=from);}if(to is not null){h=h.Where(x=>x.OperationDate<=to);f=f.Where(x=>x.OperationDate<=to);}if(!string.IsNullOrWhiteSpace(deviceCode)){h=h.Where(x=>x.DeviceCode==deviceCode);f=f.Where(x=>x.DeviceCode==deviceCode);}if (jalaliMonthDates is not null) { h = h.Where(x => jalaliMonthDates.Contains(x.OperationDate)); f = f.Where(x => jalaliMonthDates.Contains(x.OperationDate)); }
 var hours=await h.GroupBy(_=>1).Select(g=>new{Regular=g.Sum(x=>x.RegularHours),Overtime=g.Sum(x=>x.OvertimeHours),Amount=g.Sum(x=>x.Amount)}).SingleOrDefaultAsync();var fuel=await f.GroupBy(_=>1).Select(g=>new{Purchase=g.Sum(x=>x.Purchase),Consumption=g.Sum(x=>x.Consumption)}).SingleOrDefaultAsync();
 var contractors=await(from op in w join d in db.Devices.AsNoTracking() on op.DeviceCode equals d.Code join c in db.Contractors.AsNoTracking() on d.ContractorId equals (int?)c.Id group new{op,c} by c.Name into g select new{Name=g.Key,Weight=g.Sum(x=>x.op.Weight),Services=g.Sum(x=>x.op.Services)}).OrderByDescending(x=>x.Weight).Take(8).ToListAsync();
 var settings=await db.CompanySettings.AsNoTracking().SingleAsync(x=>x.Id==1);var gross=(totals?.Amount??0m)+(hours?.Amount??0m);var retention=decimal.Round(gross*settings.RetentionPercent/100m,2);
 return Results.Ok(new{Weight=totals?.Weight??0m,Services=totals?.Services??0,OperationRows=totals?.Rows??0,RegularHours=hours?.Regular??0m,OvertimeHours=hours?.Overtime??0m,GrossAmount=gross,RetentionAmount=retention,NetAmount=gross-retention,FuelPurchase=fuel?.Purchase??0m,FuelConsumption=fuel?.Consumption??0m,ActiveDevices=await db.Devices.AsNoTracking().CountAsync(x=>x.IsActive),ActiveContractors=await db.Contractors.AsNoTracking().CountAsync(x=>x.IsActive),Daily=daily,Bases=bases,Devices=deviceData,Contractors=contractors});
});
api.MapGet("/pellas", async (IrpDb db) => await db.Pellas.AsNoTracking().OrderBy(x=>x.Name).Select(x=>new { x.Id,x.Name,x.IsActive,canDelete=!db.BaseMappings.Any(m=>m.Pella==x.Name)&&!db.WeightOperations.Any(w=>w.Pella==x.Name)&&!db.RawScaleRecords.Any(r=>r.Pella==x.Name) }).ToListAsync());
api.MapPost("/pellas", async (PellaInput input, IrpDb db) => {
    var name = input.Name?.Trim();
    if (string.IsNullOrWhiteSpace(name) || name.Length > 100) return Results.BadRequest("نام پله الزامی است.");
    // Serialize concurrent creates by normalized name inside the provider's retryable transaction.
    var strategy = db.Database.CreateExecutionStrategy();
    return await strategy.ExecuteAsync(async () => {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true) {
            var lockKey = name.ToUpperInvariant();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({lockKey})::bigint)");
        }
        if (await db.Pellas.AnyAsync(x => x.Name.ToUpper() == name.ToUpper()))
            return (IResult)Results.Conflict("این پله قبلاً ثبت شده است.");
        var x = new Pella { Name = name };
        db.Pellas.Add(x);
        try {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        } catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED");
            return (IResult)Results.Conflict("این پله قبلاً ثبت شده است.");
        }
        return (IResult)Results.Created($"/api/pellas/{x.Id}", x);
    });
});

api.MapPut("/pellas/{id:int}", async (int id, PellaInput input, IrpDb db) => { var x=await db.Pellas.FindAsync(id);if(x is null)return Results.NotFound();var name=input.Name?.Trim();if(string.IsNullOrWhiteSpace(name)||name.Length>100)return Results.BadRequest("نام پله معتبر نیست.");if(await db.Pellas.AnyAsync(y=>y.Id!=id&&y.Name.ToUpper()==name.ToUpper()))return Results.Conflict("این پله قبلاً ثبت شده است.");var oldName=x.Name;
    var linkedMappings=await db.BaseMappings.Where(m=>m.Pella==oldName).ToListAsync();
    foreach(var mapping in linkedMappings){var newKey=ScaleMatchKey(mapping.CargoType,mapping.Origin,name,mapping.Destination);if(await db.BaseMappings.AnyAsync(m=>m.Id!=mapping.Id&&m.MatchKey==newKey))return Results.Conflict("تغییر نام پله باعث تداخل در نگاشت نوع بار و پله می‌شود.");mapping.Pella=name;mapping.MatchKey=newKey;mapping.UpdatedAtUtc=DateTime.UtcNow;}
    foreach(var row in await db.WeightOperations.Where(w=>w.Pella==oldName).ToListAsync())row.Pella=name;
    foreach(var row in await db.RawScaleRecords.Where(r=>r.Pella==oldName).ToListAsync())row.Pella=name;
    x.Name=name;x.UpdatedAtUtc=DateTime.UtcNow;try{await db.SaveChangesAsync();}catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED");return Results.Conflict("این پله یا نگاشت مرتبط با آن با اطلاعات دیگری تداخل دارد.");}return Results.Ok(x); });
api.MapPut("/pellas/{id:int}/status", async (int id, DeviceStatusInput input, IrpDb db) => { var x=await db.Pellas.FindAsync(id);if(x is null)return Results.NotFound();x.IsActive=input.IsActive;x.UpdatedAtUtc=DateTime.UtcNow;await db.SaveChangesAsync();return Results.Ok(x); });
api.MapDelete("/pellas/{id:int}", async (int id, IrpDb db) => { var x=await db.Pellas.FindAsync(id);if(x is null)return Results.NotFound();if(await db.BaseMappings.AnyAsync(m=>m.Pella==x.Name)||await db.WeightOperations.AnyAsync(w=>w.Pella==x.Name)||await db.RawScaleRecords.AnyAsync(r=>r.Pella==x.Name))return Results.Conflict("این پله در نگاشت‌ها یا سوابق عملیات استفاده شده و قابل حذف نیست.");db.Pellas.Remove(x);await db.SaveChangesAsync();return Results.NoContent(); });
api.MapGet("/base-categories", async (IrpDb db) => await db.BaseCategories.AsNoTracking().OrderBy(x=>x.Name).Select(x=>new { x.Id,x.Name,x.IsActive,canDelete=!db.BaseMappings.Any(m=>m.BaseCategoryId==x.Id)&&!db.WeightOperations.Any(w=>w.BaseCategoryName==x.Name)&&!db.RawScaleRecords.Any(r=>r.BaseCategoryName==x.Name) }).ToListAsync());
api.MapPost("/base-categories", async (BaseCategoryInput input, IrpDb db) => { var name=input.Name?.Trim();if(string.IsNullOrWhiteSpace(name)||name.Length>150)return Results.BadRequest("نام دسته‌بندی الزامی است.");if(await db.BaseCategories.AnyAsync(x=>x.Name.ToUpper()==name.ToUpper()))return Results.Conflict("این دسته‌بندی قبلاً ثبت شده است.");var x=new BaseCategory{Name=name};db.BaseCategories.Add(x);try{await db.SaveChangesAsync();}catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED");return Results.Conflict("این دسته‌بندی قبلاً ثبت شده است.");}return Results.Created($"/api/base-categories/{x.Id}",x); });
api.MapPut("/base-categories/{id:int}", async (int id, BaseCategoryInput input, IrpDb db) => { var x=await db.BaseCategories.FindAsync(id);if(x is null)return Results.NotFound();var name=input.Name?.Trim();if(string.IsNullOrWhiteSpace(name)||name.Length>150)return Results.BadRequest("نام دسته‌بندی معتبر نیست.");if(await db.BaseCategories.AnyAsync(y=>y.Id!=id&&y.Name.ToUpper()==name.ToUpper()))return Results.Conflict("این دسته‌بندی قبلاً ثبت شده است.");var oldName=x.Name;x.Name=name;x.UpdatedAtUtc=DateTime.UtcNow;foreach(var row in await db.WeightOperations.Where(w=>w.BaseCategoryName==oldName).ToListAsync())row.BaseCategoryName=name;foreach(var row in await db.RawScaleRecords.Where(r=>r.BaseCategoryName==oldName).ToListAsync())row.BaseCategoryName=name;try{await db.SaveChangesAsync();}catch (DbUpdateException ex) { app.Logger.LogError(ex, "ARYA_DATABASE_WRITE_FAILED");return Results.Conflict("این دسته‌بندی قبلاً ثبت شده است.");}return Results.Ok(x); });
api.MapPut("/base-categories/{id:int}/status", async (int id, DeviceStatusInput input, IrpDb db) => { var x=await db.BaseCategories.FindAsync(id);if(x is null)return Results.NotFound();x.IsActive=input.IsActive;x.UpdatedAtUtc=DateTime.UtcNow;await db.SaveChangesAsync();return Results.Ok(x); });
api.MapDelete("/base-categories/{id:int}", async (int id, IrpDb db) => { var x=await db.BaseCategories.FindAsync(id);if(x is null)return Results.NotFound();if(await db.BaseMappings.AnyAsync(m=>m.BaseCategoryId==id)||await db.WeightOperations.AnyAsync(w=>w.BaseCategoryName==x.Name)||await db.RawScaleRecords.AnyAsync(r=>r.BaseCategoryName==x.Name))return Results.Conflict("این دسته‌بندی در نگاشت‌ها یا سوابق عملیات استفاده شده و قابل حذف نیست.");db.BaseCategories.Remove(x);await db.SaveChangesAsync();return Results.NoContent(); });
api.MapGet("/base-mappings", async (IrpDb db) => await db.BaseMappings.AsNoTracking().OrderBy(x=>x.CargoType).ThenBy(x=>x.Origin).ThenBy(x=>x.Pella).ThenBy(x=>x.Destination).Select(x=>new {x.Id,x.CargoType,x.Origin,x.Pella,x.Destination,x.MatchKey,x.BaseCategoryId,IsAssigned=x.BaseCategoryId!=null&&db.BaseCategories.Any(c=>c.Id==x.BaseCategoryId&&c.IsActive),BaseCategoryName=db.BaseCategories.Where(c=>c.Id==x.BaseCategoryId).Select(c=>c.Name).FirstOrDefault()}).ToListAsync());
api.MapPost("/base-mappings/discover", async (BaseMappingDiscoverInput input, IrpDb db) => {
    var items=(input.Items??[]).Where(x=>!string.IsNullOrWhiteSpace(x.CargoType)&&!string.IsNullOrWhiteSpace(x.Origin)&&!string.IsNullOrWhiteSpace(x.Pella)&&!string.IsNullOrWhiteSpace(x.Destination))
        .Select(x=>new {Cargo=x.CargoType.Trim(),Origin=x.Origin.Trim(),Pella=x.Pella.Trim(),Destination=x.Destination.Trim()})
        .DistinctBy(x=>ScaleMatchKey(x.Cargo,x.Origin,x.Pella,x.Destination)).ToList();
    var keys=items.Select(x=>ScaleMatchKey(x.Cargo,x.Origin,x.Pella,x.Destination)).ToArray();
    var existing=await db.BaseMappings.AsNoTracking().Where(x=>keys.Contains(x.MatchKey)).Select(x=>x.MatchKey).ToListAsync();
    var known=existing.ToHashSet(StringComparer.Ordinal);
    var added=items.Where(x=>!known.Contains(ScaleMatchKey(x.Cargo,x.Origin,x.Pella,x.Destination)))
        .Select(x=>new BaseMapping{CargoType=x.Cargo,Origin=x.Origin,Pella=x.Pella,Destination=x.Destination,MatchKey=ScaleMatchKey(x.Cargo,x.Origin,x.Pella,x.Destination),BaseName="",BaseCategoryId=null}).ToList();
    if(added.Count>0){db.BaseMappings.AddRange(added);await db.SaveChangesAsync();}
    return Results.Ok(new {discovered=added.Count});
});
api.MapPost("/base-mappings", async (BaseMappingInput input, IrpDb db) => {
    if(new[]{input.CargoType,input.Origin,input.Pella,input.Destination}.Any(string.IsNullOrWhiteSpace))return Results.BadRequest("نوع بار، مبدأ، پله و مقصد الزامی است.");
    if(new[]{input.CargoType,input.Origin,input.Destination}.Any(x=>x.Length>200)||input.Pella.Length>100)return Results.BadRequest("طول یکی از مشخصات بار بیش از حد مجاز است.");
    if(input.BaseCategoryId is null||!await db.BaseCategories.AnyAsync(x=>x.Id==input.BaseCategoryId&&x.IsActive))return Results.BadRequest("انتخاب دسته‌بندی فعال الزامی است.");
    if(!await db.Pellas.AnyAsync(x=>x.Name==input.Pella.Trim()&&x.IsActive))return Results.BadRequest("پله انتخاب‌شده فعال نیست.");
    var cargo=input.CargoType.Trim();var origin=input.Origin.Trim();var pella=input.Pella.Trim();var destination=input.Destination.Trim();
    var key=ScaleMatchKey(cargo,origin,pella,destination);var entity=await db.BaseMappings.SingleOrDefaultAsync(x=>x.MatchKey==key);
    if(entity is null){entity=new BaseMapping{CargoType=cargo,Origin=origin,Pella=pella,Destination=destination,MatchKey=key,BaseName="",BaseCategoryId=input.BaseCategoryId};db.BaseMappings.Add(entity);}
    else{entity.CargoType=cargo;entity.Origin=origin;entity.Pella=pella;entity.Destination=destination;entity.BaseName="";entity.BaseCategoryId=input.BaseCategoryId;entity.UpdatedAtUtc=DateTime.UtcNow;}
    await db.SaveChangesAsync();return Results.Ok(entity);
});
api.MapDelete("/base-mappings/{id:int}",async(int id,IrpDb db)=>{var x=await db.BaseMappings.FindAsync(id);if(x is null)return Results.NotFound();db.BaseMappings.Remove(x);await db.SaveChangesAsync();return Results.NoContent();});
api.MapPost("/import/scale-preview-xlsx", async (HttpRequest request, IrpDb db) =>
{
    if (!request.HasFormContentType) return Results.BadRequest("فرمت ارسال فایل معتبر نیست.");
    var form = await request.ReadFormAsync();
    var file = form.Files.GetFile("file");
    if (file is null || file.Length == 0) return Results.BadRequest("فایل خالی است.");
    if (file.Length > 20 * 1024 * 1024) return Results.BadRequest("حداکثر اندازه فایل ۲۰ مگابایت است.");
    using var stream = file.OpenReadStream();
    using var book = new XLWorkbook(stream);
    var ws = book.Worksheets.FirstOrDefault();
    if (ws is null) return Results.BadRequest("کاربرگ یافت نشد.");
    var headerCells = ws.Row(1).CellsUsed()
        .Select(x => new { Key = ScaleHeaderKey(x.GetString()), Column = x.Address.ColumnNumber })
        .Where(x => !string.IsNullOrWhiteSpace(x.Key))
        .ToList();
    var duplicateHeaders = headerCells
        .GroupBy(x => x.Key, StringComparer.Ordinal)
        .Where(group => group.Count() > 1)
        .Select(group => group.Key)
        .ToArray();
    if (duplicateHeaders.Length > 0)
        return Results.BadRequest(new
        {
            message = "در سطر عنوان فایل، نام بعضی ستون‌ها تکراری است. عنوان ستون‌ها را یکتا کنید.",
            duplicateHeaders
        });
    if (headerCells.Count == 0)
        return Results.BadRequest("عنوان ستون‌ها در سطر اول فایل پیدا نشد.");
    var header = headerCells.ToDictionary(x => x.Key, x => x.Column, StringComparer.Ordinal);
    var aliases = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["نوع بار"] = ["نوع بار"], ["مبدأ"] = ["مبدأ", "مبدا"], ["مقصد"] = ["مقصد"], ["وزن"] = ["وزن"], ["ساعت"] = ["ساعت"],
        ["تاریخ"] = ["تاریخ"], ["پلاک"] = ["پلاک", "پلاک خودرو"],
        ["پله"] = ["پله"], ["بارگیری"] = ["بارگیری", "دستگاه بارگیری", "دستگاه بارکننده"]
    };
    int? Col(string key) => aliases[key].Select(ScaleHeaderKey).Where(header.ContainsKey).Select(x => (int?)header[x]).FirstOrDefault();
    var required = new[] { "نوع بار", "مبدأ", "مقصد", "وزن", "ساعت", "تاریخ", "پلاک" };
    var missing = required.Where(x => Col(x) is null).ToArray();
    if (missing.Length > 0) return Results.BadRequest(new { message = "ستون‌های الزامی فایل موجود نیست.", missing });
    var maps = await db.BaseMappings.AsNoTracking().ToDictionaryAsync(x => x.MatchKey, x => x);
    var activePellas = await db.Pellas.AsNoTracking().Where(x=>x.IsActive).Select(x=>x.Name).ToListAsync();
    var activeCategories = await db.BaseCategories.AsNoTracking().Where(x=>x.IsActive).ToDictionaryAsync(x=>x.Id,x=>x.Name);
    var activeDevices = await db.Devices.AsNoTracking().Where(x => x.IsActive).ToListAsync();
    var activeLoaders = activeDevices.Where(x=>string.Equals(x.WorkRole?.Trim(),"بارکننده",StringComparison.Ordinal)).ToList();
    var plates = activeDevices.Where(x => string.Equals(x.WorkRole?.Trim(),"بارگیرنده",StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(x.LicensePlateNormalized))
        .GroupBy(x => x.LicensePlateNormalized!).ToDictionary(x => x.Key, x => x.First().Code);
    var rows = new List<object>();
    var newlyDiscovered = new Dictionary<string, BaseMapping>(StringComparer.Ordinal);
    var last = ws.LastRowUsed()?.RowNumber() ?? 1;
    var ready = 0;
    for (var r = 2; r <= last; r++)
    {
        var cargo = ws.Cell(r, Col("نوع بار")!.Value).GetString().Trim();
        var origin = ws.Cell(r, Col("مبدأ")!.Value).GetString().Trim();
        var destination = ws.Cell(r, Col("مقصد")!.Value).GetString().Trim();
        var dateCell = ws.Cell(r, Col("تاریخ")!.Value);
        var timeCell = ws.Cell(r, Col("ساعت")!.Value);
        var plate = ws.Cell(r, Col("پلاک")!.Value).GetString().Trim();
        var pella = Col("پله") is int pc ? ws.Cell(r, pc).GetString().Trim() : "";
        var loader = Col("بارگیری") is int lc ? ws.Cell(r, lc).GetString().Trim() : "";
        decimal weight = 0; DateOnly date = default; TimeOnly time = default;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(cargo)) errors.Add("نوع بار خالی است.");
        if (string.IsNullOrWhiteSpace(origin)) errors.Add("مبدأ خالی است.");
        if (string.IsNullOrWhiteSpace(destination)) errors.Add("مقصد خالی است.");
        if (dateCell.TryGetValue<DateTime>(out var dt)) date = DateOnly.FromDateTime(dt);
        else if (!DateOnly.TryParse(dateCell.GetString().Trim(), out date)) errors.Add("تاریخ نامعتبر یا خالی است.");
        if (timeCell.TryGetValue<DateTime>(out var tm)) time = TimeOnly.FromDateTime(tm);
        else if (!TimeOnly.TryParse(timeCell.GetString().Trim(), out time)) errors.Add("ساعت نامعتبر یا خالی است.");
        if (!ws.Cell(r, Col("وزن")!.Value).TryGetValue<decimal>(out weight) || weight <= 0) errors.Add("وزن باید بزرگ‌تر از صفر باشد.");
        if (string.IsNullOrWhiteSpace(plate)) errors.Add("پلاک خالی است.");
        var carrier = plates.GetValueOrDefault(DevicePlateNormalizer.Normalize(plate)) ?? "";
        if (!string.IsNullOrWhiteSpace(plate) && string.IsNullOrWhiteSpace(carrier)) errors.Add("پلاک در دستگاه‌ها ثبت نشده است.");
        var loaderDevice = activeLoaders.FirstOrDefault(x => x.Code == loader || x.Name == loader);
        if (!string.IsNullOrWhiteSpace(loader) && loaderDevice is null) errors.Add("دستگاه بارگیری باید فعال و دارای نقش بارکننده باشد.");
        if (loaderDevice is not null) loader = loaderDevice.Code;
        if (string.IsNullOrWhiteSpace(pella)) errors.Add("انتخاب پله برای تعیین دسته‌بندی الزامی است.");
        else if (!activePellas.Contains(pella,StringComparer.Ordinal)) errors.Add("پله انتخاب‌شده در فهرست پله‌های فعال وجود ندارد؛ پله را اصلاح کنید.");
        var mapping = string.IsNullOrWhiteSpace(pella) || string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(destination) ? null : maps.GetValueOrDefault(ScaleMatchKey(cargo,origin,pella,destination));
        var categoryName = mapping?.BaseCategoryId is int mappedId && activeCategories.TryGetValue(mappedId,out var mappedName) ? mappedName : "";
        if (!string.IsNullOrWhiteSpace(cargo) && !string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(pella) && !string.IsNullOrWhiteSpace(destination) && activePellas.Contains(pella,StringComparer.Ordinal) && mapping is null)
        {
            errors.Add("برای این ترکیب مشخصات، دسته‌بندی تعریف نشده است؛ آن را در بخش دسته‌بندی‌ها ثبت کنید.");
            var key=ScaleMatchKey(cargo,origin,pella,destination);
            if(!newlyDiscovered.ContainsKey(key))
                newlyDiscovered[key]=new BaseMapping{CargoType=cargo,Origin=origin,Pella=pella,Destination=destination,MatchKey=key,BaseName="",BaseCategoryId=null};
        }
        if (mapping is not null && string.IsNullOrWhiteSpace(categoryName))
            errors.Add("برای این ترکیب مشخصات، دسته‌بندی فعال تخصیص نیافته است.");
        if (errors.Count == 0) ready++;
        rows.Add(new { row = r, service = r - 1, cargoType = cargo, origin, destination, weight, operationTime = time.ToString("HH:mm:ss"),
            operationDate = date == default ? "" : date.ToString("yyyy-MM-dd"), vehiclePlate = plate, pella,
            loadingDeviceCode = loader, baseCategoryName = categoryName, carrierDeviceCode = carrier, errors, canImport = errors.Count == 0 });
    }
    if(newlyDiscovered.Count>0)
    {
        var discoveredKeys=newlyDiscovered.Keys.ToArray();
        var existingKeys=await db.BaseMappings.AsNoTracking().Where(x=>discoveredKeys.Contains(x.MatchKey)).Select(x=>x.MatchKey).ToListAsync();
        var existingSet=existingKeys.ToHashSet(StringComparer.Ordinal);
        var additions=newlyDiscovered.Where(x=>!existingSet.Contains(x.Key)).Select(x=>x.Value).ToList();
        if(additions.Count>0){db.BaseMappings.AddRange(additions);await db.SaveChangesAsync();}
    }
    return Results.Ok(new { total = rows.Count, ready, rows,
        devices = activeLoaders.Select(x => new { code = x.Code, name = x.Name, workRole = x.WorkRole, type = x.Type }), pellas = activePellas });
}).DisableAntiforgery();

api.MapPost("/import/scale-finalize", async (ScaleImportFinalizeInput input, IrpDb db) =>
{
    if (input.Rows is null || input.Rows.Count == 0) return Results.BadRequest("ردیفی برای ثبت وجود ندارد.");
    if (input.Rows.Count > 10000) return Results.BadRequest("حداکثر ۱۰ هزار ردیف در هر بار قابل ثبت است.");
    var settings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    var maps = await db.BaseMappings.AsNoTracking().ToDictionaryAsync(x => x.MatchKey, x => x);
    var activePellas = await db.Pellas.AsNoTracking().Where(x=>x.IsActive).Select(x=>x.Name).ToListAsync();
    var carrierCodes = input.Rows.Select(x => x.CarrierDeviceCode).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
    var loaderCodes = input.Rows.Select(x => x.LoadingDeviceCode).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
    var devices = await db.Devices.Include(x => x.Contractor).Where(x => x.IsActive && (carrierCodes.Contains(x.Code) || loaderCodes.Contains(x.Code))).ToDictionaryAsync(x => x.Code);
    var raw = new List<RawScaleRecord>();
    foreach (var row in input.Rows)
    {
        if (string.IsNullOrWhiteSpace(row.CargoType) || string.IsNullOrWhiteSpace(row.VehiclePlate) || row.Weight <= 0)
            return Results.BadRequest("نوع بار، وزن و پلاک برای تمام ردیف‌ها الزامی است.");
        if (row.OperationDate == default || row.OperationTime == default)
            return Results.BadRequest("تاریخ و ساعت برای تمام ردیف‌ها الزامی است.");
        if (!devices.TryGetValue(row.CarrierDeviceCode, out var carrier)) return Results.BadRequest($"دستگاه متناظر با پلاک {row.VehiclePlate} فعال نیست.");
        if (!string.Equals(carrier.WorkRole?.Trim(),"بارگیرنده",StringComparison.Ordinal)) return Results.BadRequest($"دستگاه {carrier.Code} نقش بارگیرنده ندارد.");
        if (carrier.LicensePlateNormalized != DevicePlateNormalizer.Normalize(row.VehiclePlate)) return Results.BadRequest($"پلاک {row.VehiclePlate} با دستگاه تطبیق ندارد.");
        if (!string.IsNullOrWhiteSpace(row.LoadingDeviceCode) && (!devices.TryGetValue(row.LoadingDeviceCode,out var loader) || !string.Equals(loader.WorkRole?.Trim(),"بارکننده",StringComparison.Ordinal))) return Results.BadRequest($"دستگاه بارگیری {row.LoadingDeviceCode} باید فعال و دارای نقش بارکننده باشد.");
        if (carrier.Contractor is not null && !await ContractorAllowsOperationAsync(db, carrier.Contractor, row.OperationDate))
            return Results.BadRequest($"پیمانکار دستگاه {carrier.Code} در تاریخ عملیات مجاز نیست.");
        if (string.IsNullOrWhiteSpace(row.Origin) || string.IsNullOrWhiteSpace(row.Destination)) return Results.BadRequest($"برای نوع بار {row.CargoType}، مبدأ و مقصد الزامی هستند؛ ثبت انجام نشد.");
        if (string.IsNullOrWhiteSpace(row.Pella)) return Results.BadRequest($"برای نوع بار {row.CargoType} انتخاب پله الزامی است؛ ثبت انجام نشد.");
        if (!activePellas.Contains(row.Pella.Trim(),StringComparer.Ordinal)) return Results.BadRequest($"پله {row.Pella} ثبت نشده یا غیرفعال است؛ مقدار پله را اصلاح کنید.");
        var mapping = maps.GetValueOrDefault(ScaleMatchKey(row.CargoType,row.Origin ?? "",row.Pella ?? "",row.Destination ?? ""));
        if (mapping?.BaseCategoryId is not int categoryId) return Results.BadRequest($"برای ترکیب نوع بار «{row.CargoType}»، مبدأ «{row.Origin}»، پله «{row.Pella}» و مقصد «{row.Destination}» دسته‌بندی تعیین نشده است.");
        var baseCategoryName = await db.BaseCategories.Where(c=>c.Id==categoryId&&c.IsActive).Select(c=>c.Name).FirstOrDefaultAsync() ?? "";
        if (string.IsNullOrWhiteSpace(baseCategoryName)) return Results.BadRequest("دسته‌بندی تخصیص‌یافته غیرفعال است.");
        raw.Add(new RawScaleRecord
        {
            ServiceNumber = row.ServiceNumber, CargoType = row.CargoType.Trim(), OperationDate = row.OperationDate,
            OperationTime = row.OperationTime, Weight = row.Weight, VehiclePlate = row.VehiclePlate.Trim(), Origin = row.Origin?.Trim() ?? "",
            VehiclePlateNormalized = DevicePlateNormalizer.Normalize(row.VehiclePlate), Pella = row.Pella?.Trim() ?? "", Destination = row.Destination?.Trim() ?? "",
            BaseName = "", BaseCategoryName = baseCategoryName, CarrierDeviceCode = carrier.Code, LoadingDeviceCode = row.LoadingDeviceCode?.Trim() ?? ""
        });
    }
    var grouped = raw.Select(x => new {
        x.OperationDate, DeviceCode = x.CarrierDeviceCode, x.CargoType, x.Origin, x.Pella, x.Destination, x.BaseCategoryName, x.LoadingDeviceCode,
        Weight = settings.WeightUnit == "kg" ? x.Weight / 1000m : x.Weight
    }).GroupBy(x => new { x.OperationDate, x.DeviceCode, x.CargoType, x.Origin, x.Pella, x.Destination, x.BaseCategoryName, x.LoadingDeviceCode });
    var operations = new List<WeightOperation>();
    foreach (var group in grouped)
    {
        var carrier = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Code == group.Key.DeviceCode);
        var loader = string.IsNullOrWhiteSpace(group.Key.LoadingDeviceCode) ? null : await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Code == group.Key.LoadingDeviceCode);
        var carrierRate = await FindCategoryRateAsync(db, group.Key.OperationDate, group.Key.BaseCategoryName, carrier?.WorkRole ?? "بارگیرنده", group.Key.DeviceCode);
        var loaderRate = loader is null ? null : await FindCategoryRateAsync(db, group.Key.OperationDate, group.Key.BaseCategoryName, loader.WorkRole, loader.Code);
        if (carrierRate is null) return Results.BadRequest($"تعرفه دسته‌بندی «{group.Key.BaseCategoryName}» برای دستگاه بارگیرنده «{group.Key.DeviceCode}» ثبت نشده است.");
        if (loader is not null && loaderRate is null) return Results.BadRequest($"تعرفه دسته‌بندی «{group.Key.BaseCategoryName}» برای دستگاه بارکننده «{loader.Code}» ثبت نشده است.");
        var totalWeight = group.Sum(x => x.Weight);
        var carrierAmount = totalWeight * carrierRate.Amount;
        var loaderAmount = totalWeight * (loaderRate?.Amount ?? 0m);
        operations.Add(new WeightOperation {
            OperationDate = group.Key.OperationDate, DeviceCode = group.Key.DeviceCode, LoadingDeviceCode = group.Key.LoadingDeviceCode,
            BaseName = "", BaseCategoryName = group.Key.BaseCategoryName, WorkGroup = group.Key.CargoType, CargoType = group.Key.CargoType,
            Origin = group.Key.Origin, Pella = group.Key.Pella, Destination = group.Key.Destination, Weight = totalWeight, Services = group.Count(),
            UnitRate = carrierRate.Amount, LoadingUnitRate = loaderRate?.Amount ?? 0m, LoadingAmount = loaderAmount,
            Amount = carrierAmount + loaderAmount, SourceReference = "SCALE_IMPORT"
        });
    }
    await using var tx = await db.Database.BeginTransactionAsync();
    db.RawScaleRecords.AddRange(raw);
    db.WeightOperations.AddRange(operations);
    await db.SaveChangesAsync();
    await tx.CommitAsync();
    return Results.Ok(new { imported = raw.Count, totalWeight = raw.Sum(x => x.Weight), totalServices = raw.Count, summaries = operations.Count });
}).DisableAntiforgery();
api.MapGet("/import/weight-template-xlsx",()=>{using var book=new XLWorkbook();var ws=book.Worksheets.Add("اطلاعات باسکول");var headers=new[]{"نوع بار","وزن","ساعت","تاریخ","پلاک","مبدأ","پله","مقصد","بارگیری"};for(int i=0;i<headers.Length;i++)ws.Cell(1,i+1).Value=headers[i];ws.Cell(2,1).Value="کلینکر";ws.Cell(2,2).Value=0;ws.Cell(2,3).Value="08:30:00";ws.Cell(2,4).Value="2026-12-08";ws.Cell(2,5).Value="12 ب 345 ایران 67";ws.Cell(2,6).Value="مبدأ نمونه";ws.Cell(2,7).Value="پله آزمایشی ۱";ws.Cell(2,8).Value="مقصد نمونه";ws.Columns().AdjustToContents();using var ms=new MemoryStream();book.SaveAs(ms);return Results.File(ms.ToArray(),"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","IRP-Scale-Import-Template.xlsx");});
api.MapGet("/export/weight-xlsx", async (DateOnly? from, DateOnly? to, IrpDb db) => {
    var q = db.WeightOperations.AsNoTracking();
    if (from is not null) q = q.Where(x => x.OperationDate >= from);
    if (to is not null) q = q.Where(x => x.OperationDate <= to);
    var rows = await q.OrderBy(x => x.OperationDate).ToListAsync();
    var settings = await db.CompanySettings.AsNoTracking().SingleAsync(x => x.Id == 1);
    using var book = new XLWorkbook(); var ws = book.Worksheets.Add("عملیات وزنی");
    var headers = new[] { "تاریخ", "کد دستگاه", "دسته‌بندی", "گروه کاری", "وزن", "خدمات", "نرخ", "مبلغ" };
    for (var i=0;i<headers.Length;i++) ws.Cell(1,i+1).Value = headers[i];
    for (var i=0;i<rows.Count;i++) { var x=rows[i]; ws.Cell(i+2,1).Value=x.OperationDate.ToString("yyyy-MM-dd"); ws.Cell(i+2,2).Value=x.DeviceCode; ws.Cell(i+2,3).Value=x.BaseCategoryName; ws.Cell(i+2,4).Value=x.WorkGroup; ws.Cell(i+2,5).Value=settings.WeightUnit == "kg" ? x.Weight * 1000m : x.Weight; ws.Cell(i+2,6).Value=x.Services; ws.Cell(i+2,7).Value=settings.CurrencyUnit == "toman" ? x.UnitRate / 10m : x.UnitRate; ws.Cell(i+2,8).Value=settings.CurrencyUnit == "toman" ? x.Amount / 10m : x.Amount; }
    ws.Columns().AdjustToContents(); using var ms = new MemoryStream(); book.SaveAs(ms);
    return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "IRP-Weight-Operations.xlsx");
});
static async Task<List<ContractorReportRow>> BuildContractorReportAsync(IrpDb db, DateOnly? from, DateOnly? to)
{
    var contractors = await db.Contractors.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
    var weightsQuery = from operation in db.WeightOperations.AsNoTracking()
                       join device in db.Devices.AsNoTracking() on operation.DeviceCode equals device.Code
                       where device.ContractorId != null
                       select new { operation, device.ContractorId };
    if (from is not null) weightsQuery = weightsQuery.Where(x => x.operation.OperationDate >= from);
    if (to is not null) weightsQuery = weightsQuery.Where(x => x.operation.OperationDate <= to);
    var weights = await weightsQuery.GroupBy(x => x.ContractorId!.Value)
        .Select(g => new { Id = g.Key, Weight = g.Sum(x => x.operation.Weight), Services = g.Sum(x => x.operation.Services), Amount = g.Sum(x => x.operation.Amount) })
        .ToDictionaryAsync(x => x.Id);

    var hoursQuery = from operation in db.HourOperations.AsNoTracking()
                     join device in db.Devices.AsNoTracking() on operation.DeviceCode equals device.Code
                     where device.ContractorId != null
                     select new { operation, device.ContractorId };
    if (from is not null) hoursQuery = hoursQuery.Where(x => x.operation.OperationDate >= from);
    if (to is not null) hoursQuery = hoursQuery.Where(x => x.operation.OperationDate <= to);
    var hours = await hoursQuery.GroupBy(x => x.ContractorId!.Value)
        .Select(g => new { Id = g.Key, Regular = g.Sum(x => x.operation.RegularHours), Overtime = g.Sum(x => x.operation.OvertimeHours), Amount = g.Sum(x => x.operation.Amount) })
        .ToDictionaryAsync(x => x.Id);

    var fuelQuery = from operation in db.FuelOperations.AsNoTracking()
                    join device in db.Devices.AsNoTracking() on operation.DeviceCode equals device.Code
                    where device.ContractorId != null
                    select new { operation, device.ContractorId };
    if (from is not null) fuelQuery = fuelQuery.Where(x => x.operation.OperationDate >= from);
    if (to is not null) fuelQuery = fuelQuery.Where(x => x.operation.OperationDate <= to);
    var fuels = await fuelQuery.GroupBy(x => x.ContractorId!.Value)
        .Select(g => new { Id = g.Key, Purchase = g.Sum(x => x.operation.Purchase), Consumption = g.Sum(x => x.operation.Consumption) })
        .ToDictionaryAsync(x => x.Id);

    var retentionPercent = await db.CompanySettings.AsNoTracking().Where(x => x.Id == 1).Select(x => x.RetentionPercent).SingleAsync();
    return contractors.Select(contractor =>
    {
        weights.TryGetValue(contractor.Id, out var w);
        hours.TryGetValue(contractor.Id, out var h);
        fuels.TryGetValue(contractor.Id, out var f);
        var weightAmount = w?.Amount ?? 0m;
        var hoursAmount = h?.Amount ?? 0m;
        var gross = weightAmount + hoursAmount;
        var retention = decimal.Round(gross * retentionPercent / 100m, 2);
        return new ContractorReportRow(
            contractor.Id, contractor.Name, contractor.NationalId,
            w?.Weight ?? 0m, w?.Services ?? 0,
            h?.Regular ?? 0m, h?.Overtime ?? 0m,
            weightAmount, hoursAmount, gross, retention, gross - retention,
            f?.Purchase ?? 0m, f?.Consumption ?? 0m);
    }).Where(x => x.Weight != 0 || x.Services != 0 || x.RegularHours != 0 || x.OvertimeHours != 0 || x.FuelPurchase != 0 || x.FuelConsumption != 0)
      .ToList();
}

static async Task<string?> RecalculateDailyHoursAsync(IrpDb db, DateOnly date, string deviceCode)
{
    var rows=await db.HourOperations.Where(x=>x.OperationDate==date&&x.DeviceCode==deviceCode).OrderBy(x=>x.StartTime).ThenBy(x=>x.Id).ToListAsync();
    if(rows.Count==0)return null;
    var device=await db.Devices.AsNoTracking().FirstOrDefaultAsync(x=>x.Code==deviceCode);
    if(device is null)return "دستگاه برای محاسبه تعرفه پیدا نشد.";
    var rates=await db.Rates.AsNoTracking().Where(x=>x.EffectiveDate<=date&&(x.DeviceCode==deviceCode||x.DeviceCode=="")).OrderByDescending(x=>x.EffectiveDate).ToListAsync();
    Rate? Find(string kind,string value,string type) =>
        rates.Where(x=>x.IdentifierType==kind&&x.IdentifierValue==value&&x.RateType==type).OrderByDescending(x=>x.DeviceCode==deviceCode).ThenByDescending(x=>x.EffectiveDate).FirstOrDefault()
        ?? rates.Where(x=>x.IdentifierType==kind&&x.IdentifierValue=="*"&&x.RateType==type).OrderByDescending(x=>x.DeviceCode==deviceCode).ThenByDescending(x=>x.EffectiveDate).FirstOrDefault();
    var deviceRegular=Find("نوع دستگاه",device.Type,"موظفی");
    var firstWorkRate=rows.Where(x=>x.IsApproved).Select(x=>Find("نوع کارکرد",x.WorkType,"موظفی")).FirstOrDefault(x=>x is not null);
    var quota=deviceRegular?.RegularHours??firstWorkRate?.RegularHours??0m;
    if(rows.Any(x=>x.IsApproved)&&quota<=0)return $"برای نوع دستگاه «{device.Type}» تعرفه موظفی با ساعت موظفی روزانه ثبت نشده است.";
    var remaining=quota;
    foreach(var row in rows)
    {
        var total=row.TotalHours>0?row.TotalHours:row.RegularHours+row.OvertimeHours;
        if(!row.IsApproved){row.RegularHours=0;row.OvertimeHours=0;row.RegularRate=0;row.OvertimeRate=0;row.Amount=0;continue;}
        var regular=Math.Min(total,remaining);var overtime=total-regular;remaining-=regular;
        var regularRate=Find("نوع کارکرد",row.WorkType,"موظفی")??deviceRegular;
        var overtimeRate=Find("نوع کارکرد",row.WorkType,"اضافه‌کاری")??Find("نوع دستگاه",device.Type,"اضافه‌کاری");
        if(regular>0&&regularRate is null)return $"تعرفه موظفی دستگاه «{deviceCode}» و نوع کارکرد «{row.WorkType}» ثبت نشده است.";
        if(overtime>0&&overtimeRate is null)return $"برای اضافه‌کاری دستگاه «{deviceCode}» تعرفه مستقل ثبت نشده است.";
        row.RegularHours=regular;row.OvertimeHours=overtime;row.RegularRate=regularRate?.Amount??0m;row.OvertimeRate=overtimeRate?.Amount??0m;
        row.Amount=decimal.Round(regular*row.RegularRate+overtime*row.OvertimeRate,2);
    }
    await db.SaveChangesAsync();return null;
}

static string ScaleHeaderKey(string value) => (value??"").Trim().Replace("ي","ی").Replace("ك","ک").Replace("‌"," ").ToLowerInvariant();
static string ScaleMatchKey(string cargo,string origin,string pella,string destination) => string.Join("|",new[]{cargo,origin,pella,destination}.Select(x=>System.Text.RegularExpressions.Regex.Replace((x??"").Normalize(System.Text.NormalizationForm.FormKC).Replace("ي","ی").Replace("ك","ک").Trim(),"\\s+"," ")).Select(x=>x.ToUpperInvariant()));
static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
static string? NormalizeIban(string? value) {
    var normalized = string.IsNullOrWhiteSpace(value) ? null : new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
    if (normalized is not null && !System.Text.RegularExpressions.Regex.IsMatch(normalized, @"^IR[0-9]{24}$"))
        throw new ArgumentException("شماره شبا باید با IR شروع شود و ۲۴ رقم داشته باشد.");
    return normalized;
}
static string? ValidateContractor(ContractorInput input) {
    if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 200) return "نام پیمانکار الزامی است و حداکثر ۲۰۰ نویسه می‌تواند باشد.";
    if (input.Address?.Length > 500 || input.Phone?.Length > 40 || input.NationalId?.Length > 20 || input.BankName?.Length > 100 || input.AccountNumber?.Length > 50) return "طول یکی از فیلدهای اطلاعات پیمانکار بیش از حد مجاز است.";
    if (!string.IsNullOrWhiteSpace(input.NationalId) && !System.Text.RegularExpressions.Regex.IsMatch(input.NationalId.Trim(), @"^[0-9۰-۹٠-٩]{10}$")) return "کد ملی باید ۱۰ رقم باشد.";
    if (input.ContractStartDate is DateOnly start && input.ContractEndDate is DateOnly end && end < start) return "تاریخ پایان قرارداد نمی‌تواند قبل از تاریخ شروع باشد.";
    try { _ = NormalizeIban(input.Iban); } catch (ArgumentException ex) { return ex.Message; }
    return null;
}
static async Task<bool> ContractorAllowsOperationAsync(IrpDb db, Contractor contractor, DateOnly operationDate) {
    if (contractor.ContractStartDate is DateOnly start && operationDate < start) return false;
    if (contractor.ContractEndDate is DateOnly end && operationDate > end) return false;
    var hasHistory = await db.ContractorStatusHistories.AnyAsync(x => x.ContractorId == contractor.Id);
    if (!hasHistory) return contractor.IsActive;
    var status = await db.ContractorStatusHistories.Where(x => x.ContractorId == contractor.Id && x.EffectiveFrom <= operationDate)
        .OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Id).FirstOrDefaultAsync();
    return status?.IsActive ?? false;
}

app.MapPost("/diagnostics/ingest", (DiagnosticIngestBatch batch, HttpContext context, ILogger<Program> logger) =>
{
    var remote = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    if (!DiagnosticIngestLimiter.TryAcquire(remote))
        return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    if (batch.Events is null || batch.Events.Count is < 1 or > 50 ||
        string.IsNullOrWhiteSpace(batch.SessionId) || batch.SessionId.Length > 80 ||
        string.IsNullOrWhiteSpace(batch.Version) || batch.Version.Length > 40)
        return Results.BadRequest(new { message = "Invalid diagnostic batch." });

    var safeEvents = new List<object>(batch.Events.Count);
    foreach (var item in batch.Events)
    {
        if (string.IsNullOrWhiteSpace(item.EventName) || item.EventName.Length > 120 ||
            item.Level is not ("info" or "warning" or "error" or "critical"))
            continue;
        var safeDetails = DiagnosticPayloadSanitizer.Sanitize(item.Details);
        safeEvents.Add(new
        {
            atUtc = item.AtUtc,
            eventName = item.EventName,
            level = item.Level,
            details = safeDetails
        });
    }
    if (safeEvents.Count == 0) return Results.BadRequest(new { message = "No valid diagnostic events." });

    var payload = JsonSerializer.Serialize(new
    {
        source = string.IsNullOrWhiteSpace(batch.Source) ? "arya-desktop" : batch.Source,
        sessionId = batch.SessionId,
        version = batch.Version,
        receivedAtUtc = DateTimeOffset.UtcNow,
        events = safeEvents
    });
    var highestLevel = batch.Events.Any(x => x.Level == "critical") ? LogLevel.Critical
        : batch.Events.Any(x => x.Level == "error") ? LogLevel.Error
        : batch.Events.Any(x => x.Level == "warning") ? LogLevel.Warning : LogLevel.Information;
    logger.Log(highestLevel, "ARYA_CLIENT_DIAGNOSTICS {DiagnosticPayload}", payload);
    return Results.Accepted(value: new { accepted = safeEvents.Count });
}).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(262144));

app.Run();

public partial class Program { }

public sealed record CompanySettingsInput(string Language, string CalendarType, string CompanyName, string WeightUnit, string CurrencyUnit, decimal RetentionPercent);


internal sealed record IrpRequestSample(
    DateTimeOffset AtUtc, string RequestId, string Method, string Path,
    int StatusCode, long ElapsedMs);

internal static class IrpDiagnostics
{
    private const int Capacity = 1000;
    private static readonly System.Collections.Concurrent.ConcurrentQueue<IrpRequestSample> Samples = new();
    private static long TotalRequests;
    private static long FailedRequests;
    private static long SlowRequests;

    public static void Record(IrpRequestSample sample)
    {
        Samples.Enqueue(sample);
        Interlocked.Increment(ref TotalRequests);
        if (sample.StatusCode >= 400) Interlocked.Increment(ref FailedRequests);
        if (sample.ElapsedMs >= 1000) Interlocked.Increment(ref SlowRequests);
        while (Samples.Count > Capacity) Samples.TryDequeue(out _);
    }

    public static IReadOnlyList<IrpRequestSample> Recent(int take) =>
        Samples.ToArray().Reverse().Take(take).ToArray();

    public static object Snapshot() => new
    {
        totalRequests = Interlocked.Read(ref TotalRequests),
        failedRequests = Interlocked.Read(ref FailedRequests),
        slowRequestsOver1s = Interlocked.Read(ref SlowRequests),
        retainedSamples = Samples.Count,
        capacity = Capacity
    };
}


public sealed record DiagnosticIngestBatch(string SessionId, string Version, List<DiagnosticIngestEvent>? Events, string? Source = null);
public sealed record DiagnosticIngestEvent(DateTimeOffset AtUtc, string EventName, string Level, JsonElement? Details);

internal static class DiagnosticIngestLimiter
{
    private static readonly ConcurrentDictionary<string, (DateTime WindowStart, int Count)> Windows = new();
    public static bool TryAcquire(string key)
    {
        var now = DateTime.UtcNow;
        while (true)
        {
            var current = Windows.GetOrAdd(key, _ => (now, 0));
            var next = now - current.WindowStart >= TimeSpan.FromMinutes(1)
                ? (now, 1)
                : (current.WindowStart, current.Count + 1);
            if (next.Item2 > 30) return false;
            if (Windows.TryUpdate(key, next, current)) return true;
        }
    }
}

internal static class DiagnosticPayloadSanitizer
{
    private static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "token", "secret", "authorization", "cookie", "email", "phone", "mobile",
        "iban", "account", "nationalId", "address", "form", "value", "message", "inner", "url", "uri", "requestBody", "responseBody"
    };

    public static object? Sanitize(JsonElement? element)
    {
        if (element is null) return null;
        try { return Clean(element.Value, 0); } catch { return "[omitted]"; }
    }

    private static object? Clean(JsonElement value, int depth)
    {
        if (depth > 6) return "[depth-limit]";
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var obj = new Dictionary<string, object?>();
                foreach (var p in value.EnumerateObject())
                    obj[p.Name] = Blocked.Contains(p.Name) ? "[redacted]" : Clean(p.Value, depth + 1);
                return obj;
            case JsonValueKind.Array:
                return value.EnumerateArray().Take(30).Select(x => Clean(x, depth + 1)).ToArray();
            case JsonValueKind.String:
                var text = value.GetString() ?? "";
                text = System.Text.RegularExpressions.Regex.Replace(text, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", "[email]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(password|token|secret|authorization)\s*[:=]\s*[^\s,;]+", "$1=[redacted]");
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(C:\\Users\\)[^\\]+", "$1[user]");
                return text.Length > 1200 ? text[..1200] : text;
            case JsonValueKind.Number: return value.GetDouble();
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            default: return null;
        }
    }
}
