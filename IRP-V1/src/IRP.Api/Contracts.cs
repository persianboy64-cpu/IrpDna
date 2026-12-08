namespace IRP.Api;

public sealed record ContractorInput(string Name);
public sealed record DeviceInput(string Code, string? Name, string Type, string WorkRole, int? ContractorId, string? IdentityMode = "name", string? LicensePlate = null);
public sealed record RateInput(DateOnly EffectiveDate, string DeviceCode, string RateType, decimal Amount);
public sealed record WeightInput(DateOnly OperationDate, string DeviceCode, string BaseName, string WorkGroup, decimal Weight, int Services, string? SourceReference = null);
public sealed record HoursInput(DateOnly OperationDate, string DeviceCode, decimal RegularHours, decimal OvertimeHours);
public sealed record LoginInput(string Username, string Password);
public sealed record TokenOutput(string AccessToken, string Username, string Role, DateTime ExpiresAtUtc);
