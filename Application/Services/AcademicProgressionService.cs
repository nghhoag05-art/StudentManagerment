using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Application.Services;

public sealed record CourseResultSummary(
    int CourseId,
    string CourseCode,
    string CourseName,
    int SemesterNo,
    string TermName,
    double FinalScore,
    bool Passed,
    bool IsCurrentlyRetaking = false,
    string? RetakeSectionCode = null);

public sealed record StudentProgressionReport(
    int StudentId,
    string StudentCode,
    string FullName,
    string Email,
    string ProgressionState, // "EligibleForPromotion" | "HeldBack" | "InProgress"
    string ProgressionLabel,
    string Explanation,
    bool CanAccelerate,
    double? CumulativeGpa,
    IReadOnlyList<CourseResultSummary> PassedCourses,
    IReadOnlyList<CourseResultSummary> UnresolvedFailedCourses,
    IReadOnlyList<string> CurrentClassCodes,
    IReadOnlyList<string> AcceleratedClassCodes);

public sealed class AcademicProgressionService(ApplicationDbContext db)
{
    public const double PassThreshold = 5.0;

    public async Task<bool> HasPassedCourseAsync(int studentId, int courseId, CancellationToken cancellationToken = default)
    {
        var report = await GetStudentReportAsync(studentId, cancellationToken);
        return report is not null && report.PassedCourses.Any(c => c.CourseId == courseId);
    }

    public async Task<IReadOnlyList<CourseResultSummary>> GetUnresolvedFailuresAsync(int studentId, CancellationToken cancellationToken = default)
    {
        var report = await GetStudentReportAsync(studentId, cancellationToken);
        return report?.UnresolvedFailedCourses ?? [];
    }

    public async Task<StudentProgressionReport?> GetStudentReportAsync(int studentId, CancellationToken cancellationToken = default)
    {
        var reports = await GetReportsAsync([studentId], cancellationToken);
        return reports.FirstOrDefault();
    }

    public async Task<IReadOnlyList<StudentProgressionReport>> GetAllReportsAsync(CancellationToken cancellationToken = default) =>
        await GetReportsAsync(null, cancellationToken);

