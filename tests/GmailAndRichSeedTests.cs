using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;
using Xunit;

namespace StudentManagement.IntegrationTests;

public sealed class GmailAndRichSeedTests
{
    [Theory]
    [InlineData("nguyenminhquan2601@gmail.com", true, "nguyenminhquan2601@gmail.com")]
    [InlineData("Nguyen.Minh.Quan+campus@Gmail.com", true, "nguyenminhquan@gmail.com")]
    [InlineData("lan.phuong.gv@googlemail.com", true, "lanphuonggv@gmail.com")]
    [InlineData("short@gmail.com", false, "")]
    [InlineData("user..dots@gmail.com", false, "")]
    [InlineData(".leading@gmail.com", false, "")]
    [InlineData("user@yahoo.com", false, "")]
    [InlineData("khongphaiemail", false, "")]
    public void Gmail_validator_enforces_Google_rules_and_canonicalization(string input, bool expectedValid, string expectedCanonical)
    {
        var result = GmailAddressValidator.Validate(input);
        Assert.Equal(expectedValid, result.IsValid);
        if (expectedValid)
        {
            Assert.Equal(expectedCanonical, result.CanonicalGmail);
        }
    }

    [Fact]
    public async Task Development_seeds_v8_real_university_data_with_no_demo_classes_23_to_35_students_and_realistic_multi_class_rules()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await database.UpgradeAsync(Environments.Development);

