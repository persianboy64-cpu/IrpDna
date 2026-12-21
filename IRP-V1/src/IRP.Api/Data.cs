using Microsoft.EntityFrameworkCore;

namespace IRP.Api;

public sealed class IrpDb(DbContextOptions<IrpDb> options) : DbContext(options)
{
    public DbSet<Contractor> Contractors => Set<Contractor>();
    public DbSet<ContractorStatusHistory> ContractorStatusHistories => Set<ContractorStatusHistory>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Rate> Rates => Set<Rate>();
    public DbSet<WeightOperation> WeightOperations => Set<WeightOperation>();
    public DbSet<BaseMapping> BaseMappings => Set<BaseMapping>();
    public DbSet<Pella> Pellas => Set<Pella>();
    public DbSet<BaseCategory> BaseCategories => Set<BaseCategory>();
    public DbSet<RawScaleRecord> RawScaleRecords => Set<RawScaleRecord>();
    public DbSet<HourOperation> HourOperations => Set<HourOperation>();
    public DbSet<FuelOperation> FuelOperations => Set<FuelOperation>();
    public DbSet<FuelPurchase> FuelPurchases => Set<FuelPurchase>();
    public DbSet<FuelTypeDefinition> FuelTypes => Set<FuelTypeDefinition>();
    public DbSet<FinancialTransaction> FinancialTransactions => Set<FinancialTransaction>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
    public DbSet<OperationAuditEntry> OperationAuditEntries => Set<OperationAuditEntry>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<CompanySettings>().HasKey(x => x.Id);
        b.Entity<OperationAuditEntry>().HasIndex(x => new { x.OccurredAtUtc, x.Id });
        b.Entity<OperationAuditEntry>().Property(x => x.EntityType).HasMaxLength(30);
        b.Entity<OperationAuditEntry>().Property(x => x.Action).HasMaxLength(20);
        b.Entity<OperationAuditEntry>().Property(x => x.Username).HasMaxLength(80);
        b.Entity<CompanySettings>().Property(x => x.CompanyName).HasMaxLength(200);
        b.Entity<Contractor>().HasIndex(x => x.Name).IsUnique();
        b.Entity<AppUser>().HasIndex(x => x.Username).IsUnique();
        b.Entity<Contractor>().Property(x => x.Name).HasMaxLength(200);
        b.Entity<Contractor>().Property(x => x.Address).HasMaxLength(500);
        b.Entity<Contractor>().Property(x => x.Phone).HasMaxLength(40);
        b.Entity<Contractor>().Property(x => x.NationalId).HasMaxLength(20);
        b.Entity<Contractor>().Property(x => x.BankName).HasMaxLength(100);
        b.Entity<Contractor>().Property(x => x.AccountNumber).HasMaxLength(50);
        b.Entity<Contractor>().Property(x => x.Iban).HasMaxLength(34);
        b.Entity<ContractorStatusHistory>().HasIndex(x => new { x.ContractorId, x.EffectiveFrom });
        b.Entity<Device>().HasIndex(x => x.Code).IsUnique();
        b.Entity<Device>().HasIndex(x => x.ContractorId);
        b.Entity<Device>().Property(x => x.OwnerName).HasMaxLength(200);
        b.Entity<Device>().Property(x => x.IdentityMode).HasMaxLength(12).HasDefaultValue("name");
        b.Entity<Device>().Property(x => x.LicensePlate).HasMaxLength(40);
        b.Entity<Device>().Property(x => x.LicensePlateNormalized).HasMaxLength(40);
        b.Entity<Device>().HasIndex(x => x.LicensePlateNormalized).IsUnique().HasFilter("\"LicensePlateNormalized\" IS NOT NULL");
        b.Entity<Rate>().HasIndex(x => new { x.EffectiveDate, x.DeviceCode, x.RateType });
        b.Entity<WeightOperation>().HasIndex(x => new { x.OperationDate, x.DeviceCode, x.BaseName });
        b.Entity<BaseMapping>().HasIndex(x => x.MatchKey).IsUnique();
        b.Entity<Pella>().HasIndex(x => x.Name).IsUnique();
        b.Entity<Pella>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<BaseCategory>().HasIndex(x => x.Name).IsUnique();
        b.Entity<BaseCategory>().Property(x => x.Name).HasMaxLength(150);
        b.Entity<BaseMapping>().Property(x => x.MatchKey).HasMaxLength(1000);
        b.Entity<BaseMapping>().Property(x => x.Origin).HasMaxLength(200);
        b.Entity<BaseMapping>().Property(x => x.Destination).HasMaxLength(200);
        b.Entity<RawScaleRecord>().HasIndex(x => new { x.OperationDate, x.VehiclePlateNormalized });
        b.Entity<HourOperation>().HasIndex(x => new { x.OperationDate, x.DeviceCode });
        b.Entity<FuelOperation>().HasIndex(x => new { x.OperationDate, x.DeviceCode });
        b.Entity<FuelOperation>().Property(x => x.Purchase).HasPrecision(18, 3);
        b.Entity<FuelOperation>().Property(x => x.Consumption).HasPrecision(18, 3);
        b.Entity<FuelOperation>().Property(x => x.FuelType).HasMaxLength(100);
        b.Entity<FuelTypeDefinition>().HasIndex(x => x.Name).IsUnique();
        b.Entity<FuelTypeDefinition>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<FuelPurchase>().Property(x => x.Quantity).HasPrecision(18, 3);
        b.Entity<FuelPurchase>().Property(x => x.UnitPrice).HasPrecision(18, 2);
        b.Entity<FuelPurchase>().Property(x => x.TotalAmount).HasPrecision(18, 2);
        b.Entity<FinancialTransaction>().Property(x => x.Amount).HasPrecision(18, 2);
        b.Entity<FinancialTransaction>().HasIndex(x => new { x.TransactionDate, x.Direction, x.Category });
        b.Entity<WeightOperation>().Property(x => x.Weight).HasPrecision(18, 3);
        b.Entity<WeightOperation>().Property(x => x.UnitRate).HasPrecision(18, 2);
        b.Entity<WeightOperation>().Property(x => x.Amount).HasPrecision(18, 2);
        b.Entity<Rate>().Property(x => x.Amount).HasPrecision(18, 2);
        b.Entity<Rate>().Property(x => x.RegularHours).HasPrecision(10, 2);
        b.Entity<WeightOperation>().Property(x => x.LoadingUnitRate).HasPrecision(18, 2);
        b.Entity<WeightOperation>().Property(x => x.LoadingAmount).HasPrecision(18, 2);
        b.Entity<HourOperation>().Property(x => x.TotalHours).HasPrecision(10, 2);
        b.Entity<HourOperation>().Property(x => x.RegularRate).HasPrecision(18, 2);
        b.Entity<HourOperation>().Property(x => x.OvertimeRate).HasPrecision(18, 2);
        b.Entity<HourOperation>().Property(x => x.RegularHours).HasPrecision(10, 2);
        b.Entity<HourOperation>().Property(x => x.OvertimeHours).HasPrecision(10, 2);
        b.Entity<HourOperation>().Property(x => x.Amount).HasPrecision(18, 2);
    }
}

