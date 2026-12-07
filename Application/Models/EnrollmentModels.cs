using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed record EnrollmentSummary(
    int Id,
    int StudentId,
    string StudentCode,
    string StudentName,
    string StudentEmail,
    int CourseId,
    string CourseCode,
    string CourseName,
    int Credits,
    string? InstructorName,
    string? Notes,
    DateTime EnrolledAtUtc)
{
    public static EnrollmentSummary FromEntity(Enrollment enrollment) =>
        new(
            enrollment.Id,
            enrollment.StudentId,
            enrollment.Student?.StudentCode ?? string.Empty,
            enrollment.Student?.FullName ?? string.Empty,
            enrollment.Student?.Email ?? string.Empty,
            enrollment.CourseId,
            enrollment.Course?.CourseCode ?? string.Empty,
            enrollment.Course?.Name ?? string.Empty,
            enrollment.Course?.Credits ?? 0,
            enrollment.Course?.Instructor?.FullName,
            enrollment.Notes,
            enrollment.EnrolledAtUtc);
}

public sealed class EnrollmentForm
{
    [Required(ErrorMessage = "Vui lòng chọn sinh viên.")]
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn sinh viên.")]
    public int StudentId { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn học phần.")]
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn học phần.")]
    public int CourseId { get; set; }

    [StringLength(250)]
    public string? Notes { get; set; }
}

public sealed class EnrollmentsIndexViewModel
{
    public IReadOnlyList<EnrollmentSummary> Enrollments { get; init; } = [];
    public IReadOnlyList<Student> Students { get; init; } = [];
    public IReadOnlyList<Course> Courses { get; init; } = [];
    public EnrollmentForm Form { get; init; } = new();
    public int? FilterCourseId { get; init; }
    public int? FilterStudentId { get; init; }
}

public enum EnrollmentFailureReason
{
    None,
    InvalidInput,
    NotFound,
    AlreadyEnrolled,
    ForbiddenCourse
}

public sealed record EnrollmentCommandResult(
    bool Succeeded,
    EnrollmentFailureReason FailureReason = EnrollmentFailureReason.None,
    string? ErrorMessage = null,
    EnrollmentSummary? Enrollment = null);
