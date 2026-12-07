using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace StudentManagement.Infrastructure.Persistence;

internal static class AcademicSchema
{
    internal const int Version = 1;

    public static async Task UpgradeAsync(ApplicationDbContext db, ILogger logger)
    {
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
            await db.Database.OpenConnectionAsync();

        try
        {
            await ExecuteAsync(connection, null, "PRAGMA busy_timeout = 5000;");
            var journalMode = (string?)await ScalarAsync(connection, null, "PRAGMA journal_mode = WAL;");
            if (journalMode is not ("wal" or "memory"))
                throw new InvalidOperationException($"Không bật được WAL cho SQLite (journal_mode={journalMode}).");

            // Replacing tables requires disabling enforcement outside the transaction.
            // Always validate the entire replacement before committing and re-enable enforcement.
            await ExecuteAsync(connection, null, "PRAGMA foreign_keys = OFF;");
            await using var transaction = connection.BeginTransaction(deferred: false);
            await ExecuteAsync(connection, transaction, MetadataSchema);

            var installedVersion = (long)(await ScalarAsync(connection, transaction,
                "SELECT COALESCE(MAX(Version), 0) FROM SchemaUpgradeVersions;"))!;
            if (installedVersion > Version)
                throw new InvalidOperationException("Phiên bản dữ liệu mới hơn phiên bản ứng dụng đang chạy.");

            var migrated = installedVersion < Version;
            if (migrated)
            {
                var migration = new LegacyAcademicMigration(connection, transaction);
                await migration.RunAsync(db.Database.GenerateCreateScript());
            }

            await EnsureGmailSchemaAsync(connection, transaction);
            await ValidateForeignKeysAsync(connection, transaction);
            await transaction.CommitAsync();
            if (migrated)
                await LogMigrationAsync(connection, logger);
        }
        finally
        {
            try
            {
                await ExecuteAsync(connection, null, "PRAGMA foreign_keys = ON;");
            }
            finally
            {
                if (openedHere)
                    await db.Database.CloseConnectionAsync();
            }
        }
    }

