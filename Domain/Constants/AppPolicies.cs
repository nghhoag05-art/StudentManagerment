namespace StudentManagement.Domain.Constants;

public static class AppPolicies
{
    public const string ViewStudents = "Permissions.Students.View";
    public const string ManageStudents = "Permissions.Students.Manage";
    public const string DeleteStudents = "Permissions.Students.Delete";

    public const string ViewCourses = "Permissions.Courses.View";
    public const string ManageCourses = "Permissions.Courses.Manage";

    public const string ViewInstructors = "Permissions.Instructors.View";
    public const string ManageInstructors = "Permissions.Instructors.Manage";

    public const string ManageEnrollments = "Permissions.Enrollments.Manage";
    public const string ViewAttendance = "Permissions.Attendance.View";
    public const string ManageAttendance = "Permissions.Attendance.Manage";
    public const string ManageUsersAndRoles = "Permissions.UsersAndRoles.Manage";

    public static readonly IReadOnlyList<string> All =
    [
        ViewStudents,
        ManageStudents,
        DeleteStudents,
        ViewCourses,
        ManageCourses,
        ViewInstructors,
        ManageInstructors,
        ManageEnrollments,
        ViewAttendance,
        ManageAttendance,
        ManageUsersAndRoles
    ];
}
