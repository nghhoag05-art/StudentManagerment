using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Controllers;
using StudentManagement.Infrastructure.Persistence;
using Xunit;

namespace StudentManagement.IntegrationTests;

public sealed class SqliteInvariantTests
{
    [Fact]
    public async Task SQLite_rejects_mismatched_parents_duplicate_current_rows_and_invalid_capacity()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync();
        await AddSectionFixtureAsync(database);
        await database.ExecuteAsync("""
            INSERT INTO StudyProgram (Id, Name) VALUES (1001, 'Testing programme');
            INSERT INTO Intake (Id, StudyProgramId, Name) VALUES (1001, 1001, 'Testing intake');
            INSERT INTO Cohort (Id, IntakeId, Name) VALUES (1001, 1001, 'Testing cohort'), (1002, 1001, 'Another cohort');
            INSERT INTO CohortTerm (CohortId, TermId, SemesterNo) VALUES (1001, 1001, 1);
            INSERT INTO CohortTermSection (CohortId, ClassSectionId, CourseId, TermId) VALUES (1001, 1001, 1001, 1001);
            INSERT INTO Instructors (Id, FullName, Email, Department) VALUES
                (1001, 'Teacher one', 'teacher-one@testing.example', 'Testing'),
                (1002, 'Teacher two', 'teacher-two@testing.example', 'Testing');
            INSERT INTO CohortMembership (StudentId, CohortId, JoinedAt, IsCurrent)
                VALUES (1001, 1001, '2026-01-01 00:00:00', 1);
            INSERT INTO TeachingAssignment (ClassSectionId, InstructorId, StartedAt, Role)
                VALUES (1001, 1001, '2026-01-01 00:00:00', 'Primary');
            INSERT INTO ProgramCourse (StudyProgramId, CourseId, SemesterNo) VALUES (1001, 1001, 1);
            INSERT INTO Room (Code) VALUES ('TEST-ROOM');
            INSERT INTO SectionEnrollment (StudentId, SectionId, CourseId, TermId, Created, Status, EndReason)
                VALUES (1001, 1001, 1001, 1001, '2026-01-01 00:00:00', 'Active', 'None');
            """);

        await ExpectConstraintAsync(database, SqliteConstraintUnique, """
            INSERT INTO SectionEnrollment (StudentId, SectionId, CourseId, TermId, Created, Status, EndReason)
                VALUES (1001, 1002, 1001, 1001, '2026-01-01 00:00:00', 'Active', 'None')
            """);
        await ExpectConstraintAsync(database, SqliteConstraintForeignKey, """
            INSERT INTO SectionEnrollment (StudentId, SectionId, CourseId, TermId, Created)
                VALUES (1002, 1001, 1002, 1001, '2026-01-01 00:00:00')
            """);
        await ExpectConstraintAsync(database, SqliteConstraintForeignKey, """
            INSERT INTO SectionEnrollment (StudentId, SectionId, CourseId, TermId, Created)
                VALUES (1002, 1001, 1001, 1002, '2026-01-01 00:00:00')
            """);
        await ExpectConstraintAsync(database, SqliteConstraintForeignKey, """
            INSERT INTO CohortTermSection (CohortId, ClassSectionId, CourseId, TermId)
                VALUES (1001, 1001, 1002, 1001)
            """);
        await ExpectConstraintAsync(database, SqliteConstraintForeignKey, """
            INSERT INTO CohortTermSection (CohortId, ClassSectionId, CourseId, TermId)
                VALUES (1002, 1001, 1001, 1001)
            """);
        await ExpectConstraintAsync(database, SqliteConstraintUnique, """
            INSERT INTO CohortTermSection (CohortId, ClassSectionId, CourseId, TermId)
                VALUES (1001, 1002, 1001, 1001)
            """);
        await ExpectConstraintAsync(database, SqliteConstraintUnique, """
            INSERT INTO CohortMembership (StudentId, CohortId, JoinedAt, IsCurrent)
                VALUES (1001, 1002, '2026-01-02 00:00:00', 1)
            """);
        await ExpectConstraintAsync(database, SqliteConstraintUnique, """
            INSERT INTO TeachingAssignment (ClassSectionId, InstructorId, StartedAt, Role)
                VALUES (1001, 1002, '2026-01-02 00:00:00', 'Primary')
            """);
        await ExpectConstraintAsync(database, SqliteConstraintUnique, """
            INSERT INTO ProgramCourse (StudyProgramId, CourseId, SemesterNo) VALUES (1001, 1001, 2)
            """);
        await ExpectConstraintAsync(database, SqliteConstraintUnique, "INSERT INTO Room (Code) VALUES ('TEST-ROOM')");
        await ExpectConstraintAsync(database, SqliteConstraintCheck, "INSERT INTO Room (Code) VALUES ('  test-room  ')");
        var linkedCourseDelete = await Assert.ThrowsAsync<SqliteException>(() =>
            database.ExecuteAsync("DELETE FROM Courses WHERE Id = 1001"));
        Assert.Equal(19, linkedCourseDelete.SqliteErrorCode);
        await ExpectConstraintAsync(database, SqliteConstraintCheck, "UPDATE ClassSection SET Capacity = 0 WHERE Id = 1002");

