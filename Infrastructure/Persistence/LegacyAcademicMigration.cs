using Microsoft.Data.Sqlite;

namespace StudentManagement.Infrastructure.Persistence;

internal sealed partial class LegacyAcademicMigration(SqliteConnection connection, SqliteTransaction transaction)
{
    private const int Version = AcademicSchema.Version;
    private const string UnknownCreatedAt = "'2026-01-01T00:00:00Z'";
    private static readonly (string Table, bool Archive)[] SourceTables =
    [
        ("Users", false), ("Roles", false), ("Students", false), ("Instructors", false), ("Courses", false),
        ("Enrollments", true), ("AttendanceRecords", true), ("CampusUpgrades", true),
        ("StudyProgram", false), ("Cohort", true), ("AcademicTerm", false), ("ClassSection", true),
        ("SectionEnrollment", true), ("Schedule", true), ("ClassSession", true), ("SessionMark", true),
        ("Exam", true), ("Assessment", true), ("Grade", true), ("AcademicRequest", true),
        ("AcademicChange", true), ("PortalSetting", false)
    ];

    private readonly HashSet<string> _sources = new(StringComparer.OrdinalIgnoreCase);

    public async Task RunAsync(string canonicalSchema)
    {
        foreach (var (table, _) in SourceTables)
        {
            if (await HasTableAsync(table))
                _sources.Add(table);
        }

        var fresh = _sources.Count == 0;
        await ExecuteAsync($"""
            INSERT INTO SchemaUpgradeVersions (Version, AppliedAtUtc, WasFresh)
            VALUES ({Version}, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), {(fresh ? 1 : 0)});
            """);

        await StageAsync();
        await ExecuteAsync(canonicalSchema);

        if (!fresh)
        {
            connection.CreateFunction("normalize_legacy_email", (string? email) => email?.Trim().ToLowerInvariant(),
                isDeterministic: true);
            try
            {
                await CopyAccountsAndCatalogAsync();
                await CopyAcademicDataAsync();
                await RecordLegacyLinksAsync();
                await RestoreSequencesAsync();
            }
            finally
            {
                connection.CreateFunction<string?, string?>("normalize_legacy_email", null);
            }
        }

        await ExecuteAsync("""
            CREATE TRIGGER TR_ClassSection_ActiveCapacity
            BEFORE UPDATE OF Capacity ON ClassSection
            WHEN NEW.Capacity < (
                SELECT COUNT(*) FROM SectionEnrollment WHERE SectionId = OLD.Id AND Status = 'Active'
            )
            BEGIN
                SELECT RAISE(ABORT, 'Capacity cannot be lower than the active enrollment count');
            END;
            """);

        await RecordCountsAsync();
        foreach (var table in _sources)
            await ExecuteAsync($"DROP TABLE {Source(table)};");
        await ExecuteAsync($"DROP TABLE IF EXISTS {Source("sqlite_sequence")};");
    }

    private async Task StageAsync()
    {
        if (await HasTableAsync("sqlite_sequence"))
            await ExecuteAsync($"CREATE TEMP TABLE {Identifier("_v1_sqlite_sequence")} AS SELECT * FROM main.sqlite_sequence;");

        foreach (var (table, archive) in SourceTables)
        {
            if (!_sources.Contains(table))
                continue;

            await ExecuteAsync($"""
                CREATE TEMP TABLE {Identifier("_v1_" + table)} AS SELECT * FROM main.{Identifier(table)};
                DROP TABLE main.{Identifier(table)};
                """);

            if (archive)
                await ExecuteAsync($"CREATE TABLE {Identifier("LegacyV1_" + table)} AS SELECT * FROM {Source(table)};");
        }
    }

