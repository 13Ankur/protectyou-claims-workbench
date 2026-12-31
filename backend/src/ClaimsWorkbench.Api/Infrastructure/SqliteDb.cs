using Microsoft.Data.Sqlite;

namespace ClaimsWorkbench.Api.Infrastructure;

public sealed class AppStorageOptions
{
    public string DatabasePath { get; init; } = Path.Combine(AppContext.BaseDirectory, "data", "claims_workbench.db");
    public string UploadsPath { get; init; } = Path.Combine(AppContext.BaseDirectory, "uploads");
    public bool EnableBackgroundWorkers { get; init; } = true;
}

public sealed class SqliteConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(AppStorageOptions options)
    {
        var dir = Path.GetDirectoryName(options.DatabasePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
        Directory.CreateDirectory(options.UploadsPath);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = options.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 5
        }.ToString();
    }

    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;
            PRAGMA journal_mode = WAL;
            PRAGMA busy_timeout = 5000;
            """;
        cmd.ExecuteNonQuery();
        return connection;
    }
}

public static class DatabaseSchema
{
    public const string CreateTablesSql = """
        CREATE TABLE IF NOT EXISTS Policies (
            Id TEXT PRIMARY KEY,
            PolicyNumber TEXT NOT NULL UNIQUE,
            Market TEXT NOT NULL,
            LineOfBusiness TEXT NOT NULL,
            Currency TEXT NOT NULL,
            CoverageLimitMinor INTEGER NOT NULL,
            DeductibleMinor INTEGER NOT NULL,
            Status TEXT NOT NULL,
            EffectiveFrom TEXT NOT NULL,
            EffectiveTo TEXT NOT NULL,
            InsuredName TEXT NOT NULL,
            CoverageTier TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS Claimants (
            Id TEXT PRIMARY KEY,
            FullName TEXT NOT NULL,
            Email TEXT NOT NULL,
            Phone TEXT NOT NULL,
            PreferredLanguage TEXT NOT NULL,
            City TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS Repairers (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            Market TEXT NOT NULL,
            Specialty TEXT NOT NULL,
            ContactEmail TEXT NOT NULL,
            SlaTier TEXT NOT NULL,
            Phone TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS Claims (
            Id TEXT PRIMARY KEY,
            ClaimNumber TEXT NOT NULL UNIQUE,
            PolicyId TEXT NOT NULL,
            ClaimantId TEXT NOT NULL,
            RepairerId TEXT NULL,
            LineOfBusiness TEXT NOT NULL,
            Market TEXT NOT NULL,
            Currency TEXT NOT NULL,
            Status TEXT NOT NULL,
            Priority TEXT NOT NULL,
            AssignedAdjuster TEXT NOT NULL,
            IncidentSummary TEXT NOT NULL,
            IncidentLocation TEXT NOT NULL,
            IncidentDate TEXT NOT NULL,
            ReportedDate TEXT NOT NULL,
            SlaDueDate TEXT NOT NULL,
            GrossReserveMinor INTEGER NOT NULL,
            PaidToDateMinor INTEGER NOT NULL,
            SubrogationRecoveryMinor INTEGER NOT NULL,
            DeductibleMinor INTEGER NOT NULL,
            RowVersion INTEGER NOT NULL DEFAULT 1,
            CreatedAtUtc TEXT NOT NULL,
            UpdatedAtUtc TEXT NOT NULL,
            FOREIGN KEY (PolicyId) REFERENCES Policies(Id),
            FOREIGN KEY (ClaimantId) REFERENCES Claimants(Id),
            FOREIGN KEY (RepairerId) REFERENCES Repairers(Id)
        );

        CREATE INDEX IF NOT EXISTS IX_Claims_Market ON Claims(Market);
        CREATE INDEX IF NOT EXISTS IX_Claims_Status ON Claims(Status);
        CREATE INDEX IF NOT EXISTS IX_Claims_SlaDueDate ON Claims(SlaDueDate);
        CREATE INDEX IF NOT EXISTS IX_Claims_Adjuster ON Claims(AssignedAdjuster);

        CREATE TABLE IF NOT EXISTS ClaimEvents (
            Id TEXT PRIMARY KEY,
            ClaimId TEXT NOT NULL,
            EventType TEXT NOT NULL,
            Actor TEXT NOT NULL,
            Summary TEXT NOT NULL,
            MetadataJson TEXT NULL,
            CreatedAtUtc TEXT NOT NULL,
            FOREIGN KEY (ClaimId) REFERENCES Claims(Id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS IX_ClaimEvents_ClaimId ON ClaimEvents(ClaimId, CreatedAtUtc DESC);

        CREATE TABLE IF NOT EXISTS Documents (
            Id TEXT PRIMARY KEY,
            ClaimId TEXT NOT NULL,
            FileName TEXT NOT NULL,
            ContentType TEXT NOT NULL,
            SizeBytes INTEGER NOT NULL,
            Category TEXT NOT NULL,
            Sha256Checksum TEXT NOT NULL,
            ScanStatus TEXT NOT NULL,
            StorageKey TEXT NOT NULL,
            UploadedBy TEXT NOT NULL,
            UploadedAtUtc TEXT NOT NULL,
            ScannedAtUtc TEXT NULL,
            ScanNote TEXT NULL,
            FOREIGN KEY (ClaimId) REFERENCES Claims(Id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS IX_Documents_ScanStatus ON Documents(ScanStatus);

        CREATE TABLE IF NOT EXISTS RepairerMessages (
            Id TEXT PRIMARY KEY,
            ClaimId TEXT NOT NULL,
            RepairerId TEXT NOT NULL,
            Direction TEXT NOT NULL,
            Sender TEXT NOT NULL,
            Body TEXT NOT NULL,
            DeliveryStatus TEXT NOT NULL,
            AttemptCount INTEGER NOT NULL DEFAULT 0,
            LastError TEXT NULL,
            CreatedAtUtc TEXT NOT NULL,
            SentAtUtc TEXT NULL,
            FOREIGN KEY (ClaimId) REFERENCES Claims(Id) ON DELETE CASCADE,
            FOREIGN KEY (RepairerId) REFERENCES Repairers(Id)
        );

        CREATE INDEX IF NOT EXISTS IX_RepairerMessages_ClaimId ON RepairerMessages(ClaimId, CreatedAtUtc ASC);

        CREATE TABLE IF NOT EXISTS OutboxMessages (
            Id TEXT PRIMARY KEY,
            MessageType TEXT NOT NULL,
            AggregateId TEXT NOT NULL,
            PayloadJson TEXT NOT NULL,
            Status TEXT NOT NULL,
            AttemptCount INTEGER NOT NULL DEFAULT 0,
            MaxAttempts INTEGER NOT NULL DEFAULT 3,
            NextAttemptAtUtc TEXT NOT NULL,
            LastError TEXT NULL,
            CreatedAtUtc TEXT NOT NULL,
            UpdatedAtUtc TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_OutboxMessages_StatusNext ON OutboxMessages(Status, NextAttemptAtUtc);
        """;
}
