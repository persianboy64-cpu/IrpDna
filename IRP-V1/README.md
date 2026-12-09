# سامانه هوشمند مدیریت پیمانکار آریا

نسخه آزمایشی سامانه مدیریت عملیات و گزارش‌های پیمانکاران.

This is the first working server-side slice of IRP. It is not a mock UI: it persists contractors, devices, rates, weight operations and hour records in PostgreSQL; calculates weight-operation amounts using the latest effective rate; produces summary totals with the 10% retention; and imports/exports Excel workbooks.

## Included now
- ASP.NET Core 10 API and Persian RTL browser interface
- PostgreSQL persistence
- JWT login with seeded first administrator
- Contractor and device registration
- Effective-date rate lookup (device-specific rate wins over general rate on the same effective date)
- Weight and hour operation entry
- Summary report: weight, services, hours, gross, 10% retention and net
- XLSX weight-operation import with all-or-nothing validation
- XLSX export
- Docker Compose deployment

## Run with Docker
1. Copy `.env.example` to `.env`.
2. Replace all three secrets/passwords. Use a unique random JWT signing key of at least 32 characters.
3. Run `docker compose up --build -d`.
4. Open `http://localhost:8080`, sign in with the administrator credentials from `.env`.
5. Health check: `http://localhost:8080/health`.

For production, put the service behind a TLS reverse proxy or VPN/ZTNA gateway. Do not expose PostgreSQL to the Internet. Configure HTTPS, firewall rules, backups, monitoring and a managed identity policy before enabling remote users. The built-in JWT user table is the MVP identity provider; production deployment should connect to the organization's OIDC provider and enforce MFA. The desktop client is built with Avalonia and can be launched with `dotnet run --project src/IRP.Desktop/IRP.Desktop.csproj`; set `IRP_API_URL` if the API is not at `http://localhost:8080`.

## Excel import contract
The first worksheet must contain these exact headers: `تاریخ`, `کد دستگاه`, `مبنا`, `وزن`, `خدمات`, `گروه کاری`. Dates are ISO Gregorian `yyyy-MM-dd` in this initial importer. The importer validates every row and commits none if any row is invalid. All referenced devices must already exist.

## Important calculation boundary
This initial engine implements a documented baseline, not a claim of full parity with every legacy VBA/Power Query edge case. The exact legacy rules still require the complete workbook, all dependent VBA modules and standalone M queries, plus regression fixtures. In particular, hourly tariff calculation, Jalali date parsing, fuel reconciliation, device-role exclusions, pella/base special cases and finalized statement locking are not yet migrated.

## Next implementation increments
1. Import the remaining source modules and create legacy-vs-new regression fixtures.
2. Complete hourly, special-work and fuel engines.
3. Add role/permission administration and audit history.
4. Add OIDC/MFA, TLS reverse proxy and hybrid disaster-recovery automation.
5. Add Avalonia desktop client against the same API.
6. Load-test 50/100 concurrent sessions and tune PostgreSQL/API capacity.

## Development
```bash
dotnet restore src/IRP.Api/IRP.Api.csproj
dotnet build src/IRP.Api/IRP.Api.csproj -c Release
```
The database is initialized for this MVP with `EnsureCreated`. Before production, replace this with versioned EF Core migrations and a controlled migration job.


## Build validation
GitHub Actions workflow: `/.github/workflows/irp-v1.yml` builds both the API and Avalonia desktop client on pull requests.

CI note: dependency advisories from the first run were addressed with patched package versions.


## مدیریت سوخت
- ثبت گردش سوخت بر اساس تاریخ و کد دستگاه، با دو مقدار مستقل خرید و مصرف (لیتر).
- محاسبه مانده هر دستگاه از گردش تجمعی خرید منهای مصرف؛ مانده به‌صورت دستی ویرایش نمی‌شود.
- جست‌وجو، فیلتر بازه تاریخ، ویرایش و حذف گردش‌ها از صفحه «مدیریت سوخت».
- APIهای محافظت‌شده: `GET/POST /api/operations/fuel` و `PUT/DELETE /api/operations/fuel/{id}`.
