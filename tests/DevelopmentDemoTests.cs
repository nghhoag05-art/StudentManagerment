using Microsoft.Extensions.Hosting;
using Xunit;

namespace StudentManagement.IntegrationTests;

public sealed class DevelopmentDemoTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Development_seeds_real_university_data_once_with_no_fake_demo_or_underfilled_classes(bool withLegacyData)
    {
        using var database = new TestDatabase();
        if (withLegacyData)
            await database.LoadLegacyFixtureAsync();

        await database.UpgradeAsync(Environments.Development);
        var seeded = await RealUniversitySnapshotAsync(database);
        await database.UpgradeAsync(Environments.Development);

        Assert.Equal(seeded, await RealUniversitySnapshotAsync(database));
        Assert.Single(await database.RowsAsync("SELECT Value FROM PortalSetting WHERE Key = 'CampusV3UniversitySeed.v8'"));

        // ZERO legacy/fake DEMO-* classes, ZERO @demo.campus.test users, ZERO "Học kỳ minh họa"
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM Users WHERE Email LIKE '%@demo.campus.test'"));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM ClassSection WHERE Code LIKE 'DEMO-%'"));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM Courses WHERE CourseCode LIKE 'DEMO-%'"));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM AcademicTerm WHERE Name = 'Học kỳ minh họa'"));
        Assert.Empty(await database.RowsAsync("SELECT Value FROM PortalSetting WHERE Key = 'DevelopmentDemoData.v1'"));

        // Every open seeded university section meets minimum class size (23..35 students)
        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM (
                SELECT cs.Id, count(e.Id) AS cnt
                FROM ClassSection cs
                LEFT JOIN SectionEnrollment e ON e.SectionId = cs.Id AND e.Status = 'Active'
                WHERE cs.Locked = 0 AND cs.Code NOT LIKE 'LEG%'
                GROUP BY cs.Id
                HAVING cnt < {Controllers.ClassesController.MinClassSize} OR cnt > {Controllers.ClassesController.MaxClassCapacity}
            )
            """));

        if (withLegacyData)
        {
            Assert.Equal("preserve-student-password-hash",
                await database.ScalarAsync<string>("SELECT PasswordHash FROM Users WHERE Id = 11"));
            Assert.Equal(8.75, await database.ScalarAsync<double>("SELECT Score FROM Grade WHERE Id = 851"));
        }

        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Production_creates_no_development_seed_accounts_or_classes(bool withLegacyData)
    {
        using var database = new TestDatabase();
        if (withLegacyData)
            await database.LoadLegacyFixtureAsync();

        await database.UpgradeAsync(Environments.Production);
        await database.UpgradeAsync(Environments.Production);

        Assert.Empty(await RealUniversitySnapshotAsync(database));
        Assert.Empty(await database.RowsAsync("SELECT Value FROM PortalSetting WHERE Key = 'CampusV3UniversitySeed.v8'"));
    }

    private static async Task<string[]> RealUniversitySnapshotAsync(TestDatabase database) =>
    [
        ..await database.RowsAsync("SELECT Id, Name FROM StudyProgram WHERE Name IN ('Công nghệ phần mềm', 'Logistics & Chuỗi cung ứng') ORDER BY Id"),
        ..await database.RowsAsync("SELECT Id, Name FROM Cohort WHERE Name LIKE 'CNPM-%' OR Name LIKE 'LOG-%' ORDER BY Id"),
        ..await database.RowsAsync("SELECT Id, Code FROM ClassSection WHERE Code LIKE 'SE%' OR Code LIKE 'LOG%' ORDER BY Id"),
        ..await database.RowsAsync("SELECT Id, StudentCode FROM Students WHERE StudentCode LIKE 'SV2%' ORDER BY Id"),
    ];
}
