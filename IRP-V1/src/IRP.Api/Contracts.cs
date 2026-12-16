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
public sealed record RateInput(DateOnly EffectiveDate, string DeviceCode, string RateType, decimal Amount);
public sealed record WeightInput(DateOnly OperationDate, string DeviceCode, string BaseName, string WorkGroup, decimal Weight, int Services, string? SourceReference = null, string? BaseCategoryName = null);
public sealed record HoursInput(DateOnly OperationDate, string DeviceCode, decimal RegularHours, decimal OvertimeHours);
public sealed record FuelInput(DateOnly OperationDate, string DeviceCode, decimal Purchase, decimal Consumption);
public sealed record LoginInput(string Username, string Password);
public sealed record TokenOutput(string AccessToken, string Username, string Role, DateTime ExpiresAtUtc);

public sealed record BaseMappingInput(string CargoType, string Pella, string BaseName, int? BaseCategoryId = null);
public sealed record BaseMappingKeyInput(string CargoType, string Pella);
public sealed record BaseMappingDiscoverInput(List<BaseMappingKeyInput> Items);
public sealed record PellaInput(string Name);
public sealed record BaseCategoryInput(string Name);
public sealed record ScaleImportRow(int ServiceNumber, string CargoType, DateOnly OperationDate, TimeOnly OperationTime, decimal Weight, string VehiclePlate, string? Pella, string? LoadingDeviceCode, string CarrierDeviceCode);
public sealed record ScaleImportFinalizeInput(List<ScaleImportRow> Rows);

public sealed record UserCreateInput(string Username, string Password, string Role);
public sealed record UserUpdateInput(string Username, string Role);
public sealed record UserStatusInput(bool IsActive);
public sealed record UserPasswordInput(string CurrentPassword, string NewPassword);
public sealed record UserResetPasswordInput(string NewPassword);