    private async Task CopyAccountsAndCatalogAsync()
    {
        foreach (var table in new[] { "Users", "Students", "Instructors" })
        {
            if (!_sources.Contains(table))
                continue;

            var duplicates = await ReadTextAsync($"""
                SELECT group_concat(Ids, ' | ')
                FROM (
                    SELECT group_concat(Id) AS Ids FROM {Source(table)}
                    GROUP BY normalize_legacy_email(Email) HAVING COUNT(*) > 1
                );
                """);
            if (!string.IsNullOrEmpty(duplicates))
            {
                throw new InvalidOperationException(
                    $"{table}: trùng email sau chuẩn hóa theo nhóm ID [{duplicates}]. Cần xử lý trên bản sao trước khi nâng cấp.");
            }
        }

        await CopyAsync("Users", new()
        {
            ["Email"] = "normalize_legacy_email(s.Email)", ["IsActive"] = "1", ["TokenVersion"] = "''",
            ["MustChangePassword"] = "0", ["CreatedAtUtc"] = UnknownCreatedAt
        }, replace: ["Email"]);

        await CopyAsync("Roles", new()
        {
            ["CreatedAtUtc"] = UnknownCreatedAt, ["IsSystemRole"] = "0",
            ["CanViewStudents"] = "0", ["CanManageStudents"] = "0", ["CanDeleteStudents"] = "0",
            ["CanViewCourses"] = "0", ["CanManageCourses"] = "0", ["CanViewInstructors"] = "0",
            ["CanManageInstructors"] = "0", ["CanManageEnrollments"] = "0", ["CanViewAttendance"] = "0",
            ["CanManageAttendance"] = "0", ["CanManageUsersAndRoles"] = "0"
        });

        await CopyAsync("Courses");
        if (_sources.Contains("Courses") && (await GetColumnsAsync("temp", "_v1_Courses")).Contains("InstructorId"))
        {
            await ExecuteAsync($"""
                CREATE TABLE LegacyV1_CourseInstructors AS
                SELECT Id AS CourseId, InstructorId FROM {Source("Courses")} WHERE InstructorId IS NOT NULL;
                """);
        }

        await CopyProfilesAsync("Students", "Student");
        await CopyProfilesAsync("Instructors", "Instructor");
    }

    private async Task CopyProfilesAsync(string table, string role)
    {
        if (!_sources.Contains(table))
            return;

        var columns = await GetColumnsAsync("temp", "_v1_" + table);
        var explicitUserId = columns.Contains("UserId") ? "p.UserId" : "NULL";
        var candidates = $"_v1_{table}_profile_candidates";
        var candidateTable = "temp." + Identifier(candidates);
        await ExecuteAsync($"""
            CREATE TEMP TABLE {Identifier(candidates)} AS
            SELECT p.Id AS ProfileId, {explicitUserId} AS ExplicitUserId,
                CASE WHEN {explicitUserId} IS NOT NULL THEN (
                    SELECT u.Id FROM Users u WHERE u.Id = {explicitUserId} AND u.Role = '{role}' COLLATE NOCASE
                ) ELSE (
                    SELECT u.Id FROM Users u
                    WHERE u.Role = '{role}' COLLATE NOCASE AND u.Email = normalize_legacy_email(p.Email)
                ) END AS CandidateUserId
            FROM {Source(table)} p;

            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, '{table}', CAST(c.ProfileId AS TEXT), 'ProfileLinkNeedsReview',
                CASE
                    WHEN c.CandidateUserId IS NULL AND c.ExplicitUserId IS NOT NULL
                        THEN 'UserId=' || c.ExplicitUserId || ' không tồn tại hoặc sai vai trò.'
                    WHEN c.CandidateUserId IS NULL THEN 'Chưa có tài khoản cùng email và vai trò.'
                    ELSE 'UserId=' || c.CandidateUserId || ' là ứng viên của nhiều hồ sơ.'
                END
            FROM {candidateTable} c
            WHERE c.CandidateUserId IS NULL OR (
                (SELECT COUNT(*) FROM {candidateTable} p
                 WHERE p.CandidateUserId = c.CandidateUserId AND p.ExplicitUserId IS NOT NULL) > 1
                OR c.ExplicitUserId IS NULL AND (
                    SELECT COUNT(*) FROM {candidateTable} p WHERE p.CandidateUserId = c.CandidateUserId
                ) > 1
            );
            """);

        await CopyAsync(table, new()
        {
            ["Email"] = "normalize_legacy_email(s.Email)",
            ["UserId"] = $"""
                (SELECT c.CandidateUserId FROM {candidateTable} c
                 WHERE c.ProfileId = s.Id AND NOT EXISTS (
                    SELECT 1 FROM SchemaMigrationIssues issue
                    WHERE issue.Version = {Version} AND issue.SourceTable = '{table}'
                      AND issue.SourceKey = CAST(s.Id AS TEXT) AND issue.Code = 'ProfileLinkNeedsReview'
                 ))
                """
        }, replace: ["Email", "UserId"]);

        await ExecuteAsync($"""
            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, '{table}', CAST(p.Id AS TEXT), 'ProfileEmailMismatch',
                'Giữ UserId=' || p.UserId || ' đã liên kết rõ ràng; email hồ sơ khác email đăng nhập.'
            FROM {Identifier(table)} p JOIN Users u ON u.Id = p.UserId WHERE p.Email <> u.Email;
            DROP TABLE {candidateTable};
            """);
    }