    private async Task<IReadOnlyList<StudentProgressionReport>> GetReportsAsync(
        int[]? filterStudentIds,
        CancellationToken cancellationToken)
    {
        IQueryable<Student> studentQuery = db.Students.AsNoTracking();
        if (filterStudentIds is { Length: > 0 })
        {
            studentQuery = studentQuery.Where(s => Enumerable.Contains(filterStudentIds, s.Id));
        }
        var students = await studentQuery.OrderBy(s => s.StudentCode).ToListAsync(cancellationToken);
        if (students.Count == 0) return [];

        var studentIds = students.Select(s => s.Id).ToArray();
        var enrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => Enumerable.Contains(studentIds, e.StudentId))
            .ToListAsync(cancellationToken);
        var sections = await db.Set<ClassSection>().AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var terms = await db.Set<AcademicTerm>().AsNoTracking().ToDictionaryAsync(t => t.Id, cancellationToken);
        var courses = await db.Courses.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken);
        var programCourses = await db.Set<ProgramCourse>().AsNoTracking().ToListAsync(cancellationToken);
        var semesterByCourse = programCourses.GroupBy(pc => pc.CourseId).ToDictionary(g => g.Key, g => g.Min(x => x.SemesterNo));

        var sectionIds = enrollments.Select(e => e.ClassSectionId).Distinct().ToArray();
        var assessments = await db.Set<Assessment>().AsNoTracking()
            .Where(a => Enumerable.Contains(sectionIds, a.SectionId))
            .ToListAsync(cancellationToken);
        var enrollmentIds = enrollments.Select(e => e.Id).ToArray();
        var publishedGrades = await db.Set<Grade>().AsNoTracking()
            .Where(g => Enumerable.Contains(enrollmentIds, g.SectionEnrollmentId) && g.State == "Published")
            .ToListAsync(cancellationToken);

        var assessmentsBySec = assessments.GroupBy(a => a.SectionId).ToDictionary(g => g.Key, g => g.ToList());
        var gradesByEnroll = publishedGrades.GroupBy(g => g.SectionEnrollmentId).ToDictionary(g => g.Key, g => g.ToList());

        var results = new List<StudentProgressionReport>();
        foreach (var st in students)
        {
            var stEnrolls = enrollments.Where(e => e.StudentId == st.Id).ToList();
            var completedResults = new List<(DateOnly TermStart, CourseResultSummary Summary)>();

            var currentOpenEnrolls = stEnrolls.Where(e =>
                e.Status == SectionEnrollmentStatus.Active &&
                terms.TryGetValue(e.TermId, out var t) && !t.Closed).ToList();

            foreach (var e in stEnrolls)
            {
                if (!courses.TryGetValue(e.CourseId, out var course)) continue;
                if (!terms.TryGetValue(e.TermId, out var term)) continue;
                if (!assessmentsBySec.TryGetValue(e.ClassSectionId, out var secAssessments) || secAssessments.Count == 0) continue;
                if (secAssessments.Sum(a => a.Weight) != 100) continue;
                if (!gradesByEnroll.TryGetValue(e.Id, out var eGrades) || eGrades.Count != secAssessments.Count) continue;

                var weightMap = secAssessments.ToDictionary(a => a.Id, a => a.Weight);
                var score = Math.Round(eGrades.Sum(g => g.Score * weightMap[g.AssessmentId] / 100.0), 2);
                var semNo = semesterByCourse.TryGetValue(course.Id, out var sn) ? sn : 1;
                completedResults.Add((term.Start, new CourseResultSummary(
                    course.Id, course.CourseCode, course.Name, semNo, term.Name, score, score >= PassThreshold)));
            }

            var passedMap = completedResults
                .Where(x => x.Summary.Passed)
                .GroupBy(x => x.Summary.CourseId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderByDescending(x => x.Summary.FinalScore).First().Summary);

            var unresolvedFailures = completedResults
                .Where(x => !x.Summary.Passed && !passedMap.ContainsKey(x.Summary.CourseId))
                .GroupBy(x => x.Summary.CourseId)
                .Select(g =>
                {
                    var latestFail = g.OrderByDescending(x => x.TermStart).First().Summary;
                    var retake = currentOpenEnrolls.FirstOrDefault(e => e.CourseId == latestFail.CourseId);
                    var retakeCode = retake is not null && sections.TryGetValue(retake.ClassSectionId, out var rSec)
                        ? rSec.SectionCode
                        : null;
                    return latestFail with
                    {
                        IsCurrentlyRetaking = retake is not null,
                        RetakeSectionCode = retakeCode
                    };
                })
                .OrderBy(x => x.CourseCode)
                .ToList();

            var passedList = passedMap.Values.OrderBy(x => x.SemesterNo).ThenBy(x => x.CourseCode).ToList();
            var allBestScores = passedList.Select(x => x.FinalScore).Concat(unresolvedFailures.Select(x => x.FinalScore)).ToList();
            double? gpa = allBestScores.Count > 0 ? Math.Round(allBestScores.Average(), 2) : null;

            var currentClassCodes = currentOpenEnrolls
                .Where(e => sections.ContainsKey(e.ClassSectionId))
                .Select(e => sections[e.ClassSectionId].SectionCode)
                .OrderBy(c => c)
                .ToList();

            var acceleratedCodes = currentOpenEnrolls
                .Where(e => !string.IsNullOrWhiteSpace(e.Notes) && e.Notes.Contains("Học vượt", StringComparison.OrdinalIgnoreCase))
                .Where(e => sections.ContainsKey(e.ClassSectionId))
                .Select(e => sections[e.ClassSectionId].SectionCode)
                .OrderBy(c => c)
                .ToList();

            string state, label, explanation;
            if (unresolvedFailures.Count > 0)
            {
                state = "HeldBack";
                label = "Học lại cùng lớp dưới (chưa đủ điều kiện lên lớp)";
                var failCodes = string.Join(", ", unresolvedFailures.Select(f => $"{f.CourseCode} ({f.FinalScore:0.0})"));
                var exemptText = passedList.Count > 0
                    ? $" Các môn đã đạt ({string.Join(", ", passedList.Select(p => p.CourseCode))}) được bảo lưu, không phải học lại."
                    : "";
                explanation = $"Chưa đạt môn: {failCodes} (< {PassThreshold:0.0}) nên không được duyệt lên lớp trên, phải học lại môn chưa đạt cùng lớp dưới.{exemptText}";
            }
            else if (passedList.Count > 0)
            {
                state = "EligibleForPromotion";
                label = "Đủ điều kiện lên lớp trên · Có thể học vượt";
                explanation = $"Đã đạt {passedList.Count} môn (điểm TB {gpa:0.00}). Được duyệt lên kỳ tiếp theo và đủ điều kiện đăng ký học vượt.";
            }
            else
            {
                state = "InProgress";
                label = "Đang học kỳ hiện tại";
                explanation = "Chưa có môn hoàn tất công bố điểm từ các kỳ trước.";
            }

            results.Add(new StudentProgressionReport(
                st.Id,
                st.StudentCode,
                st.FullName,
                st.Email,
                state,
                label,
                explanation,
                CanAccelerate: unresolvedFailures.Count == 0 && st.Status == StudentStatus.Active,
                gpa,
                passedList,
                unresolvedFailures,
                currentClassCodes,
                acceleratedCodes));
        }

        return results;
    }
}