    private static async Task EnsureGmailSchemaAsync(SqliteConnection connection, SqliteTransaction transaction)
    {
        var userColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = CreateCommand(connection, transaction, "PRAGMA table_info(\"Users\");"))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                userColumns.Add(reader.GetString(1));
        }

        if (!userColumns.Contains("LinkedGmail"))
            await ExecuteAsync(connection, transaction, "ALTER TABLE \"Users\" ADD COLUMN \"LinkedGmail\" TEXT NULL COLLATE NOCASE;");

        if (!userColumns.Contains("GmailVerifiedAtUtc"))
            await ExecuteAsync(connection, transaction, "ALTER TABLE \"Users\" ADD COLUMN \"GmailVerifiedAtUtc\" TEXT NULL;");

        await ExecuteAsync(connection, transaction, """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_LinkedGmail"
            ON "Users" ("LinkedGmail") WHERE [LinkedGmail] IS NOT NULL;

            CREATE TABLE IF NOT EXISTS "EmailVerificationCode" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_EmailVerificationCode" PRIMARY KEY AUTOINCREMENT,
                "UserId" INTEGER NOT NULL,
                "TargetGmail" TEXT NOT NULL COLLATE NOCASE,
                "Purpose" TEXT NOT NULL,
                "CodeHash" TEXT NOT NULL,
                "CreatedAtUtc" TEXT NOT NULL,
                "ExpiresAtUtc" TEXT NOT NULL,
                "UsedAtUtc" TEXT NULL,
                "FailedAttempts" INTEGER NOT NULL DEFAULT 0,
                CONSTRAINT "FK_EmailVerificationCode_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS "IX_EmailVerificationCode_UserId_Purpose_CreatedAtUtc"
            ON "EmailVerificationCode" ("UserId", "Purpose", "CreatedAtUtc");

            CREATE TABLE IF NOT EXISTS "EmailDeliveryLog" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_EmailDeliveryLog" PRIMARY KEY AUTOINCREMENT,
                "UserId" INTEGER NULL,
                "RecipientGmail" TEXT NOT NULL COLLATE NOCASE,
                "Purpose" TEXT NOT NULL,
                "Subject" TEXT NOT NULL,
                "BodyPreview" TEXT NOT NULL,
                "DeliveryMode" TEXT NOT NULL,
                "ErrorMessage" TEXT NULL,
                "CreatedAtUtc" TEXT NOT NULL,
                CONSTRAINT "FK_EmailDeliveryLog_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
            );

            CREATE INDEX IF NOT EXISTS "IX_EmailDeliveryLog_CreatedAtUtc"
            ON "EmailDeliveryLog" ("CreatedAtUtc");
            """);

        var sessionColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = CreateCommand(connection, transaction, "PRAGMA table_info(\"ClassSession\");"))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                sessionColumns.Add(reader.GetString(1));
        }

        if (!sessionColumns.Contains("SubstituteInstructorId"))
            await ExecuteAsync(connection, transaction, "ALTER TABLE \"ClassSession\" ADD COLUMN \"SubstituteInstructorId\" INTEGER NULL REFERENCES \"Instructors\"(\"Id\") ON DELETE SET NULL;");
        if (!sessionColumns.Contains("ChangeType"))
            await ExecuteAsync(connection, transaction, "ALTER TABLE \"ClassSession\" ADD COLUMN \"ChangeType\" TEXT NOT NULL DEFAULT 'Normal';");
        if (!sessionColumns.Contains("ChangeReason"))
            await ExecuteAsync(connection, transaction, "ALTER TABLE \"ClassSession\" ADD COLUMN \"ChangeReason\" TEXT NULL;");
    }

    private static async Task ValidateForeignKeysAsync(SqliteConnection connection, SqliteTransaction transaction)
    {
        await using var command = CreateCommand(connection, transaction, "PRAGMA foreign_key_check;");
        await using var reader = await command.ExecuteReaderAsync();
        if (await reader.ReadAsync())
        {
            var row = reader.IsDBNull(1) ? "không có rowid" : reader.GetInt64(1).ToString();
            throw new InvalidOperationException(
                $"SQLite foreign_key_check: {reader.GetString(0)} ({row}) → {reader.GetString(2)}.");
        }
    }

    private static async Task LogMigrationAsync(SqliteConnection connection, ILogger logger)
    {
        await using (var command = CreateCommand(connection, null, """
            SELECT TableName, SourceCount, TargetCount
            FROM SchemaMigrationCounts WHERE Version = 1 ORDER BY TableName;
            """))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                logger.LogInformation("Migration {Version}: {Table}, {Before} → {After} bản ghi",
                    Version, reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2));
        }

        var issueCount = await ScalarAsync(connection, null,
            "SELECT COUNT(*) FROM SchemaMigrationIssues WHERE Version = 1;");
        if (issueCount is long count && count > 0)
            logger.LogInformation("Migration {Version}: {Count} liên kết cần Admin đối chiếu trong SchemaMigrationIssues",
                Version, count);
    }

    internal static SqliteCommand CreateCommand(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    internal static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        await using var command = CreateCommand(connection, transaction, sql);
        await command.ExecuteNonQueryAsync();
    }

    internal static async Task<object?> ScalarAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        await using var command = CreateCommand(connection, transaction, sql);
        return await command.ExecuteScalarAsync();
    }

    private const string MetadataSchema = """
        CREATE TABLE IF NOT EXISTS SchemaUpgradeVersions (
            Version INTEGER PRIMARY KEY,
            AppliedAtUtc TEXT NOT NULL,
            WasFresh INTEGER NOT NULL,
            SeedCompleted INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS SchemaMigrationCounts (
            Version INTEGER NOT NULL REFERENCES SchemaUpgradeVersions(Version),
            TableName TEXT NOT NULL,
            SourceCount INTEGER NOT NULL,
            TargetCount INTEGER NOT NULL,
            PRIMARY KEY (Version, TableName)
        );
        CREATE TABLE IF NOT EXISTS SchemaMigrationIssues (
            Version INTEGER NOT NULL REFERENCES SchemaUpgradeVersions(Version),
            SourceTable TEXT NOT NULL,
            SourceKey TEXT NOT NULL,
            Code TEXT NOT NULL,
            Detail TEXT NOT NULL,
            PRIMARY KEY (Version, SourceTable, SourceKey, Code)
        );
        CREATE TABLE IF NOT EXISTS SchemaMigrationLinks (
            Version INTEGER NOT NULL REFERENCES SchemaUpgradeVersions(Version),
            SourceTable TEXT NOT NULL,
            SourceId INTEGER NOT NULL,
            TargetTable TEXT NOT NULL,
            TargetId INTEGER NOT NULL,
            PRIMARY KEY (Version, SourceTable, SourceId, TargetTable)
        );
        """;
}