public sealed class Contractor {
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? NationalId { get; set; }
    public string? BankName { get; set; }
    public string? AccountNumber { get; set; }
    public string? Iban { get; set; }
    public DateOnly? ContractStartDate { get; set; }
    public DateOnly? ContractEndDate { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed class ContractorStatusHistory {
    public long Id { get; set; }
    public int ContractorId { get; set; }
    public bool IsActive { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
public sealed class Device { public int Id { get; set; } public string Code { get; set; } = ""; public string Name { get; set; } = ""; public string Type { get; set; } = ""; public string WorkRole { get; set; } = ""; public int? ContractorId { get; set; } public Contractor? Contractor { get; set; } public string? OwnerName { get; set; } public string IdentityMode { get; set; } = "name"; public string? LicensePlate { get; set; } public string? LicensePlateNormalized { get; set; } public bool IsActive { get; set; } = true; }
public sealed class Rate { public int Id { get; set; } public DateOnly EffectiveDate { get; set; } public string IdentifierType { get; set; } = "نوع دستگاه"; public string IdentifierValue { get; set; } = ""; public string DeviceCode { get; set; } = ""; public string RateType { get; set; } = "وزنی"; public decimal RegularHours { get; set; } public decimal Amount { get; set; } }
public sealed class WeightOperation { public long Id { get; set; } public DateOnly OperationDate { get; set; } public TimeOnly? OperationTime { get; set; } public string CargoType { get; set; } = ""; public string Origin { get; set; } = ""; public string Pella { get; set; } = ""; public string Destination { get; set; } = ""; public string DeviceCode { get; set; } = ""; public string LoadingDeviceCode { get; set; } = ""; public string BaseName { get; set; } = ""; public string BaseCategoryName { get; set; } = ""; public string WorkGroup { get; set; } = ""; public decimal Weight { get; set; } public int Services { get; set; } public decimal UnitRate { get; set; } public decimal LoadingUnitRate { get; set; } public decimal LoadingAmount { get; set; } public decimal Amount { get; set; } public string? SourceReference { get; set; } public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class Pella { public int Id { get; set; } public string Name { get; set; } = ""; public bool IsActive { get; set; } = true; public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class BaseCategory { public int Id { get; set; } public string Name { get; set; } = ""; public bool IsActive { get; set; } = true; public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class BaseMapping { public int Id { get; set; } public string CargoType { get; set; } = ""; public string Origin { get; set; } = ""; public string Pella { get; set; } = ""; public string Destination { get; set; } = ""; public string MatchKey { get; set; } = ""; public string BaseName { get; set; } = ""; public int? BaseCategoryId { get; set; } public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class RawScaleRecord { public long Id { get; set; } public int ServiceNumber { get; set; } public string CargoType { get; set; } = ""; public string Origin { get; set; } = ""; public DateOnly OperationDate { get; set; } public TimeOnly OperationTime { get; set; } public decimal Weight { get; set; } public string VehiclePlate { get; set; } = ""; public string VehiclePlateNormalized { get; set; } = ""; public string Pella { get; set; } = ""; public string Destination { get; set; } = ""; public string BaseName { get; set; } = ""; public string BaseCategoryName { get; set; } = ""; public string CarrierDeviceCode { get; set; } = ""; public string LoadingDeviceCode { get; set; } = ""; public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class HourOperation { public long Id { get; set; } public DateOnly OperationDate { get; set; } public string DeviceCode { get; set; } = ""; public TimeOnly? StartTime { get; set; } public TimeOnly? EndTime { get; set; } public decimal BreakHours { get; set; } public string WorkType { get; set; } = ""; public bool IsApproved { get; set; } public string? Notes { get; set; } public decimal RegularHours { get; set; } public decimal OvertimeHours { get; set; } public decimal TotalHours { get; set; } public decimal RegularRate { get; set; } public decimal OvertimeRate { get; set; } public decimal Amount { get; set; } public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class FuelOperation { public long Id { get; set; } public DateOnly OperationDate { get; set; } public string DeviceCode { get; set; } = ""; public decimal Purchase { get; set; } public decimal Consumption { get; set; } public string FuelType { get; set; } = "سوخت دولتی از شرکت نفت"; public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class FuelTypeDefinition { public int Id { get; set; } public string Name { get; set; } = ""; public bool IsActive { get; set; } = true; public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class FuelPurchase { public long Id { get; set; } public DateOnly OperationDate { get; set; } public string FuelType { get; set; } = ""; public decimal Quantity { get; set; } public decimal UnitPrice { get; set; } public decimal TotalAmount { get; set; } public string? Supplier { get; set; } public string? InvoiceNumber { get; set; } public string? Notes { get; set; } public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class FinancialTransaction { public long Id { get; set; } public DateOnly TransactionDate { get; set; } public string Direction { get; set; } = "expense"; public string Category { get; set; } = ""; public decimal Amount { get; set; } public string? Party { get; set; } public string? Account { get; set; } public string? Reference { get; set; } public string? Description { get; set; } public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow; }
public sealed class AppUser { public int Id { get; set; } public string Username { get; set; } = ""; public string PasswordHash { get; set; } = ""; public string Role { get; set; } = "Operator"; public bool IsActive { get; set; } = true; public string DashboardPreferencesJson { get; set; } = "{}"; }

public sealed class CompanySettings
{
    public int Id { get; set; } = 1;
    public string DashboardPreferencesJson { get; set; } = "{}";
    public string Language { get; set; } = "fa";
    public string CalendarType { get; set; } = "jalali";
    public string CompanyName { get; set; } = "";
    public string WeightUnit { get; set; } = "ton";
    public string CurrencyUnit { get; set; } = "rial";
    public decimal RetentionPercent { get; set; } = 10m;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class DevicePlateNormalizer
{
    public static string Normalize(string value)
    {
        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            var digit = ch switch
            {
                >= '\u06F0' and <= '\u06F9' => (char)('0' + ch - '\u06F0'),
                >= '\u0660' and <= '\u0669' => (char)('0' + ch - '\u0660'),
                _ => ch
            };
            if (char.IsLetterOrDigit(digit)) builder.Append(char.ToUpperInvariant(digit));
        }
        return builder.ToString();
    }
}

public sealed class FuelBalanceRow
{
    public long Id { get; set; }
    public DateOnly OperationDate { get; set; }
    public string DeviceCode { get; set; } = "";
    public string FuelType { get; set; } = "";
    public decimal Purchase { get; set; }
    public decimal Consumption { get; set; }
    public decimal Balance { get; set; }
}

public sealed record ContractorReportRow(
    int ContractorId, string ContractorName, string? NationalId,
    decimal Weight, int Services, decimal RegularHours, decimal OvertimeHours,
    decimal WeightAmount, decimal HoursAmount, decimal GrossAmount,
    decimal RetentionAmount, decimal NetAmount, decimal FuelPurchase, decimal FuelConsumption);


public sealed class OperationAuditEntry
{
    public long Id { get; set; }
    public string EntityType { get; set; } = "";
    public long EntityId { get; set; }
    public string Action { get; set; } = "";
    public string Username { get; set; } = "";
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
}

public static class OperationAudit
{
    public static OperationAuditEntry Create(string entityType, long entityId, string action, string? username, object? before, object? after, DateTime? occurredAtUtc = null)
        => new()
        {
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            Username = string.IsNullOrWhiteSpace(username) ? "system" : username.Trim(),
            OccurredAtUtc = occurredAtUtc ?? DateTime.UtcNow,
            BeforeJson = before is null ? null : System.Text.Json.JsonSerializer.Serialize(before, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
            AfterJson = after is null ? null : System.Text.Json.JsonSerializer.Serialize(after, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
        };
}
