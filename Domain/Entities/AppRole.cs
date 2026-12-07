using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Constants;

namespace StudentManagement.Domain.Entities;

public sealed class AppRole
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tên vai trò.")]
    [StringLength(50, MinimumLength = 2, ErrorMessage = "Tên vai trò phải từ 2 đến 50 ký tự.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(200)]
    public string? Description { get; set; }

    public bool IsSystemRole { get; set; }

    public bool CanViewStudents { get; set; }
    public bool CanManageStudents { get; set; }
    public bool CanDeleteStudents { get; set; }

    public bool CanViewCourses { get; set; }
    public bool CanManageCourses { get; set; }

    public bool CanViewInstructors { get; set; }
    public bool CanManageInstructors { get; set; }

    public bool CanManageEnrollments { get; set; }
    public bool CanViewAttendance { get; set; }
    public bool CanManageAttendance { get; set; }
    public bool CanManageUsersAndRoles { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public bool HasPermission(string permission)
    {
        if (Name.Equals(UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Name.Equals(UserRoles.Student, StringComparison.OrdinalIgnoreCase))
        {
            return permission switch
            {
                AppPolicies.ViewCourses => CanViewCourses,
                AppPolicies.ViewAttendance => CanViewAttendance,
                _ => false
            };
        }

        if (Name.Equals(UserRoles.Instructor, StringComparison.OrdinalIgnoreCase))
        {
            return permission switch
            {
                AppPolicies.ViewCourses => CanViewCourses,
                AppPolicies.ViewStudents => CanViewStudents,
                AppPolicies.ViewAttendance => CanViewAttendance || CanManageAttendance,
                AppPolicies.ManageAttendance => CanManageAttendance,
                _ => false
            };
        }
        return permission switch
        {
            AppPolicies.ViewStudents => CanViewStudents || CanManageStudents || CanDeleteStudents,
            AppPolicies.ManageStudents => CanManageStudents,
            AppPolicies.DeleteStudents => CanDeleteStudents,
            AppPolicies.ViewCourses => CanViewCourses || CanManageCourses,
            AppPolicies.ManageCourses => CanManageCourses,
            AppPolicies.ViewInstructors => CanViewInstructors || CanManageInstructors,
            AppPolicies.ManageInstructors => CanManageInstructors,
            AppPolicies.ManageEnrollments => CanManageEnrollments,
            AppPolicies.ViewAttendance => CanViewAttendance || CanManageAttendance,
            AppPolicies.ManageAttendance => CanManageAttendance,
            AppPolicies.ManageUsersAndRoles => CanManageUsersAndRoles,
            _ => false
        };
    }
}
