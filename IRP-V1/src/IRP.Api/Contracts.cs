namespace IRP.Api;

public sealed record ContractorInput(
    string Name,
    string? Address = null,
    string? Phone = null,
    string? NationalId = null,
    string? BankName = null,
    string? AccountNumber = null,
    string? Iban = null,
    DateOnly? ContractStartDate = null,
    DateOnly? ContractEndDate = null);
public sealed record ContractorStatusInput(bool IsActive, DateOnly EffectiveFrom);
public sealed record DeviceInput(string Code, string? Name, string Type, string WorkRole, int? ContractorId, string? IdentityMode = "name", string? LicensePlate = null, string? OwnerName = null);
public sealed record DeviceStatusInput(bool IsActive);
public sealed record RateInput(DateOnly EffectiveDate, string IdentifierType, string IdentifierValue, string DeviceCode, string RateType, decimal RegularHours, decimal Amount);
public sealed record WeightInput(DateOnly OperationDate, string DeviceCode, string WorkGroup, decimal Weight, int Services, string? SourceReference = null, TimeOnly? OperationTime = null, string? CargoType = null, string? Origin = null, string? Pella = null, string? Destination = null);
public sealed record WeightExcelImportRow(int RowNumber, DateOnly OperationDate, TimeOnly OperationTime, string DeviceCode, string CargoType, decimal Weight, string Origin, string Pella, string Destination);
public sealed record WeightExcelImportFinalizeInput(List<WeightExcelImportRow> Rows);
public sealed record HoursInput(DateOnly OperationDate, string DeviceCode, decimal RegularHours, decimal OvertimeHours, TimeOnly? StartTime = null, TimeOnly? EndTime = null, decimal BreakHours = 0, string? WorkType = null, bool IsApproved = false, string? Notes = null);
public sealed record FuelInput(DateOnly OperationDate, string DeviceCode, decimal Purchase, decimal Consumption, string FuelType = "سوخت دولتی از شرکت نفت");
public sealed record FuelPurchaseInput(DateOnly OperationDate, string FuelType, decimal Quantity, decimal UnitPrice, string? Supplier = null, string? InvoiceNumber = null, string? Notes = null);
public sealed record FinancialTransactionInput(DateOnly TransactionDate, string Direction, string Category, decimal Amount, string? Party = null, string? Account = null, string? Reference = null, string? Description = null);
public sealed record LoginInput(string Username, string Password);
public sealed record TokenOutput(string AccessToken, string Username, string Role, DateTime ExpiresAtUtc);

public sealed record BaseMappingInput(string CargoType, string Origin, string Pella, string Destination, int? BaseCategoryId);
public sealed record BaseMappingKeyInput(string CargoType, string Origin, string Pella, string Destination);
public sealed record BaseMappingDiscoverInput(List<BaseMappingKeyInput> Items);
public sealed record PellaInput(string Name);
public sealed record BaseCategoryInput(string Name);
public sealed record ScaleImportRow(int ServiceNumber, string CargoType, DateOnly OperationDate, TimeOnly OperationTime, decimal Weight, string VehiclePlate, string? Pella, string? LoadingDeviceCode, string CarrierDeviceCode, string? Origin = null, string? Destination = null);
public sealed record ScaleImportFinalizeInput(List<ScaleImportRow> Rows);

public sealed record UserCreateInput(string Username, string Password, string Role);
public sealed record UserUpdateInput(string Username, string Role);
public sealed record UserStatusInput(bool IsActive);
public sealed record UserPasswordInput(string CurrentPassword, string NewPassword);
public sealed record UserResetPasswordInput(string NewPassword);

public sealed record FuelTypeInput(string Name);

public sealed record DashboardPreferencesInput(string PreferencesJson);
