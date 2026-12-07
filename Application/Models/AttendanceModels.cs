using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed record AttendanceRecordSummary(
    int Id,
    int CourseId,
    string CourseCode,
    string CourseName,
    string? InstructorName,
    int StudentId,
    string StudentCode,
    string StudentName,
    DateOnly SessionDate,
    string Status,
    string? Note,
    DateTime UpdatedAtUtc)
{
    public static AttendanceRecordSummary FromEntity(AttendanceRecord record) =>
        new(
            record.Id,
            record.CourseId,
            record.Course?.CourseCode ?? string.Empty,
            record.Course?.Name ?? string.Empty,
            record.Course?.Instructor?.FullName,
            record.StudentId,
            record.Student?.StudentCode ?? string.Empty,
            record.Student?.FullName ?? string.Empty,
            record.SessionDate,
            record.Status,
            record.Note,
            record.UpdatedAtUtc);
}

public sealed class AttendanceSheetRow
{
    public int StudentId { get; init; }
    public string StudentCode { get; init; } = string.Empty;
    public string StudentName { get; init; } = string.Empty;
    public string StudentEmail { get; init; } = string.Empty;
    public string Status { get; init; } = AttendanceStatus.Present;
    public string? Note { get; init; }
    public bool IsMarkedForDate { get; init; }
    public int PresentCount { get; init; }
    public int LateCount { get; init; }
    public int AbsentCount { get; init; }
    public int TotalSessions => PresentCount + LateCount + AbsentCount;
    public int AttendanceRatePercent => TotalSessions == 0
        ? 100
        : (int)Math.Round((PresentCount + LateCount) * 100.0 / TotalSessions);
}

public sealed record AttendanceSessionSummary(
    DateOnly SessionDate,
    int PresentCount,
    int LateCount,
    int AbsentCount,
    int TotalCount);

public sealed class AttendancePageViewModel
{
    public IReadOnlyList<Course> Courses { get; init; } = [];
    public Course? SelectedCourse { get; init; }
    public DateOnly SessionDate { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public IReadOnlyList<AttendanceSheetRow> Rows { get; init; } = [];
    public IReadOnlyList<AttendanceSessionSummary> Sessions { get; init; } = [];
    public bool CanManage { get; init; }
    public bool IsInstructorScoped { get; init; }
    public Instructor? CurrentInstructor { get; init; }
}

public sealed class MyAttendanceViewModel
{
    public Student? StudentProfile { get; init; }
    public IReadOnlyList<EnrollmentSummary> EnrolledCourses { get; init; } = [];
    public IReadOnlyList<AttendanceRecordSummary> Records { get; init; } = [];
    public int PresentCount => Records.Count(r => r.Status == AttendanceStatus.Present);
    public int LateCount => Records.Count(r => r.Status == AttendanceStatus.Late);
    public int AbsentCount => Records.Count(r => r.Status == AttendanceStatus.Absent);
    public int AttendanceRatePercent => Records.Count == 0
        ? 100
        : (int)Math.Round((PresentCount + LateCount) * 100.0 / Records.Count);
}

public sealed class AttendanceMarkInput
{
    public int StudentId { get; set; }
    public string Status { get; set; } = AttendanceStatus.Present;
    public string? Note { get; set; }
}

public sealed class SaveAttendanceForm
{
    public int CourseId { get; set; }
    public DateOnly SessionDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public List<AttendanceMarkInput> Items { get; set; } = [];
}

public enum AttendanceCommandFailureReason
{
    None,
    CourseNotFound,
    ForbiddenCourse,
    NoEnrolledStudents,
    InvalidInput
}

public sealed record AttendanceCommandResult(
    bool Succeeded,
    AttendanceCommandFailureReason FailureReason = AttendanceCommandFailureReason.None,
    string? ErrorMessage = null,
    int SavedCount = 0);

