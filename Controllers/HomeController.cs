using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ProtectedRoute]
[Authorize]
public sealed class HomeController(
    IStudentService studentService,
    ICourseService courseService,
    IInstructorService instructorService,
    IUserService userService,
    AcademicProfileQueries academic,
    IPermissionChecker permissions) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var canViewStudents = await permissions.HasPermissionAsync(User, AppPolicies.ViewStudents, cancellationToken);
        var canViewCourses = await permissions.HasPermissionAsync(User, AppPolicies.ViewCourses, cancellationToken);
        var canViewInstructors = await permissions.HasPermissionAsync(User, AppPolicies.ViewInstructors, cancellationToken);
        var canManageUsers = await permissions.HasPermissionAsync(User, AppPolicies.ManageUsersAndRoles, cancellationToken);
        var canManageEnrollments = await permissions.HasPermissionAsync(User, AppPolicies.ManageEnrollments, cancellationToken);
        var canManageAttendance = await permissions.HasPermissionAsync(User, AppPolicies.ManageAttendance, cancellationToken);

        IReadOnlyList<Student> students = canViewStudents ? await studentService.GetAllAsync(cancellationToken) : [];
        IReadOnlyList<Instructor> instructors = canViewInstructors ? await instructorService.GetAllAsync(cancellationToken) : [];
        IReadOnlyList<Course> courses = [];
        if (canViewCourses || canManageAttendance)
        {
            courses = await courseService.GetAllAsync(cancellationToken);
        }

        int? userCount = null;
        if (canManageUsers)
        {
            userCount = (await userService.GetAllAsync(cancellationToken)).Count;
        }

        int? enrollmentCount = null;
        if (canManageEnrollments)
        {
            enrollmentCount = await academic.CountActiveEnrollmentsAsync(cancellationToken);
        }

        int? attendanceSessionCount = null;
        if (canManageAttendance)
        {
            attendanceSessionCount = await academic.CountSessionsAsync(cancellationToken);
        }

        var model = new DashboardViewModel
        {
            StudentCount = students.Count,
            CourseCount = canViewCourses ? courses.Count : 0,
            InstructorCount = instructors.Count,
            UserCount = userCount,
            EnrollmentCount = enrollmentCount,
            AttendanceSessionCount = attendanceSessionCount,
            RecentStudents = canViewStudents ? students.Take(5).ToList() : [],
            Courses = canViewCourses ? courses.Take(5).ToList() : []
        };

        return View(model);
    }

    public IActionResult Error() => View();
}