        await database.ExecuteAsync("""
            INSERT INTO SectionEnrollment (StudentId, SectionId, CourseId, TermId, Created, Status, EndReason)
            VALUES
                (1001, 1002, 1001, 1001, '2026-01-01 00:00:00', 'Dropped', 'AdminDrop'),
                (1002, 1002, 1001, 1001, '2026-01-01 00:00:00', 'Active', 'None'),
                (1003, 1002, 1001, 1001, '2026-01-01 00:00:00', 'Active', 'None');
            """);
        await ExpectConstraintAsync(database, SqliteConstraintTrigger, "UPDATE ClassSection SET Capacity = 1 WHERE Id = 1002");
        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task Write_helper_locks_before_first_write_and_keeps_WAL_reads_available()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync();
        await using var app = database.CreateApp();
        var writerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWriter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstWriter = Task.Run(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await SqliteWriteTransaction.ExecuteAsync(db, async _ =>
            {
                writerEntered.TrySetResult();
                await releaseWriter.Task.WaitAsync(TimeSpan.FromSeconds(15));
                return 1;
            });
        });

        try
        {
            await writerEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var reader = await database.OpenConnectionAsync(timeoutSeconds: 1);
            await using var command = reader.CreateCommand();
            command.CommandText = "PRAGMA journal_mode";
            Assert.Equal("wal", (string?)await command.ExecuteScalarAsync());
            command.CommandText = "SELECT count(*) FROM Students";
            Assert.IsType<long>(await command.ExecuteScalarAsync());

            var busy = Assert.Throws<SqliteException>(() =>
            {
                using var competingWriter = reader.BeginTransaction(deferred: false);
            });
            Assert.Equal(5, busy.SqliteErrorCode);
        }
        finally
        {
            releaseWriter.TrySetResult();
            await firstWriter.WaitAsync(TimeSpan.FromSeconds(20));
        }
    }

    [Fact]
    public async Task Application_connections_enforce_foreign_keys_and_busy_timeout()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync();
        await using var app = database.CreateApp();
        await using var first = app.Services.CreateAsyncScope();
        await using var second = app.Services.CreateAsyncScope();
        var firstContext = first.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var secondContext = second.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        foreach (var context in new[] { firstContext, secondContext })
        {
            await context.Database.OpenConnectionAsync();
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = "PRAGMA foreign_keys";
            Assert.Equal(1L, Assert.IsType<long>(await command.ExecuteScalarAsync()));
            command.CommandText = "PRAGMA busy_timeout";
            Assert.Equal(5000L, Assert.IsType<long>(await command.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public async Task Concurrent_requests_for_the_last_seat_return_one_success_and_one_conflict()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync();
        await AddSectionFixtureAsync(database);
        await using var app = database.CreateApp();
        var adminId = await database.ScalarAsync<long>("SELECT Id FROM Users WHERE Role = 'Admin' ORDER BY Id LIMIT 1");
        var admin = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, adminId.ToString()),
            new Claim(ClaimTypes.Role, "Admin"),
        ], authenticationType: "IntegrationTest"));

        using var requestReady = new SemaphoreSlim(0);
        var startRequests = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IActionResult> EnrollAsync(int studentId) => Task.Run(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var service = ActivatorUtilities.CreateInstance<AcademicPortalService>(scope.ServiceProvider);
            var controller = new AcademicApiController(service)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = admin },
                },
            };
            requestReady.Release();
            await startRequests.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return await controller.Save(new AcademicCommand
            {
                Action = "enroll",
                SectionId = 1001,
                StudentId = studentId,
            });
        });

        var first = EnrollAsync(1001);
        var second = EnrollAsync(1002);
        try
        {
            Assert.True(await requestReady.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(await requestReady.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            startRequests.TrySetResult();
        }

        var outcomes = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(outcomes.OfType<NoContentResult>());
        Assert.Single(outcomes.OfType<ConflictObjectResult>());
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM SectionEnrollment WHERE SectionId = 1001 AND Status = 'Active'"));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM AcademicChange WHERE SectionId = 1001 AND Action = 'enroll'"));
    }

    private static async Task ExpectConstraintAsync(TestDatabase database, int extendedErrorCode, string sql)
    {
        var exception = await Assert.ThrowsAsync<SqliteException>(() => database.ExecuteAsync(sql));
        Assert.Equal(extendedErrorCode, exception.SqliteExtendedErrorCode);
    }

    private static Task AddSectionFixtureAsync(TestDatabase database) => database.ExecuteAsync("""
        INSERT INTO Courses (Id, CourseCode, Name, Credits) VALUES
            (1001, 'TEST101', 'Test subject one', 3),
            (1002, 'TEST102', 'Test subject two', 3);
        INSERT INTO Students (Id, StudentCode, FullName, Email, EnrolledOn) VALUES
            (1001, 'SV1001', 'First student', 'one@testing.example', '2026-01-01 00:00:00'),
            (1002, 'SV1002', 'Second student', 'two@testing.example', '2026-01-01 00:00:00'),
            (1003, 'SV1003', 'Third student', 'three@testing.example', '2026-01-01 00:00:00');
        INSERT INTO AcademicTerm (Id, Name, Start, End, Closed) VALUES
            (1001, 'First test term', '2026-01-01', '2026-06-30', 0),
            (1002, 'Second test term', '2026-07-01', '2026-12-31', 0);
        INSERT INTO ClassSection (Id, Code, CourseId, TermId, Capacity, Locked, Status) VALUES
            (1001, 'TEST101-01', 1001, 1001, 1, 0, 'Open'),
            (1002, 'TEST101-02', 1001, 1001, 20, 0, 'Open');
        """);

    private const int SqliteConstraintForeignKey = 787;
    private const int SqliteConstraintCheck = 275;
    private const int SqliteConstraintTrigger = 1811;
    private const int SqliteConstraintUnique = 2067;
}
