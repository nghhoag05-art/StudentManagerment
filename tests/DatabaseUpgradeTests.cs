using Xunit;

namespace StudentManagement.IntegrationTests;

public sealed class DatabaseUpgradeTests
{
    [Fact]
    public async Task Fresh_database_upgrades_twice_with_stable_version_counts_and_no_foreign_key_errors()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync();

        var versions = await database.RowsAsync("SELECT * FROM SchemaUpgradeVersions ORDER BY Version");
        var counts = await database.RowsAsync("SELECT * FROM SchemaMigrationCounts ORDER BY Version, TableName");
        Assert.Single(versions);
        Assert.NotEmpty(counts);
        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));

        await database.UpgradeAsync();

        Assert.Equal(versions, await database.RowsAsync("SELECT * FROM SchemaUpgradeVersions ORDER BY Version"));
        Assert.Equal(counts, await database.RowsAsync("SELECT * FROM SchemaMigrationCounts ORDER BY Version, TableName"));
        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task Migrated_records_keep_existing_ids_links_and_published_data_on_both_runs()
    {
        using var database = new TestDatabase();
        await database.LoadLegacyFixtureAsync();

        var original = new Dictionary<string, string[]>();
        foreach (var sql in StableRecords)
        {
            original.Add(sql, await database.RowsAsync(sql));
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await database.UpgradeAsync();

            foreach (var (sql, rows) in original)
            {
                Assert.Equal(rows, await database.RowsAsync(sql));
            }

            Assert.Equal(1L, await database.ScalarAsync<long>("""
                SELECT count(*) FROM SectionEnrollment
                WHERE Id = 801 AND SectionId = 701 AND StudentId = 301
                    AND CourseId = 501 AND TermId = 601 AND Status = 'Active' AND EndReason = 'None'
                """));
            Assert.Equal(1L, await database.ScalarAsync<long>("""
                SELECT count(*) FROM TeachingAssignment
                WHERE InstructorId = 421 AND ClassSectionId = 701 AND Role = 'Primary' AND EndedAt IS NULL
                """));
            Assert.Equal(1L, await database.ScalarAsync<long>("""
                SELECT count(*) FROM SessionMark m JOIN Grade g ON m.SectionEnrollmentId = g.SectionEnrollmentId
                WHERE m.Id = 831 AND g.Id = 851 AND g.SectionEnrollmentId = 801
                """));
            Assert.Equal(1L, await database.ScalarAsync<long>("""
                SELECT count(*) FROM ClassSession s JOIN Room r ON s.RoomId = r.Id
                WHERE s.Id = 821 AND r.Code = 'LAB-A' AND s.Status = 'Scheduled'
                """));
            Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM LegacyV1_Enrollments WHERE Id = 901"));
            Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM LegacyV1_AttendanceRecords WHERE Id = 911"));
            Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM Students WHERE Id = 302 AND UserId IS NULL"));
            Assert.Single(await database.RowsAsync("""
                SELECT SourceKey FROM SchemaMigrationIssues
                WHERE SourceTable = 'Students' AND SourceKey = '302' AND Code = 'ProfileLinkNeedsReview'
                """));
            Assert.Equal(2, (await database.RowsAsync("""
                SELECT SourceKey FROM SchemaMigrationIssues
                WHERE SourceTable = 'SectionEnrollment' AND SourceKey IN ('802', '803') AND Code = 'ActiveEnrollmentNeedsReview'
                """)).Length);
            Assert.Equal(0L, await database.ScalarAsync<long>("""
                SELECT count(*) FROM SectionEnrollment WHERE StudentId = 302 AND Status = 'Active'
                """));
            Assert.Equal("Original enrollment note", await database.ScalarAsync<string>("SELECT Notes FROM SectionEnrollment WHERE Id = 801"));
            Assert.Single(await database.RowsAsync("""
                SELECT * FROM SchemaMigrationLinks
                WHERE SourceTable = 'Enrollments' AND SourceId = 901 AND TargetTable = 'SectionEnrollment' AND TargetId = 801
                """));
            Assert.Single(await database.RowsAsync("""
                SELECT * FROM SchemaMigrationLinks
                WHERE SourceTable = 'AttendanceRecords' AND SourceId = 911 AND TargetTable = 'SessionMark' AND TargetId = 832
                """));
            Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
        }
    }

    [Fact]
    public async Task Course_level_records_without_section_evidence_are_archived_and_reported()
    {
        using var database = new TestDatabase();
        await database.LoadLegacyFixtureAsync(includeSections: false);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await database.UpgradeAsync();

            Assert.Empty(await database.RowsAsync("SELECT Id FROM ClassSection"));
            Assert.Empty(await database.RowsAsync("SELECT Id FROM SectionEnrollment"));
            Assert.Empty(await database.RowsAsync("SELECT Id FROM SessionMark"));
            Assert.Equal("Original enrollment note", await database.ScalarAsync<string>(
                "SELECT Notes FROM LegacyV1_Enrollments WHERE Id = 901"));
            Assert.Equal("Original attendance note", await database.ScalarAsync<string>(
                "SELECT Note FROM LegacyV1_AttendanceRecords WHERE Id = 911"));
            Assert.Single(await database.RowsAsync("""
                SELECT SourceKey FROM SchemaMigrationIssues
                WHERE SourceTable = 'Enrollments' AND SourceKey = '901' AND Code = 'LegacyEnrollmentNeedsReview'
                """));
            Assert.Single(await database.RowsAsync("""
                SELECT SourceKey FROM SchemaMigrationIssues
                WHERE SourceTable = 'AttendanceRecords' AND SourceKey = '911' AND Code = 'LegacyAttendanceNeedsReview'
                """));
            Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
        }
    }

    [LegacyDatabaseFact]
    public async Task Copy_of_existing_database_retains_records_and_matches_after_two_upgrade_runs()
    {
        using var database = new TestDatabase();
        var sourcePath = Environment.GetEnvironmentVariable(LegacyDatabaseFactAttribute.VariableName)!;
        database.CopyFrom(sourcePath);

        var stable = new Dictionary<string, string[]>();
        foreach (var sql in StableRecords)
        {
            stable.Add(sql, await database.RowsAsync(sql));
        }

        var enrollments = await database.RowsAsync("SELECT * FROM Enrollments ORDER BY Id");
        var attendance = await database.RowsAsync("SELECT * FROM AttendanceRecords ORDER BY Id");
        await database.UpgradeAsync();
        var metadata = await MigrationMetadataAsync(database);
        await database.UpgradeAsync();

        foreach (var (sql, rows) in stable)
        {
            Assert.Equal(rows, await database.RowsAsync(sql));
        }

        Assert.NotEmpty(enrollments);
        Assert.NotEmpty(attendance);
        Assert.Equal(enrollments, await database.RowsAsync("SELECT * FROM LegacyV1_Enrollments ORDER BY Id"));
        Assert.Equal(attendance, await database.RowsAsync("SELECT * FROM LegacyV1_AttendanceRecords ORDER BY Id"));
        Assert.Equal(metadata, await MigrationMetadataAsync(database));
        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
    }

    private static async Task<string[]> MigrationMetadataAsync(TestDatabase database) =>
    [
        ..await database.RowsAsync("SELECT * FROM SchemaUpgradeVersions ORDER BY Version"),
        ..await database.RowsAsync("SELECT * FROM SchemaMigrationCounts ORDER BY Version, TableName"),
        ..await database.RowsAsync("SELECT * FROM SchemaMigrationIssues ORDER BY Version, SourceTable, SourceKey, Code"),
        ..await database.RowsAsync("SELECT * FROM SchemaMigrationLinks ORDER BY Version, SourceTable, SourceId, TargetTable"),
    ];

    private static readonly string[] StableRecords =
    [
        "SELECT Id, Email, FullName, PasswordHash, Role, IsActive, TokenVersion, CreatedAtUtc, MustChangePassword FROM Users ORDER BY Id",
        "SELECT Id, StudentCode, FullName, Email, PhoneNumber, EnrolledOn, UserId FROM Students ORDER BY Id",
        "SELECT Id, FullName, Email, Department, UserId FROM Instructors ORDER BY Id",
        "SELECT Id, CourseCode, Name, Credits, Description FROM Courses ORDER BY Id",
        "SELECT Id, Code, CourseId, TermId, CohortId, Capacity, Locked FROM ClassSection ORDER BY Id",
        "SELECT Id, StudentId, SectionId, Created FROM SectionEnrollment ORDER BY Id",
        """SELECT Id, SectionId, Weekday, Start, End, "From", Until, Room FROM Schedule ORDER BY Id""",
        """SELECT Id, SectionId, ScheduleId, Day, "From", Until, Room FROM ClassSession ORDER BY Id""",
        "SELECT Id, SessionId, StudentId, Status, ActorId, Updated, Note FROM SessionMark ORDER BY Id",
        "SELECT Id, SectionId, Name, Weight FROM Assessment ORDER BY Id",
        "SELECT Id, AssessmentId, StudentId, Score, Feedback, State FROM Grade ORDER BY Id",
        "SELECT * FROM AcademicRequest ORDER BY Id",
        "SELECT * FROM AcademicChange ORDER BY Id",
    ];
}

public sealed class LegacyDatabaseFactAttribute : FactAttribute
{
    public const string VariableName = "CAMPUS_LEGACY_DB";

    public LegacyDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(VariableName)))
        {
            Skip = $"Set {VariableName} to an offline legacy database snapshot to run this test.";
        }
    }
}
