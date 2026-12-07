using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed class DashboardViewModel
{
    public int StudentCount { get; init; }
    public int CourseCount { get; init; }
    public int InstructorCount { get; init; }
    public int? UserCount { get; init; }
    public int? EnrollmentCount { get; init; }
    public int? AttendanceSessionCount { get; init; }
    public IReadOnlyList<Student> RecentStudents { get; init; } = [];
    public IReadOnlyList<Course> Courses { get; init; } = [];
    public Instructor? CurrentInstructorProfile { get; init; }
    public IReadOnlyList<Course> AssignedCourses { get; init; } = [];
    public Student? CurrentStudentProfile { get; init; }
    public IReadOnlyList<EnrollmentSummary> MyEnrollments { get; init; } = [];
    public MyAttendanceViewModel? MyAttendance { get; init; }
}
