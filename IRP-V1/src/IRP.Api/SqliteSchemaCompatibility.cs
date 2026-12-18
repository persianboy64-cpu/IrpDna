using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace IRP.Api;

/// <summary>
/// Applies additive, data-preserving schema upgrades for existing SQLite installations.
/// EnsureCreated only creates a database when no tables exist; it does not upgrade old files.
/// </summary>
public static class SqliteSchemaCompatibility
{
    public static async Task EnsureAsync(IrpDb db, CancellationToken cancellationToken = default)
    {
        if (!string.Equals(db.Database.ProviderName, "Microsoft.EntityFrameworkCore.Sqlite", StringComparison.Ordinal))
            return;

        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere) await connection.OpenAsync(cancellationToken);
        try
        {
            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS "BaseMappings" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "CargoType" TEXT NOT NULL,
                    "Pella" TEXT NOT NULL,
                    "MatchKey" TEXT NOT NULL,
                    "BaseName" TEXT NOT NULL,
                    "BaseCategoryId" INTEGER NULL,
                    "UpdatedAtUtc" TEXT NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_BaseMappings_MatchKey" ON "BaseMappings" ("MatchKey");
                CREATE TABLE IF NOT EXISTS "CompanySettings" (
                    "Id" INTEGER NOT NULL PRIMARY KEY,
                    "Language" TEXT NOT NULL DEFAULT 'fa',
                    "CalendarType" TEXT NOT NULL DEFAULT 'jalali',
                    "CompanyName" TEXT NOT NULL DEFAULT '',
                    "WeightUnit" TEXT NOT NULL DEFAULT 'ton',
                    "CurrencyUnit" TEXT NOT NULL DEFAULT 'rial',
                    "RetentionPercent" NUMERIC NOT NULL DEFAULT 10,
                    "UpdatedAtUtc" TEXT NOT NULL DEFAULT ''
                );
                CREATE TABLE IF NOT EXISTS "RawScaleRecords" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "ServiceNumber" INTEGER NOT NULL DEFAULT 0,
                    "CargoType" TEXT NOT NULL,
                    "OperationDate" TEXT NOT NULL,
                    "OperationTime" TEXT NOT NULL,
                    "Weight" NUMERIC NOT NULL,
                    "VehiclePlate" TEXT NOT NULL,
                    "VehiclePlateNormalized" TEXT NOT NULL,
                    "Pella" TEXT NOT NULL,
                    "BaseName" TEXT NOT NULL,
                    "BaseCategoryName" TEXT NOT NULL DEFAULT '',
                    "CarrierDeviceCode" TEXT NOT NULL,
                    "LoadingDeviceCode" TEXT NOT NULL,
                    "CreatedAtUtc" TEXT NOT NULL
                );
                """, cancellationToken);

            await EnsureColumnAsync(connection, "Devices", "OwnerName", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Devices", "IdentityMode", "TEXT NOT NULL DEFAULT 'name'", cancellationToken);
            await EnsureColumnAsync(connection, "Devices", "LicensePlate", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Devices", "LicensePlateNormalized", "TEXT NULL", cancellationToken);

            await EnsureColumnAsync(connection, "Contractors", "Address", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Contractors", "Phone", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Contractors", "NationalId", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Contractors", "BankName", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Contractors", "AccountNumber", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Contractors", "Iban", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Contractors", "ContractStartDate", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "Contractors", "ContractEndDate", "TEXT NULL", cancellationToken);

            await EnsureColumnAsync(connection, "WeightOperations", "LoadingDeviceCode", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "WeightOperations", "OperationTime", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "WeightOperations", "CargoType", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "WeightOperations", "Origin", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "WeightOperations", "Pella", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "WeightOperations", "Destination", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "HourOperations", "StartTime", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "HourOperations", "EndTime", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "HourOperations", "BreakHours", "NUMERIC NOT NULL DEFAULT 0", cancellationToken);
            await EnsureColumnAsync(connection, "HourOperations", "WorkType", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "HourOperations", "IsApproved", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
            await EnsureColumnAsync(connection, "HourOperations", "Notes", "TEXT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "FuelOperations", "FuelType", "TEXT NOT NULL DEFAULT 'سوخت دولتی از شرکت نفت'", cancellationToken);
            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS "FuelTypes" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL,
                    "IsActive" INTEGER NOT NULL DEFAULT 1, "CreatedAtUtc" TEXT NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_FuelTypes_Name" ON "FuelTypes" ("Name");
                """, cancellationToken);
            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS "FuelPurchases" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT, "OperationDate" TEXT NOT NULL,
                    "FuelType" TEXT NOT NULL, "Quantity" NUMERIC NOT NULL, "UnitPrice" NUMERIC NOT NULL DEFAULT 0,
                    "TotalAmount" NUMERIC NOT NULL DEFAULT 0, "Supplier" TEXT NULL, "InvoiceNumber" TEXT NULL,
                    "Notes" TEXT NULL, "CreatedAtUtc" TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_FuelPurchases_OperationDate_FuelType" ON "FuelPurchases" ("OperationDate","FuelType");
                INSERT INTO "FuelPurchases" ("OperationDate","FuelType","Quantity","UnitPrice","TotalAmount","Supplier","InvoiceNumber","Notes","CreatedAtUtc")
                SELECT f."OperationDate",f."FuelType",f."Purchase",0,0,'سوابق قبلی',NULL,'مهاجرت خودکار خریدهای قدیمی',f."CreatedAtUtc"
                FROM "FuelOperations" f
                WHERE f."Purchase">0 AND NOT EXISTS (
                    SELECT 1 FROM "FuelPurchases" p
                    WHERE p."CreatedAtUtc"=f."CreatedAtUtc" AND p."OperationDate"=f."OperationDate"
                      AND p."Quantity"=f."Purchase" AND p."Notes"='مهاجرت خودکار خریدهای قدیمی'
                );
                CREATE TABLE IF NOT EXISTS "FinancialTransactions" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT, "TransactionDate" TEXT NOT NULL,
                    "Direction" TEXT NOT NULL, "Category" TEXT NOT NULL, "Amount" NUMERIC NOT NULL,
                    "Party" TEXT NULL, "Account" TEXT NULL, "Reference" TEXT NULL, "Description" TEXT NULL,
                    "CreatedAtUtc" TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_FinancialTransactions_TransactionDate_Direction_Category" ON "FinancialTransactions" ("TransactionDate","Direction","Category");
                """, cancellationToken);
            await EnsureColumnAsync(connection, "WeightOperations", "BaseCategoryName", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "RawScaleRecords", "ServiceNumber", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
            await EnsureColumnAsync(connection, "RawScaleRecords", "BaseCategoryName", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "BaseMappings", "BaseCategoryId", "INTEGER NULL", cancellationToken);
            await EnsureColumnAsync(connection, "CompanySettings", "Language", "TEXT NOT NULL DEFAULT 'fa'", cancellationToken);
            await EnsureColumnAsync(connection, "CompanySettings", "CalendarType", "TEXT NOT NULL DEFAULT 'jalali'", cancellationToken);
            await EnsureColumnAsync(connection, "CompanySettings", "CompanyName", "TEXT NOT NULL DEFAULT ''", cancellationToken);
            await EnsureColumnAsync(connection, "CompanySettings", "WeightUnit", "TEXT NOT NULL DEFAULT 'ton'", cancellationToken);
            await EnsureColumnAsync(connection, "CompanySettings", "CurrencyUnit", "TEXT NOT NULL DEFAULT 'rial'", cancellationToken);
            await EnsureColumnAsync(connection, "CompanySettings", "RetentionPercent", "NUMERIC NOT NULL DEFAULT 10", cancellationToken);
            await EnsureColumnAsync(connection, "CompanySettings", "UpdatedAtUtc", "TEXT NOT NULL DEFAULT ''", cancellationToken);

            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS "OperationAuditEntries" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "EntityType" TEXT NOT NULL,
                    "EntityId" INTEGER NOT NULL,
                    "Action" TEXT NOT NULL,
                    "Username" TEXT NOT NULL DEFAULT 'system',
                    "OccurredAtUtc" TEXT NOT NULL,
                    "BeforeJson" TEXT NULL,
                    "AfterJson" TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_OperationAuditEntries_OccurredAtUtc_Id"
                    ON "OperationAuditEntries" ("OccurredAtUtc", "Id");
                """, cancellationToken);

            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS "ContractorStatusHistories" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "ContractorId" INTEGER NOT NULL REFERENCES "Contractors"("Id") ON DELETE CASCADE,
                    "IsActive" INTEGER NOT NULL,
                    "EffectiveFrom" TEXT NOT NULL,
                    "CreatedAtUtc" TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_ContractorStatusHistories_ContractorId_EffectiveFrom"
                    ON "ContractorStatusHistories" ("ContractorId", "EffectiveFrom");
                INSERT INTO "ContractorStatusHistories" ("ContractorId", "IsActive", "EffectiveFrom", "CreatedAtUtc")
                SELECT c."Id", 0, date('now'), strftime('%Y-%m-%dT%H:%M:%fZ','now')
                FROM "Contractors" c
                WHERE c."IsActive" = 0
                  AND NOT EXISTS (SELECT 1 FROM "ContractorStatusHistories" h WHERE h."ContractorId" = c."Id");

                CREATE TABLE IF NOT EXISTS "Pellas" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "Name" TEXT NOT NULL,
                    "IsActive" INTEGER NOT NULL DEFAULT 1,
                    "CreatedAtUtc" TEXT NOT NULL,
                    "UpdatedAtUtc" TEXT NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Pellas_Name" ON "Pellas" ("Name");

                CREATE TABLE IF NOT EXISTS "BaseCategories" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "Name" TEXT NOT NULL,
                    "IsActive" INTEGER NOT NULL DEFAULT 1,
                    "CreatedAtUtc" TEXT NOT NULL,
                    "UpdatedAtUtc" TEXT NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_BaseCategories_Name" ON "BaseCategories" ("Name");

                CREATE TABLE IF NOT EXISTS "CompanySettings" (
                    "Id" INTEGER NOT NULL PRIMARY KEY,
                    "Language" TEXT NOT NULL,
                    "CalendarType" TEXT NOT NULL,
                    "CompanyName" TEXT NOT NULL,
                    "WeightUnit" TEXT NOT NULL,
                    "CurrencyUnit" TEXT NOT NULL,
                    "RetentionPercent" NUMERIC NOT NULL,
                    "UpdatedAtUtc" TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS "FuelOperations" (
                    "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "OperationDate" TEXT NOT NULL,
                    "DeviceCode" TEXT NOT NULL,
                    "Purchase" NUMERIC NOT NULL DEFAULT 0,
                    "Consumption" NUMERIC NOT NULL DEFAULT 0,
                    "CreatedAtUtc" TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_FuelOperations_OperationDate_DeviceCode"
                    ON "FuelOperations" ("OperationDate", "DeviceCode");
                CREATE INDEX IF NOT EXISTS "IX_Devices_ContractorId" ON "Devices" ("ContractorId");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Devices_LicensePlateNormalized"
                    ON "Devices" ("LicensePlateNormalized")
                    WHERE "LicensePlateNormalized" IS NOT NULL;
                CREATE INDEX IF NOT EXISTS "IX_WeightOperations_OperationDate_DeviceCode_BaseName"
                    ON "WeightOperations" ("OperationDate", "DeviceCode", "BaseName");
                CREATE INDEX IF NOT EXISTS "IX_HourOperations_OperationDate_DeviceCode"
                    ON "HourOperations" ("OperationDate", "DeviceCode");
                CREATE INDEX IF NOT EXISTS "IX_RawScaleRecords_OperationDate_VehiclePlateNormalized"
                    ON "RawScaleRecords" ("OperationDate", "VehiclePlateNormalized");
                """, cancellationToken);
        }
        finally
        {
            if (openedHere) await connection.CloseAsync();
        }
    }

    private static async Task EnsureColumnAsync(
        System.Data.Common.DbConnection connection,
        string table,
        string column,
        string definition,
        CancellationToken cancellationToken)
    {
        await using var check = connection.CreateCommand();
        check.CommandText = $"PRAGMA table_info(\"{table}\")";
        await using var reader = await check.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return;
        }
        await reader.DisposeAsync();

        await using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition}";
        await alter.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        System.Data.Common.DbConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