        Assert.Single(await database.RowsAsync("SELECT Value FROM PortalSetting WHERE Key = 'CampusV3UniversitySeed.v8'"));
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM StudyProgram"));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM StudyProgram WHERE Name = 'Công nghệ phần mềm'"));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM StudyProgram WHERE Name = 'Logistics & Chuỗi cung ứng'"));

        // ZERO fake DEMO-* classes, ZERO @demo.campus.test users, ZERO underfilled open classes (< 23 SV)!
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM ClassSection WHERE Code LIKE 'DEMO-%'"));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM Users WHERE Email LIKE '%@demo.campus.test'"));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM (
                SELECT cs.Id, count(e.Id) AS cnt
                FROM ClassSection cs
                LEFT JOIN SectionEnrollment e ON e.SectionId = cs.Id AND e.Status = 'Active'
                WHERE cs.Locked = 0
                GROUP BY cs.Id
                HAVING cnt < {Controllers.ClassesController.MinClassSize} OR cnt > {Controllers.ClassesController.MaxClassCapacity}
            )
            """));

        // 6 Administrative Classes (Cohorts): 3 per faculty, evenly distributed across Học kỳ 1 (2), Học kỳ 2 (2), Học kỳ 3 (2)
        Assert.Equal(6L, await database.ScalarAsync<long>("SELECT count(*) FROM Cohort"));
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM CohortTerm WHERE SemesterNo = 1"));
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM CohortTerm WHERE SemesterNo = 2"));
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM CohortTerm WHERE SemesterNo = 3"));

        // Strictly 1 Faculty per Course AND 1 Faculty per Cohort (every section's course matches its cohort's faculty!)
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM (SELECT CourseId FROM ProgramCourse GROUP BY CourseId HAVING count(*) > 1)"));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*)
            FROM ClassSection cs
            JOIN Cohort co ON co.Id = cs.CohortId
            JOIN ProgramCourse pc ON pc.CourseId = cs.CourseId
            WHERE pc.StudyProgramId != co.ProgramId
            """));

        // Class Size Standard: EVERY seeded Cohort has 23-35 active students (27-29 SV average — ZERO tiny or overfilled classes!)
        var cohortSizes = await database.RowsAsync("""
            SELECT co.Name, count(cm.StudentId)
            FROM Cohort co
            LEFT JOIN CohortMembership cm ON cm.CohortId = co.Id AND cm.IsCurrent = 1
            GROUP BY co.Id
            """);
        Assert.Equal(6, cohortSizes.Length);
        foreach (var row in cohortSizes)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(row);
            Assert.InRange(doc.RootElement[1].GetInt32(), Controllers.ClassesController.MinClassSize, Controllers.ClassesController.MaxClassCapacity);
        }

        // Most active students attend strictly 1 administrative class (162); ONLY 6 (4 Học vượt + 2 Học lại 2 kỳ) attend 2 classes; 0 attend 3+!
        Assert.Equal(162L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM (
                SELECT e.StudentId, count(DISTINCT cs.CohortId) AS clsCnt
                FROM SectionEnrollment e
                JOIN ClassSection cs ON cs.Id = e.SectionId AND cs.Locked = 0 AND cs.CohortId IS NOT NULL
                WHERE e.Status = 'Active'
                GROUP BY e.StudentId
                HAVING clsCnt = 1
            )
            """));
        Assert.Equal(6L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM (
                SELECT e.StudentId, count(DISTINCT cs.CohortId) AS clsCnt
                FROM SectionEnrollment e
                JOIN ClassSection cs ON cs.Id = e.SectionId AND cs.Locked = 0 AND cs.CohortId IS NOT NULL
                WHERE e.Status = 'Active'
                GROUP BY e.StudentId
                HAVING clsCnt = 2
            )
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM (
                SELECT e.StudentId, count(DISTINCT cs.CohortId) AS clsCnt
                FROM SectionEnrollment e
                JOIN ClassSection cs ON cs.Id = e.SectionId AND cs.Locked = 0 AND cs.CohortId IS NOT NULL
                WHERE e.Status = 'Active'
                GROUP BY e.StudentId
                HAVING clsCnt > 2
            )
            """));

        // 8 instructors (4 per faculty), every instructor teaches >= 1 open class!
        Assert.Equal(8L, await database.ScalarAsync<long>("SELECT count(*) FROM Instructors"));
        var facultyInstructorCounts = await database.RowsAsync("""
            SELECT p.Name, count(i.Id)
            FROM StudyProgram p
            LEFT JOIN Instructors i ON lower(trim(i.Department)) = lower(trim(p.Name))
            GROUP BY p.Id
            """);
        Assert.Equal(2, facultyInstructorCounts.Length);
        foreach (var row in facultyInstructorCounts)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(row);
            Assert.Equal(4, doc.RootElement[1].GetInt32());
        }

        Assert.Equal(8L, await database.ScalarAsync<long>("""
            SELECT count(DISTINCT i.Id)
            FROM Instructors i
            JOIN TeachingAssignment ta ON ta.InstructorId = i.Id AND ta.EndedAt IS NULL AND ta.Role = 'Primary'
            JOIN ClassSection cs ON cs.Id = ta.ClassSectionId AND cs.Locked = 0
            WHERE i.InstructorCode LIKE 'GV%'
            """));

        Assert.Equal(180L, await database.ScalarAsync<long>("SELECT count(*) FROM Students WHERE StudentCode LIKE 'SV2%'"));
        Assert.Equal(8L, await database.ScalarAsync<long>("SELECT count(*) FROM Courses"));
        Assert.Equal(8L, await database.ScalarAsync<long>("SELECT count(*) FROM ProgramCourse"));
        Assert.Equal(6L, await database.ScalarAsync<long>("SELECT count(*) FROM AcademicTerm"));

        // Every seeded v8 instructor (8) and student (180) = 188 users logs in with their linked & verified Gmail
        Assert.Equal(188L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM Users
            WHERE Email LIKE '%@gmail.com'
              AND Email != 'admin@gmail.com'
              AND Email = LinkedGmail
              AND GmailVerifiedAtUtc IS NOT NULL
            """));

        // Realistic mixed grading across open terms: some enrollments ungraded, some published!
        Assert.True(await database.ScalarAsync<long>("""
            SELECT count(*) FROM SectionEnrollment e
            JOIN ClassSection cs ON cs.Id = e.SectionId AND cs.Locked = 0
            WHERE NOT EXISTS (SELECT 1 FROM Grade g WHERE g.SectionEnrollmentId = e.Id)
            """) >= 20);

        // ZERO room overlaps, ZERO teacher overlaps, ZERO student overlaps across ALL scheduled sessions!
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*)
            FROM ClassSession a
            JOIN ClassSession b ON a.Id < b.Id AND a.Day = b.Day AND a."From" < b.Until AND b."From" < a.Until
            WHERE a.Status = 'Scheduled' AND b.Status = 'Scheduled'
              AND a.RoomId = b.RoomId
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*)
            FROM ClassSession a
            JOIN ClassSession b ON a.Id < b.Id AND a.Day = b.Day AND a."From" < b.Until AND b."From" < a.Until
            JOIN TeachingAssignment ta ON ta.ClassSectionId = a.SectionId AND ta.EndedAt IS NULL AND ta.Role = 'Primary'
            JOIN TeachingAssignment tb ON tb.ClassSectionId = b.SectionId AND tb.EndedAt IS NULL AND tb.Role = 'Primary'
            WHERE a.Status = 'Scheduled' AND b.Status = 'Scheduled'
              AND COALESCE(a.SubstituteInstructorId, ta.InstructorId) = COALESCE(b.SubstituteInstructorId, tb.InstructorId)
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*)
            FROM ClassSession a
            JOIN ClassSession b ON a.Id < b.Id AND a.Day = b.Day AND a."From" < b.Until AND b."From" < a.Until
            JOIN SectionEnrollment ea ON ea.SectionId = a.SectionId AND ea.Status = 'Active'
            JOIN SectionEnrollment eb ON eb.SectionId = b.SectionId AND eb.Status = 'Active' AND eb.StudentId = ea.StudentId
            WHERE a.Status = 'Scheduled' AND b.Status = 'Scheduled'
            """));

        // Rich seeded change log history + real-world scenarios
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM AcademicChange") >= 40);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM ClassSession WHERE ChangeType = 'Substitute' AND SubstituteInstructorId IS NOT NULL") >= 1);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM ClassSession WHERE ChangeType = 'Rescheduled'") >= 1);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM ClassSession WHERE ChangeType = 'Holiday' AND Status = 'Cancelled'") >= 1);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM ClassSession WHERE ChangeType = 'Emergency' AND Status = 'Cancelled'") >= 1);

        // Diverse student statuses across all 5 statuses
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM Students WHERE Status = 'Active'") >= 100);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM Students WHERE Status = 'Graduated'") >= 4);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM Students WHERE Status = 'Deferred'") >= 2);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM Students WHERE Status = 'Suspended'") >= 2);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM Students WHERE Status = 'Withdrawn'") >= 2);

        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task Cohort_enforces_single_faculty_minimum_size_split_merge_and_next_term_promotion()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var portal = scope.ServiceProvider.GetRequiredService<AcademicPortalService>();
        var adminUser = db.Users.First(u => u.Role == UserRoles.Admin);
        var adminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()),
            new Claim(ClaimTypes.Name, adminUser.FullName),
            new Claim(ClaimTypes.Role, UserRoles.Admin)
        ], "Test"));

        var controller = new Controllers.ClassesController(db, portal)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = adminPrincipal }
            },
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
                new Microsoft.AspNetCore.Http.DefaultHttpContext(),
                new TestTempDataProvider())
        };

        var cnpmFac = db.Set<StudyProgram>().Single(p => p.Name == "Công nghệ phần mềm");
        var term1 = db.Set<AcademicTerm>().Single(t => t.Name == "Học kỳ 1 · 2026–2027");
        var term2 = db.Set<AcademicTerm>().Single(t => t.Name == "Học kỳ 2 · 2026–2027");
        var se101 = db.Courses.Single(c => c.CourseCode == "SE101");
        var se202 = db.Courses.Single(c => c.CourseCode == "SE202");
        var log101 = db.Courses.Single(c => c.CourseCode == "LOG101");
        var gv04 = db.Instructors.Single(i => i.InstructorCode == "GV04");
        var gv03 = db.Instructors.Single(i => i.InstructorCode == "GV03");

        // 1. Cross-faculty course rejected for CNPM cohort (1 class = strictly 1 faculty!)
        await controller.CreateCohort("CNPM-BAD", cnpmFac.Id, term1.Id, 1, [se101.Id, log101.Id], gv04.Id, 35);
        Assert.False(db.Set<Cohort>().Any(c => c.Name == "CNPM-BAD"));

        // 1b. Empty cohort (0 students) can be deleted cleanly via DeleteCohort (no ghost 0/35 class left behind)
        await controller.CreateCohort("CNPM-EMPTY", cnpmFac.Id, term1.Id, 1, [se101.Id], gv04.Id, 35);
        var emptyCohort = db.Set<Cohort>().Single(c => c.Name == "CNPM-EMPTY");
        await controller.DeleteCohort(emptyCohort.Id);
        Assert.False(db.Set<Cohort>().Any(c => c.Id == emptyCohort.Id));

        // 2. Create a small underfilled CNPM cohort with 3 brand-new students (< 23 MinClassSize)
        await controller.CreateCohort("CNPM-TINY", cnpmFac.Id, term1.Id, 1, [se101.Id], gv04.Id, 35);
        var tinyCohort = db.Set<Cohort>().Single(c => c.Name == "CNPM-TINY");

        var freshIds = new List<int>();
        for (var i = 1; i <= 3; i++)
        {
            var st = new Student { StudentCode = $"SV170{i}", FullName = $"Tân SV {i}", Email = $"tansv170{i}@gmail.com", EnrolledOn = DateTime.Today, Status = StudentStatus.Active };
            db.Students.Add(st);
            await db.SaveChangesAsync();
            freshIds.Add(st.Id);
        }

        // Verify /Classes student picker sorts numerically by digits after SV (1701, 1702, 1703 BEFORE 2401..2658) & flags unassigned students as ""!
        var idxResult = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await controller.Index(view: "cohorts"));
        var idxModel = Assert.IsType<ClassesIndexViewModel>(idxResult.Model);
        Assert.Equal("SV1701", idxModel.ActiveStudents[0].StudentCode);
        Assert.Equal("SV1702", idxModel.ActiveStudents[1].StudentCode);
        Assert.Equal("SV1703", idxModel.ActiveStudents[2].StudentCode);
        Assert.Equal("SV2401", idxModel.ActiveStudents[3].StudentCode);
        Assert.Equal(string.Empty, idxModel.StudentCurrentClassMap[freshIds[0]]); // Marked "Chưa có lớp"
        Assert.Equal("CNPM-K26A", idxModel.StudentCurrentClassMap[db.Students.Single(s => s.StudentCode == "SV2601").Id]);

        await controller.BulkEnrollCohort(tinyCohort.Id, freshIds.ToArray(), "Xếp lớp thử");
        Assert.Equal(3, db.Set<CohortMembership>().Count(m => m.CohortId == tinyCohort.Id && m.IsCurrent));

        // 3. Split & Merge underfilled HK1 cohort (< 23 SV) -> moves all 3 students into same-semester CNPM-K26A (all 2 subjects!), and completely dissolves tinyCohort (ZERO 0/35 ghost left!)
        await controller.MergeUnderfilledCohort(tinyCohort.Id);
        Assert.False(db.Set<Cohort>().Any(c => c.Id == tinyCohort.Id));
        Assert.Empty(db.Set<ClassSection>().Where(s => s.CohortId == tinyCohort.Id).ToList());
        var cnpmK26A = db.Set<Cohort>().Single(c => c.Name == "CNPM-K26A");
        var k26OpenSecIds = db.Set<ClassSection>().Where(s => s.CohortId == cnpmK26A.Id && !s.Locked).Select(s => s.Id).ToList();
        Assert.Equal(2, k26OpenSecIds.Count);
        foreach (var sid in freshIds)
        {
            var newMem = db.Set<CohortMembership>().Single(m => m.StudentId == sid && m.IsCurrent);
            Assert.Equal(cnpmK26A.Id, newMem.CohortId); // Prioritized same-semester HK1 CNPM class!
            var enrolledK26Count = db.Set<SectionEnrollment>().Count(e => e.StudentId == sid && Enumerable.Contains(k26OpenSecIds, e.ClassSectionId) && e.Status == SectionEnrollmentStatus.Active);
            Assert.Equal(2, enrolledK26Count); // Enrolled cleanly in ALL 2 subjects of CNPM-K26A!
        }

        // 4. Promote full cohort CNPM-K26A (31 SV >= 23 min) into Học kỳ 2 with NEW different instructor GV03!
        var expectedPromotedCount = db.Set<CohortMembership>().Count(m => m.CohortId == cnpmK26A.Id && m.IsCurrent);
        Assert.Equal(31, expectedPromotedCount);
        await controller.PromoteCohort(cnpmK26A.Id, term2.Id, [se202.Id], gv03.Id, 35, onlyPassed: false, autoMergeIfUnderfilled: false);
        Assert.True(db.Set<CohortTerm>().Any(ct => ct.CohortId == cnpmK26A.Id && ct.TermId == term2.Id && ct.SemesterNo == 2));
        var promotedSec = db.Set<ClassSection>().Single(s => s.CohortId == cnpmK26A.Id && s.TermId == term2.Id && s.CourseId == se202.Id);
        Assert.Equal(expectedPromotedCount, db.Set<SectionEnrollment>().Count(e => e.ClassSectionId == promotedSec.Id && e.Status == SectionEnrollmentStatus.Active));
        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task Admin_can_bulk_enroll_multiple_students_and_promote_passed_class_to_next_term_with_different_instructor()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var portal = scope.ServiceProvider.GetRequiredService<AcademicPortalService>();
        var adminUser = db.Users.First(u => u.Role == UserRoles.Admin);
        var adminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()),
            new Claim(ClaimTypes.Name, adminUser.FullName),
            new Claim(ClaimTypes.Role, UserRoles.Admin)
        ], "Test"));

        var controller = new Controllers.ClassesController(db, portal)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = adminPrincipal }
            },
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
                new Microsoft.AspNetCore.Http.DefaultHttpContext(),
                new TestTempDataProvider())
        };

        var curTerm = db.Set<AcademicTerm>().Single(t => t.Name == "Học kỳ 1 · 2026–2027");
        var nextTerm = db.Set<AcademicTerm>().Single(t => t.Name == "Học kỳ 2 · 2026–2027");
        var course1 = db.Courses.Single(c => c.CourseCode == "LOG201");
        var course2 = db.Courses.Single(c => c.CourseCode == "SE301");
        var gv05 = db.Instructors.Single(i => i.InstructorCode == "GV05");
        var gv08 = db.Instructors.Single(i => i.InstructorCode == "GV08");

        // 1. Admin creates a brand new class
        await controller.Create("LOG201-TEST", course1.Id, curTerm.Id, gv05.Id, 35);
        var newSec = db.Set<ClassSection>().Single(s => s.SectionCode == "LOG201-TEST");

        // 2. Bulk enroll 3 students at once: 2 eligible Active students + 1 Deferred student (SV2591) -> 2 added, 1 skipped!
        var svActive1 = db.Students.Single(s => s.StudentCode == "SV2601");
        var svActive2 = db.Students.Single(s => s.StudentCode == "SV2602");
        var svDeferred = db.Students.Single(s => s.StudentCode == "SV2591");
        await controller.BulkEnroll(newSec.Id, [svActive1.Id, svActive2.Id, svDeferred.Id], "Xếp lớp hàng loạt");

        var enrolledIds = db.Set<SectionEnrollment>()
            .Where(e => e.ClassSectionId == newSec.Id && e.Status == SectionEnrollmentStatus.Active)
            .Select(e => e.StudentId)
            .ToList();
        Assert.Contains(svActive1.Id, enrolledIds);
        Assert.Contains(svActive2.Id, enrolledIds);
        Assert.DoesNotContain(svDeferred.Id, enrolledIds);

        // 3. Publish grades: svActive1 PASSES (8.5), svActive2 FAILS (3.5)
        var assess = new Assessment { SectionId = newSec.Id, Name = "Cuối kỳ", Weight = 100 };
        db.Add(assess);
        await db.SaveChangesAsync();
        var enr1 = db.Set<SectionEnrollment>().Single(e => e.ClassSectionId == newSec.Id && e.StudentId == svActive1.Id);
        var enr2 = db.Set<SectionEnrollment>().Single(e => e.ClassSectionId == newSec.Id && e.StudentId == svActive2.Id);
        db.AddRange(
            new Grade { SectionEnrollmentId = enr1.Id, StudentId = svActive1.Id, AssessmentId = assess.Id, Score = 8.5, State = "Published", Feedback = "Đạt" },
            new Grade { SectionEnrollmentId = enr2.Id, StudentId = svActive2.Id, AssessmentId = assess.Id, Score = 3.5, State = "Published", Feedback = "Chưa đạt" });
        await db.SaveChangesAsync();

        // 4. Promote class to next term (HK2 2026-2027) with NEW course SE301 and DIFFERENT instructor GV08!
        await controller.PromoteClass(newSec.Id, "SE301-NEXT", course2.Id, nextTerm.Id, gv08.Id, 35, onlyPassed: true);

        var promotedSec = db.Set<ClassSection>().Single(s => s.SectionCode == "SE301-NEXT" && s.TermId == nextTerm.Id);
        var promotedAssign = db.Set<TeachingAssignment>().Single(a => a.ClassSectionId == promotedSec.Id && a.EndedAt == null);
        Assert.Equal(gv08.Id, promotedAssign.InstructorId); // Different instructor!

        var promotedStudentIds = db.Set<SectionEnrollment>()
            .Where(e => e.ClassSectionId == promotedSec.Id && e.Status == SectionEnrollmentStatus.Active)
            .Select(e => e.StudentId)
            .ToList();
        Assert.Contains(svActive1.Id, promotedStudentIds);       // Passed -> promoted!
        Assert.DoesNotContain(svActive2.Id, promotedStudentIds); // Failed (<5.0) -> held back!
    }

    [Fact]
    public async Task Students_directory_surfaces_new_students_first_supports_grouping_pagination_and_bulk_onboarding()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var studentService = scope.ServiceProvider.GetRequiredService<IStudentService>();
        var gmailService = scope.ServiceProvider.GetRequiredService<IGmailAccountService>();
        var portal = scope.ServiceProvider.GetRequiredService<AcademicPortalService>();
        var adminUser = db.Users.First(u => u.Role == UserRoles.Admin);
        var adminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()),
            new Claim(ClaimTypes.Name, adminUser.FullName),
            new Claim(ClaimTypes.Role, UserRoles.Admin)
        ], "Test"));

        // Create a brand-new student via 2-step Admin OTP flow
        var start = await gmailService.StartAdminProfileCreationAsync(
            new AdminProfileCreateRequest(UserRoles.Student, "BH9901", "Trần Mới Nhập Học", "tranmoinhaphoc9901@gmail.com", "DemoTest@123", "0909123456", DateTime.Today),
            adminUser.Id);
        Assert.True(start.Succeeded);
        var done = await gmailService.CompleteAdminProfileCreationAsync(start.PendingToken!, start.DevPreviewCode!, UserRoles.Student, adminUser.Id);
        Assert.True(done.Succeeded);

        var controller = new Controllers.StudentsController(studentService, db, gmailService, portal)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = adminPrincipal }
            },
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
                new Microsoft.AspNetCore.Http.DefaultHttpContext(),
                new TestTempDataProvider())
        };

        // 1. Default view (sort=newest, pageSize=15): brand-new student appears IMMEDIATELY at Row #1!
        var defaultView = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await controller.Index());
        var page1 = Assert.IsAssignableFrom<IReadOnlyList<Student>>(defaultView.Model);
        Assert.Equal(15, page1.Count);
        Assert.Equal("BH9901", page1[0].StudentCode);

        // 2. Onboarding tab ("new") catches the newly created unassigned student
        var newTabView = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await controller.Index(tab: "new"));
        var newList = Assert.IsAssignableFrom<IReadOnlyList<Student>>(newTabView.Model);
        Assert.Contains(newList, s => s.StudentCode == "BH9901");

        // 3. Cohort grouped view puts unassigned new student into "Sinh viên mới / Chờ xếp lớp" bucket first
        var groupedView = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await controller.Index(group: "cohort"));
        var groups = Assert.IsType<List<(string GroupTitle, string GroupSubtitle, List<Student> Items)>>(groupedView.ViewData["GroupedStudents"]);
        Assert.NotEmpty(groups);
        Assert.Contains("Chờ xếp lớp", groups[0].GroupTitle);
        Assert.Contains(groups[0].Items, s => s.StudentCode == "BH9901");

        // 4. BulkAction directly from /Students enrolls BH9901 into an open class
        var newStudent = db.Students.Single(s => s.StudentCode == "BH9901");
        var openSec = db.Set<ClassSection>().First(s => s.SectionCode == "SE101-01");
        await controller.BulkAction([newStudent.Id], "enroll", openSec.Id, null, "Xếp lớp nhanh từ /Students", "new");
        Assert.True(db.Set<SectionEnrollment>().Any(e => e.ClassSectionId == openSec.Id && e.StudentId == newStudent.Id && e.Status == SectionEnrollmentStatus.Active));

        // 5. BulkAction status change updates status cleanly
        await controller.BulkAction([newStudent.Id], "status", null, StudentStatus.Deferred, null, "all");
        Assert.Equal(StudentStatus.Deferred, db.Students.AsNoTracking().Single(s => s.Id == newStudent.Id).Status);

        // 6. Regular students show 1 administrative class; tab="multi" surfaces ONLY the 6 Học vượt / Học lại 2-class students!
        var multiView = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await controller.Index(tab: "multi", pageSize: 30));
        var multiList = Assert.IsAssignableFrom<IReadOnlyList<Student>>(multiView.Model);
        var metaDict = Assert.IsType<Dictionary<int, StudentHierarchyMeta>>(multiView.ViewData["StudentMeta"]);
        Assert.Equal(6, multiList.Count);
        Assert.All(multiList, s => Assert.Equal(2, metaDict[s.Id].ClassCount));
        var sv2601 = db.Students.Single(s => s.StudentCode == "SV2601");
        Assert.Equal(1, metaDict[sv2601.Id].ClassCount);
        Assert.Equal(["CNPM-K26A"], metaDict[sv2601.Id].ClassCodes);
    }

    private sealed class TestTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(Microsoft.AspNetCore.Http.HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(Microsoft.AspNetCore.Http.HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task User_can_link_verify_check_gmail_and_reset_password_via_otp()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var gmailService = scope.ServiceProvider.GetRequiredService<IGmailAccountService>();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // 1. Link & verify Gmail for an unlinked student account
        var thuHa = new UserAccount
        {
            Email = "thuha.student@campus.local",
            FullName = "Lê Thu Hà",
            PasswordHash = Infrastructure.Auth.PasswordHasher.HashPassword("CampusDemo@123"),
            Role = UserRoles.Student,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Users.Add(thuHa);
        await db.SaveChangesAsync();
        var targetGmail = "lethuha.student2026@gmail.com";

        var linkReq = await gmailService.RequestLinkCodeAsync(thuHa.Id, targetGmail);
        Assert.True(linkReq.Succeeded);
        Assert.Equal(EmailDeliveryMode.DevPreview, linkReq.DeliveryMode);
        Assert.NotNull(linkReq.DevPreviewCode);
        Assert.Equal(6, linkReq.DevPreviewCode!.Length);

        // Wrong OTP fails
        var wrongVerify = await gmailService.VerifyLinkCodeAsync(thuHa.Id, targetGmail, "000000");
        Assert.False(wrongVerify.Succeeded);

        // Correct OTP succeeds
        var verifyRes = await gmailService.VerifyLinkCodeAsync(thuHa.Id, targetGmail, linkReq.DevPreviewCode);
        Assert.True(verifyRes.Succeeded);

        // 2. Check Gmail accuracy (including dotted alias & cross-checking account pair)
        var checkMatch = await gmailService.CheckGmailAsync("le.thu.ha.student2026@gmail.com", "thuha.student@campus.local", checkMailServer: false);
        Assert.True(checkMatch.IsFormatValid);
        Assert.True(checkMatch.AccountFound);
        Assert.True(checkMatch.PairMatchesAccount);
        Assert.True(checkMatch.IsGmailVerified);
        Assert.True(checkMatch.CanRecoverPassword);

        var checkMismatch = await gmailService.CheckGmailAsync("someoneelse2026@gmail.com", "thuha.student@campus.local", checkMailServer: false);
        Assert.True(checkMismatch.IsFormatValid);
        Assert.False(checkMismatch.PairMatchesAccount);

        // 3. Forgot password rejects wrong confirmGmail
        var mismatchReset = await gmailService.RequestPasswordResetAsync("thuha.student@campus.local", "wronggmail2026@gmail.com");
        Assert.False(mismatchReset.Succeeded);

        // 4. Forgot password sends OTP and resets password cleanly
        var resetReq = await gmailService.RequestPasswordResetAsync("thuha.student@campus.local", targetGmail);
        Assert.True(resetReq.Succeeded);
        Assert.NotNull(resetReq.DevPreviewCode);

        var oldTokenVersion = (await db.Users.FindAsync(thuHa.Id))!.TokenVersion;
        var resetDone = await gmailService.ResetPasswordWithCodeAsync(targetGmail, resetReq.DevPreviewCode!, "NewSecure@2026");
        Assert.True(resetDone.Succeeded);

        // Old password fails, new password succeeds, and TokenVersion rotated
        var oldLogin = await authService.LoginAsync("thuha.student@campus.local", "CampusDemo@123");
        Assert.False(oldLogin.Succeeded);

        var newLogin = await authService.LoginAsync("thuha.student@campus.local", "NewSecure@2026");
        Assert.True(newLogin.Succeeded);
        Assert.NotEqual(oldTokenVersion, newLogin.Account!.TokenVersion);
    }

    [Fact]
    public async Task Admin_can_save_and_encrypt_gmail_smtp_settings()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var sender = scope.ServiceProvider.GetRequiredService<IGmailEmailSender>();
        var initial = await sender.GetSettingsAsync();
        Assert.False(initial.IsConfiguredForLiveDelivery);

        var invalid = await sender.SaveSettingsAsync(true, "notgmail@yahoo.com", "Campus", "abcd efgh ijkl mnop", false);
        Assert.False(invalid.Succeeded);

        var saved = await sender.SaveSettingsAsync(true, "campus.mailer2026@gmail.com", "Campus Học vụ", "abcd efgh ijkl mnop", false);
        Assert.True(saved.Succeeded);

        var loaded = await sender.GetSettingsAsync();
        Assert.True(loaded.IsConfiguredForLiveDelivery);
        Assert.Equal("campus.mailer2026@gmail.com", loaded.SenderEmail);
        Assert.True(loaded.HasAppPassword);

        // Verify password is encrypted at rest, never plaintext
        var rawStored = await database.ScalarAsync<string>("SELECT Value FROM PortalSetting WHERE Key = 'GmailSmtp.AppPasswordProtected'");
        Assert.DoesNotContain("abcdefghijklmnop", rawStored);
    }

    [Fact]
    public async Task User_can_verify_gmail_via_one_click_magic_link_token()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var gmailService = scope.ServiceProvider.GetRequiredService<IGmailAccountService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var user = new UserAccount
        {
            Email = "giahuy.student@campus.local",
            FullName = "Phạm Gia Huy",
            PasswordHash = Infrastructure.Auth.PasswordHasher.HashPassword("CampusDemo@123"),
            Role = UserRoles.Student,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var targetGmail = "phamgiahuy.campus2026@gmail.com";

        var link = gmailService.CreateVerificationLink(user.Id, targetGmail, "http://localhost:5000/Account/ConfirmGmail");
        var token = Uri.UnescapeDataString(link.Split("token=", 2)[1]);

        // Tampered token fails
        var badResult = await gmailService.ConfirmGmailByTokenAsync(token + "x");
        Assert.False(badResult.Succeeded);

        // Valid token immediately verifies Gmail
        var okResult = await gmailService.ConfirmGmailByTokenAsync(token);
        Assert.True(okResult.Succeeded);

        await db.Entry(user).ReloadAsync();
        Assert.Equal(targetGmail, user.LinkedGmail);
        Assert.True(user.IsGmailVerified);
    }

    [Fact]
    public async Task Admin_can_save_notification_preferences_and_dispatch_section_announcement()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var notify = scope.ServiceProvider.GetRequiredService<IGmailNotificationService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var prefs = await notify.GetPreferencesAsync();
        Assert.True(prefs.Attendance);
        prefs.Attendance = false;
        prefs.GradePublished = true;
        await notify.SavePreferencesAsync(prefs);

        var reloaded = await notify.GetPreferencesAsync();
        Assert.False(reloaded.Attendance);
        Assert.True(reloaded.GradePublished);

        var admin = db.Users.First(u => u.Role == UserRoles.Admin);
        var section = db.Set<ClassSection>().First(s => s.SectionCode == "SE201-01");
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new Claim(ClaimTypes.Name, admin.FullName),
            new Claim(ClaimTypes.Role, UserRoles.Admin)
        ], "Test"));

        var result = await notify.SendCustomAnnouncementAsync(principal, new SendNotificationForm
        {
            AudienceType = "section",
            SectionId = section.Id,
            Subject = "Thông báo lịch bảo vệ đồ án",
            Message = "Các nhóm chuẩn bị slide và demo mã nguồn đúng giờ.",
            IncludeVerificationLink = true
        }, "http://localhost:5000/Account/ConfirmGmail");

        Assert.True(result.Succeeded);
        Assert.Equal(30, result.SentCount);
        Assert.Equal(0, result.FailedCount);
        Assert.Equal(30L, await database.ScalarAsync<long>("SELECT count(*) FROM EmailDeliveryLog"));
    }

    [Fact]
    public async Task V4_academic_rules_enforce_teacher_scope_grading_timed_attendance_progression_exams_and_conflicts()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var portal = scope.ServiceProvider.GetRequiredService<AcademicPortalService>();
        var progression = scope.ServiceProvider.GetRequiredService<AcademicProgressionService>();

        static ClaimsPrincipal PrincipalFor(UserAccount u) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new Claim(ClaimTypes.Name, u.FullName),
            new Claim(ClaimTypes.Role, u.Role)
        ], "Test"));

        var admin = PrincipalFor(db.Users.First(u => u.Role == UserRoles.Admin));
        var gv01User = db.Users.Single(u => u.Email == "hoangducmanh.gv@gmail.com"); // SE201-01 primary instructor
        var gv01 = PrincipalFor(gv01User);
        var gv02Inst = db.Instructors.Single(i => i.InstructorCode == "GV02"); // Busy Monday 08:00-10:00 (SE101-01)
        var gv08Inst = db.Instructors.Single(i => i.InstructorCode == "GV08"); // Free Monday 08:00-10:00

        var se201 = db.Set<ClassSection>().Single(s => s.SectionCode == "SE201-01");
        var se101 = db.Set<ClassSection>().Single(s => s.SectionCode == "SE101-01");
        var se301Next = db.Set<ClassSection>().Single(s => s.SectionCode == "SE301-01");
        var log301Next = db.Set<ClassSection>().Single(s => s.SectionCode == "LOG301-01");
        var log101 = db.Set<ClassSection>().Single(s => s.SectionCode == "LOG101-01");

        var sv2402 = db.Students.Single(s => s.StudentCode == "SV2402");
        var sv2402Principal = PrincipalFor(db.Users.Single(u => u.Id == sv2402.UserId));
        var sv2401 = db.Students.Single(s => s.StudentCode == "SV2401");
        var sv2401Principal = PrincipalFor(db.Users.Single(u => u.Id == sv2401.UserId));
        var sv2501 = db.Students.Single(s => s.StudentCode == "SV2501");

        // 1. Strict teacher scope on classes & requests:
        // GV01 sees ONLY their own SE* sections, sees student Attendance request on SE201-01, and does NOT see Admin-only Other/Accelerated requests!
        var gv01Portal = await portal.Read(gv01, null, null, null, null, null, null);
        Assert.All(gv01Portal.Sections, sec => Assert.StartsWith("SE", sec.SectionCode));
        Assert.Contains(gv01Portal.Requests, r => r.Kind == "Attendance" && r.SectionId == se201.Id);
        Assert.DoesNotContain(gv01Portal.Requests, r => r.Kind is "Other" or "Accelerated" or "Enrollment" or "Transfer");

        // Teacher cannot reply to an Admin-only "Other" request even if knowing its ID
        var otherReq = db.Set<AcademicRequest>().First(r => r.Kind == "Other" && r.SectionId == se201.Id);
        var forbiddenReply = await Assert.ThrowsAsync<ArgumentException>(() => portal.Apply(gv01, new AcademicCommand
        {
            Action = "reply", SectionId = se201.Id, RequestId = otherReq.Id, Note = "Thử phản hồi thay Admin"
        }));
        Assert.Contains("Phòng đào tạo", forbiddenReply.Message);

        // Teacher CAN approve/resolve Attendance request for their own class, while Admin is redirected to let the class teacher handle it!
        var attReq = db.Set<AcademicRequest>().First(r => r.Kind == "Attendance" && r.SectionId == se201.Id);
        var adminBlockedAtt = await Assert.ThrowsAsync<ArgumentException>(() => portal.Apply(admin, new AcademicCommand
        {
            Action = "approve", SectionId = se201.Id, RequestId = attReq.Id, Note = "Admin thử duyệt thay GV"
        }));
        Assert.Contains("Giảng viên phụ trách lớp", adminBlockedAtt.Message);

        await portal.Apply(gv01, new AcademicCommand
        {
            Action = "approve", SectionId = se201.Id, RequestId = attReq.Id, Note = "Thầy đã chấp nhận và ghi nhận lý do đi trễ của em."
        });

        // 2. Strict student exam & attendance visibility:
        // SV2402 is ONLY actively enrolled in SE201-01 -> ONLY sees SE201-01's exam (not LOG101/etc.) and sees own marks!
        var sv2402Portal = await portal.Read(sv2402Principal, null, null, null, null, null, null);
        Assert.Single(sv2402Portal.Exams);
        Assert.Equal(se201.Id, sv2402Portal.Exams[0].SectionId);
        Assert.NotEmpty(sv2402Portal.Marks);

        // 3. Teacher-only grading: Admin is blocked, assigned instructor GV01 succeeds
        var se201Assess = db.Set<Assessment>().First(a => a.SectionId == se201.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => portal.Apply(admin, new AcademicCommand
        {
            Action = "grade", SectionId = se201.Id, StudentId = sv2501.Id, AssessmentId = se201Assess.Id, Score = 9.5, Note = "Admin sửa"
        }));

        await portal.Apply(gv01, new AcademicCommand
        {
            Action = "grade", SectionId = se201.Id, StudentId = sv2501.Id, AssessmentId = se201Assess.Id, Score = 9.0, Note = "GV chấm lại"
        });

        // 4. Timed attendance: Past session throws ArgumentException; live today session succeeds for GV01
        var vnNow = AcademicPortalService.CurrentVietnamTime();
        var todayVn = DateOnly.FromDateTime(vnNow.DateTime);
        var timeVn = TimeOnly.FromDateTime(vnNow.DateTime);

        var pastSession = db.Set<ClassSession>().First(s => s.SectionId == se201.Id && s.Day < todayVn && s.Status == ClassSessionStatus.Scheduled);
        var pastEx = await Assert.ThrowsAsync<ArgumentException>(() => portal.SaveClassAttendanceAsync(
            gv01, se201.Id, pastSession.Id,
            new Dictionary<int, (string, string)> { [sv2501.Id] = ("Present", "") }));
        Assert.Contains("hết giờ điểm danh", pastEx.Message);

        var liveSession = db.Set<ClassSession>().First(s => s.SectionId == se201.Id && s.Day == todayVn && s.From <= timeVn && timeVn <= s.Until && s.Status == ClassSessionStatus.Scheduled);
        var savedCount = await portal.SaveClassAttendanceAsync(
            gv01, se201.Id, liveSession.Id,
            new Dictionary<int, (string, string)> { [sv2501.Id] = ("Present", "Đúng giờ") });
        Assert.Equal(1, savedCount);

        // 5. Progression rules: SV2402 failed SE201 (passed SE101) -> HeldBack, exempt from SE101, blocked from upper SE301 (Sem 3) & Accelerated
        var rep2402 = await progression.GetStudentReportAsync(sv2402.Id);
        Assert.NotNull(rep2402);
        Assert.Equal("HeldBack", rep2402!.ProgressionState);
        Assert.False(rep2402.CanAccelerate);
        Assert.Contains(rep2402.PassedCourses, c => c.CourseCode == "SE101");
        Assert.Contains(rep2402.UnresolvedFailedCourses, c => c.CourseCode == "SE201" && c.IsCurrentlyRetaking);

        var exemptEx = await Assert.ThrowsAsync<EnrollmentConflictException>(() => portal.Apply(admin, new AcademicCommand
        {
            Action = "enroll", SectionId = se101.Id, StudentId = sv2402.Id, Note = "Thử xếp lại môn đã đạt"
        }));
        Assert.Contains("miễn học lại", exemptEx.Message);

        var heldBackEx = await Assert.ThrowsAsync<EnrollmentConflictException>(() => portal.Apply(admin, new AcademicCommand
        {
            Action = "enroll", SectionId = se301Next.Id, StudentId = sv2402.Id, Note = "Thử lên lớp trên khi còn nợ môn"
        }));
        Assert.Contains("chưa được duyệt lên lớp trên", heldBackEx.Message);

        var accelBlocked = await Assert.ThrowsAsync<ArgumentException>(() => portal.Apply(sv2402Principal, new AcademicCommand
        {
            Action = "request", SectionId = se301Next.Id, Status = "Accelerated", Note = "Em muốn học vượt"
        }));
        Assert.Contains("chưa đạt", accelBlocked.Message);

        // SV2401 passed everything -> EligibleForPromotion and can submit Accelerated & Other requests
        var rep2401 = await progression.GetStudentReportAsync(sv2401.Id);
        Assert.NotNull(rep2401);
        Assert.Equal("EligibleForPromotion", rep2401!.ProgressionState);
        Assert.True(rep2401.CanAccelerate);

        await portal.Apply(sv2401Principal, new AcademicCommand
        {
            Action = "request", SectionId = log301Next.Id, Status = "Accelerated", Note = "Em đạt GPA cao xin học vượt"
        });

        await Assert.ThrowsAsync<ArgumentException>(() => portal.Apply(sv2401Principal, new AcademicCommand
        {
            Action = "request", SectionId = log301Next.Id, Status = "Other", OtherKind = "", Note = "Chi tiết yêu cầu"
        }));
        await portal.Apply(sv2401Principal, new AcademicCommand
        {
            Action = "request", SectionId = log301Next.Id, Status = "Other", OtherKind = "Xin bảng điểm song ngữ", Note = "Cần nộp hồ sơ học bổng"
        });
        Assert.True(db.Set<AcademicRequest>().Any(r => r.Kind == "Other" && r.Reason == "[Xin bảng điểm song ngữ] Cần nộp hồ sơ học bổng"));

        // 6. Parallel classes & instructor conflict check on substitute_session:
        // LOG101-01 runs Monday 08:00-10:00 in parallel with SE101-01 (taught by GV02).
        // Assigning GV02 to substitute LOG101-01 on Monday 08:00-10:00 MUST fail, while assigning free GV08 succeeds!
        var logMon = db.Set<ClassSession>().First(s => s.SectionId == log101.Id && s.Day.DayOfWeek == DayOfWeek.Monday && s.Status == ClassSessionStatus.Scheduled);
        await Assert.ThrowsAsync<EnrollmentConflictException>(() => portal.Apply(admin, new AcademicCommand
        {
            Action = "substitute_session", SectionId = log101.Id, SessionId = logMon.Id, InstructorId = gv02Inst.Id, Note = "Thử dạy thay trùng giờ"
        }));

        await portal.Apply(admin, new AcademicCommand
        {
            Action = "substitute_session", SectionId = log101.Id, SessionId = logMon.Id, InstructorId = gv08Inst.Id, Note = "GV05 bận, GV08 dạy thay"
        });
        var reloadedLogMon = db.Set<ClassSession>().AsNoTracking().Single(s => s.Id == logMon.Id);
        Assert.Equal(gv08Inst.Id, reloadedLogMon.SubstituteInstructorId);
        Assert.Equal(ClassSessionChangeType.Substitute, reloadedLogMon.ChangeType);

        // 7. 1-class default & max-2-class simultaneous rule:
        // SV2601 (in CNPM-K26A HK1) CANNOT enroll into a 2nd same-term class (LOG-K26A HK1);
        // SV2503 (already in 2 classes: CNPM-K25A HK2 + CNPM-K24A HK3 Học vượt) CANNOT enroll into a 3rd class (LOG202-01)!
        var sv2601 = db.Students.Single(s => s.StudentCode == "SV2601");
        var sv2503 = db.Students.Single(s => s.StudentCode == "SV2503");
        var log201Hk1 = db.Set<ClassSection>().Single(s => s.SectionCode == "LOG201-01");
        var log202Hk2 = db.Set<ClassSection>().Single(s => s.SectionCode == "LOG202-01");

        var sameTermEx = await Assert.ThrowsAsync<EnrollmentConflictException>(() => portal.Apply(admin, new AcademicCommand
        {
            Action = "enroll", SectionId = log201Hk1.Id, StudentId = sv2601.Id, Note = "Xếp thêm lớp cùng kỳ"
        }));
        Assert.Contains("1 lớp chính quy", sameTermEx.Message);

        var thirdClassEx = await Assert.ThrowsAsync<EnrollmentConflictException>(() => portal.Apply(admin, new AcademicCommand
        {
            Action = "enroll", SectionId = log202Hk2.Id, StudentId = sv2503.Id, Note = "Học vượt lớp thứ 3"
        }));
        Assert.Contains("tối đa 2 lớp", thirdClassEx.Message);
    }

    [Fact]
    public async Task Admin_creating_student_and_instructor_requires_gmail_otp_before_saving_to_database()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var gmailService = scope.ServiceProvider.GetRequiredService<IGmailAccountService>();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var adminId = db.Users.First(u => u.Role == UserRoles.Admin).Id;

        // 1. Non-Gmail rejected immediately for both Student & Instructor
        var badStudent = await gmailService.StartAdminProfileCreationAsync(
            new AdminProfileCreateRequest(UserRoles.Student, "SV9910", "Nguyễn Văn Lỗi", "notgmail@yahoo.com", "DemoTest@123"),
            adminId);
        Assert.False(badStudent.Succeeded);

        var badInstructor = await gmailService.StartAdminProfileCreationAsync(
            new AdminProfileCreateRequest(UserRoles.Instructor, "GV99", "TS. Lỗi Email", "notgmail@outlook.com", "DemoTest@123", Department: "Công nghệ phần mềm"),
            adminId);
        Assert.False(badInstructor.Succeeded);

        // 2. Admin creates Student -> Step 1 sends OTP, creates ZERO DB records
        var studentGmail = "admincreated.sv9910@gmail.com";
        var stStart = await gmailService.StartAdminProfileCreationAsync(
            new AdminProfileCreateRequest(UserRoles.Student, "SV9910", "Trần Văn OTP", studentGmail, "DemoTest@123", "0912349910", new DateTime(2026, 9, 1)),
            adminId);
        Assert.True(stStart.Succeeded);
        Assert.NotNull(stStart.PendingToken);
        Assert.NotNull(stStart.DevPreviewCode);
        Assert.Equal(6, stStart.DevPreviewCode!.Length);
        Assert.False(db.Users.Any(u => u.Email == studentGmail));
        Assert.False(db.Students.Any(s => s.StudentCode == "SV9910"));

        // Wrong OTP & wrong expected role both fail without creating records
        var stWrongOtp = await gmailService.CompleteAdminProfileCreationAsync(stStart.PendingToken!, "000000", UserRoles.Student, adminId);
        Assert.False(stWrongOtp.Succeeded);
        var stWrongRole = await gmailService.CompleteAdminProfileCreationAsync(stStart.PendingToken!, stStart.DevPreviewCode!, UserRoles.Instructor, adminId);
        Assert.False(stWrongRole.Succeeded);
        Assert.False(db.Users.Any(u => u.Email == studentGmail));

        // Step 2: Correct OTP creates verified User + Student atomically
        var stDone = await gmailService.CompleteAdminProfileCreationAsync(stStart.PendingToken!, stStart.DevPreviewCode!, UserRoles.Student, adminId);
        Assert.True(stDone.Succeeded);
        Assert.Equal("SV9910", stDone.StudentCode);

        var stUser = db.Users.AsNoTracking().Single(u => u.Email == studentGmail);
        Assert.Equal(studentGmail, stUser.LinkedGmail);
        Assert.True(stUser.IsGmailVerified);
        Assert.True(stUser.MustChangePassword);
        Assert.Equal(UserRoles.Student, stUser.Role);
        var stProfile = db.Students.AsNoTracking().Single(s => s.UserId == stUser.Id);
        Assert.Equal("SV9910", stProfile.StudentCode);
        Assert.Equal("0912349910", stProfile.PhoneNumber);
        Assert.True((await authService.LoginAsync(studentGmail, "DemoTest@123")).Succeeded);

        // 3. Admin creates Instructor -> Step 1 sends OTP, creates ZERO DB records
        var instGmail = "admincreated.gv99@gmail.com";
        var gvStart = await gmailService.StartAdminProfileCreationAsync(
            new AdminProfileCreateRequest(UserRoles.Instructor, "GV99", "TS. Nguyễn Minh OTP", instGmail, "DemoTest@123", Department: "Công nghệ phần mềm"),
            adminId);
        Assert.True(gvStart.Succeeded);
        Assert.NotNull(gvStart.PendingToken);
        Assert.NotNull(gvStart.DevPreviewCode);
        Assert.False(db.Users.Any(u => u.Email == instGmail));
        Assert.False(db.Instructors.Any(i => i.InstructorCode == "GV99"));

        // Wrong OTP fails & creates 0 records
        var gvWrong = await gmailService.CompleteAdminProfileCreationAsync(gvStart.PendingToken!, "999999", UserRoles.Instructor, adminId);
        Assert.False(gvWrong.Succeeded);
        Assert.False(db.Users.Any(u => u.Email == instGmail));

        // Step 2: Correct OTP creates verified User + Instructor atomically
        var gvDone = await gmailService.CompleteAdminProfileCreationAsync(gvStart.PendingToken!, gvStart.DevPreviewCode!, UserRoles.Instructor, adminId);
        Assert.True(gvDone.Succeeded);
        Assert.Equal("GV99", gvDone.StudentCode);

        var gvUser = db.Users.AsNoTracking().Single(u => u.Email == instGmail);
        Assert.Equal(instGmail, gvUser.LinkedGmail);
        Assert.True(gvUser.IsGmailVerified);
        Assert.True(gvUser.MustChangePassword);
        Assert.Equal(UserRoles.Instructor, gvUser.Role);
        var gvProfile = db.Instructors.AsNoTracking().Single(i => i.UserId == gvUser.Id);
        Assert.Equal("GV99", gvProfile.InstructorCode);
        Assert.Equal("Công nghệ phần mềm", gvProfile.Department);
        Assert.True((await authService.LoginAsync(instGmail, "DemoTest@123")).Succeeded);
    }

    [Fact]
    public async Task Student_self_registration_requires_gmail_otp_verification_before_account_is_created()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var gmailService = scope.ServiceProvider.GetRequiredService<IGmailAccountService>();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Non-Gmail rejected immediately
        var nonGmail = await gmailService.StartStudentRegistrationAsync("Nguyễn Văn Test", "notgmail@yahoo.com", "Secure@123");
        Assert.False(nonGmail.Succeeded);

        // Step 1: Valid Gmail sends OTP & returns encrypted PendingToken WITHOUT creating any User or Student yet!
        var targetGmail = "sinhvien.moitoanh2026@gmail.com";
        var start = await gmailService.StartStudentRegistrationAsync("Nguyễn Văn Mới", targetGmail, "Secure@123", "0912349999");
        Assert.True(start.Succeeded);
        Assert.NotNull(start.PendingToken);
        Assert.NotNull(start.DevPreviewCode);
        Assert.Equal(6, start.DevPreviewCode!.Length);

        Assert.False(db.Users.Any(u => u.Email == targetGmail));
        Assert.False(db.Students.Any(s => s.Email == targetGmail));

        // Wrong OTP fails & STILL does not create account
        var wrongOtp = await gmailService.CompleteStudentRegistrationAsync(start.PendingToken!, "000000");
        Assert.False(wrongOtp.Succeeded);
        Assert.False(db.Users.Any(u => u.Email == targetGmail));

        // Step 2: Correct OTP creates verified UserAccount + Student profile atomically!
        var done = await gmailService.CompleteStudentRegistrationAsync(start.PendingToken!, start.DevPreviewCode!);
        Assert.True(done.Succeeded);
        Assert.NotNull(done.StudentCode);

        var createdUser = db.Users.AsNoTracking().Single(u => u.Email == targetGmail);
        Assert.Equal(targetGmail, createdUser.LinkedGmail);
        Assert.True(createdUser.IsGmailVerified);
        Assert.Equal(UserRoles.Student, createdUser.Role);

        var createdStudent = db.Students.AsNoTracking().Single(s => s.UserId == createdUser.Id);
        Assert.Equal("0912349999", createdStudent.PhoneNumber);

        // Newly registered verified student can log in immediately
        var login = await authService.LoginAsync(targetGmail, "Secure@123");
        Assert.True(login.Succeeded);
    }

    [Fact]
    public async Task Csv_dataset_strategies_export_and_import_students_courses_and_grades_cleanly()
    {
        using var database = new TestDatabase();
        await database.UpgradeAsync(Environments.Development);
        await using var app = database.CreateApp(Environments.Development);
        await using var scope = app.Services.CreateAsyncScope();

        var factory = scope.ServiceProvider.GetRequiredService<Application.Csv.ICsvDatasetStrategyFactory>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // 1. Export students & grades via streaming strategies
        var studentStrategy = factory.Resolve("students");
        var courseStrategy = factory.Resolve("courses");
        var gradeStrategy = factory.Resolve("grades");

        await using var studentExport = new MemoryStream();
        var exportedStudents = await studentStrategy.ExportToStreamAsync(studentExport);
        Assert.True(exportedStudents >= 50);

        await using var gradeExport = new MemoryStream();
        var exportedGrades = await gradeStrategy.ExportToStreamAsync(gradeExport);
        Assert.True(exportedGrades >= 100);

        // 2. Import batch of new + updated students
        var studentCsv =
            "StudentCode,FullName,Email,PhoneNumber,EnrolledOn,Status\n" +
            "SV9801,Phạm Minh CSV,phamminhcsv9801@gmail.com,0912009801,2026-09-01,Active\n" +
            "SV9802,Lê Bảo CSV,lebaocsv9802@gmail.com,0912009802,2026-09-01,Active\n" +
            "SV9803,Lỗi Email,notvalid@yahoo.com,0912009803,2026-09-01,Active\n";
        await using var importStudentStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(studentCsv));
        var stReport = await studentStrategy.ImportFromStreamAsync(importStudentStream);
        Assert.Equal(3, stReport.TotalRowsRead);
        Assert.Equal(2, stReport.InsertedCount);
        Assert.Equal(1, stReport.ErrorCount);
        Assert.True(db.Students.Any(s => s.StudentCode == "SV9801"));
        Assert.True(db.Users.Any(u => u.Email == "phamminhcsv9801@gmail.com" && u.GmailVerifiedAtUtc != null));

        // 3. Import new course with faculty link
        var courseCsv =
            "CourseCode,Name,Credits,FacultyName,SemesterNo,Description\n" +
            "SE499,Thực hành Hệ phân tán CSV,3,Công nghệ phần mềm,4,Môn học nhập từ CSV.\n";
        await using var importCourseStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(courseCsv));
        var cReport = await courseStrategy.ImportFromStreamAsync(importCourseStream);
        Assert.Equal(1, cReport.InsertedCount);
        Assert.Equal(0, cReport.ErrorCount);
        Assert.True(db.Courses.Any(c => c.CourseCode == "SE499"));
        Assert.Empty(await database.RowsAsync("PRAGMA foreign_key_check"));
    }
}