    private async Task CopyAsync(
        string table,
        Dictionary<string, string>? expressions = null,
        string[]? replace = null,
        string? condition = null,
        string? unresolvedDetail = null)
    {
        if (!_sources.Contains(table))
            return;

        var sourceColumns = await GetColumnsAsync("temp", "_v1_" + table);
        var targetColumns = await GetColumnsAsync("main", table);
        var mappings = new List<(string Column, string Expression)>();
        foreach (var column in targetColumns)
        {
            if (sourceColumns.Contains(column) && !(replace?.Contains(column) ?? false))
                mappings.Add((Identifier(column), $"s.{Identifier(column)}"));
            else if (expressions?.TryGetValue(column, out var expression) == true)
                mappings.Add((Identifier(column), expression));
        }

        if (mappings.Count == 0)
            throw new InvalidOperationException($"Không có cột có thể chuyển đổi cho {table}.");

        await ExecuteAsync($"""
            INSERT INTO {Identifier(table)} ({string.Join(", ", mappings.Select(m => m.Column))})
            SELECT {string.Join(", ", mappings.Select(m => m.Expression))}
            FROM {Source(table)} s{(condition is null ? "" : $" WHERE {condition}")};
            """);

        if (condition is not null)
            await RecordUncopiedAsync(table, unresolvedDetail);
    }

    private Task RecordUncopiedAsync(string table, string? detail = null) => ExecuteAsync($"""
        INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
        SELECT {Version}, '{table}', CAST(s.Id AS TEXT), 'UnresolvedParent',
            {detail ?? $"'Không xác minh được khóa ngoại. Xem bản ghi nguyên gốc trong LegacyV1_{table}.'"}
        FROM {Source(table)} s
        WHERE NOT EXISTS (SELECT 1 FROM {Identifier(table)} t WHERE t.Id = s.Id);
        """);

    private async Task RestoreSequencesAsync()
    {
        if (!await HasTableAsync("_v1_sqlite_sequence", "temp"))
            return;

        await ExecuteAsync($"""
            UPDATE main.sqlite_sequence
            SET seq = MAX(seq, COALESCE((
                SELECT previous.seq FROM {Source("sqlite_sequence")} previous
                WHERE previous.name = sqlite_sequence.name
            ), 0));
            INSERT INTO main.sqlite_sequence (name, seq)
            SELECT previous.name, previous.seq
            FROM {Source("sqlite_sequence")} previous
            JOIN main.sqlite_master target ON target.type = 'table' AND target.name = previous.name
                AND upper(target.sql) LIKE '%AUTOINCREMENT%'
            WHERE NOT EXISTS (SELECT 1 FROM main.sqlite_sequence target WHERE target.name = previous.name);
            """);
    }

    private async Task RecordCountsAsync()
    {
        await using var command = AcademicSchema.CreateCommand(connection, transaction, """
            SELECT name FROM main.sqlite_master
            WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name NOT LIKE 'SchemaMigration%'
              AND name <> 'SchemaUpgradeVersions';
            """);
        var targetTables = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                targetTables.Add(reader.GetString(0));
        }

        foreach (var table in _sources.Union(targetTables, StringComparer.OrdinalIgnoreCase))
        {
            var sourceCount = _sources.Contains(table) ? $"(SELECT COUNT(*) FROM {Source(table)})" : "0";
            var targetCount = targetTables.Contains(table, StringComparer.OrdinalIgnoreCase)
                ? $"(SELECT COUNT(*) FROM {Identifier(table)})" : "0";
            await ExecuteAsync($"""
                INSERT INTO SchemaMigrationCounts(Version, TableName, SourceCount, TargetCount)
                VALUES ({Version}, '{table.Replace("'", "''")}', {sourceCount}, {targetCount});
                """);
        }
    }

    private async Task<HashSet<string>> GetColumnsAsync(string schema, string table)
    {
        await using var command = AcademicSchema.CreateCommand(connection, transaction,
            $"PRAGMA {schema}.table_info({Identifier(table)});");
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(1));
        return columns;
    }

    private async Task<bool> HasTableAsync(string table, string schema = "main") =>
        await ReadScalarAsync($"""
            SELECT 1 FROM {schema}.sqlite_master WHERE type = 'table' AND name = '{table}' COLLATE NOCASE;
            """) is not null;

    private async Task<string?> ReadTextAsync(string sql) =>
        await ReadScalarAsync(sql) as string;

    private Task<object?> ReadScalarAsync(string sql) => AcademicSchema.ScalarAsync(connection, transaction, sql);
    private Task ExecuteAsync(string sql) => AcademicSchema.ExecuteAsync(connection, transaction, sql);

    private static string Source(string table) => "temp." + Identifier("_v1_" + table);
    private static string Identifier(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
