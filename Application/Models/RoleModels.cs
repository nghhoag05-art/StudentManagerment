using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed record RoleSummary(
    int Id,
    string Name,
    string? Description,
    bool IsSystemRole,
    bool CanViewStudents,
    bool CanManageStudents,
    bool CanDeleteStudents,
    bool CanViewCourses,
    bool CanManageCourses,
    bool CanViewInstructors,
    bool CanManageInstructors,
    bool CanManageEnrollments,
    bool CanViewAttendance,
    bool CanManageAttendance,
    bool CanManageUsersAndRoles,
    int UserCount,
    DateTime CreatedAtUtc)
{
    public static RoleSummary FromEntity(AppRole role, int userCount = 0) =>
        new(
            role.Id,
            role.Name,
            role.Description,
            role.IsSystemRole,
            role.CanViewStudents,
            role.CanManageStudents,
            role.CanDeleteStudents,
            role.CanViewCourses,
            role.CanManageCourses,
            role.CanViewInstructors,
            role.CanManageInstructors,
            role.CanManageEnrollments,
            role.CanViewAttendance,
            role.CanManageAttendance,
            role.CanManageUsersAndRoles,
            userCount,
            role.CreatedAtUtc);
}

public sealed class RoleForm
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
    public bool CanViewCourses { get; set; } = true;
    public bool CanManageCourses { get; set; }
    public bool CanViewInstructors { get; set; }
    public bool CanManageInstructors { get; set; }
    public bool CanManageEnrollments { get; set; }
    public bool CanViewAttendance { get; set; }
    public bool CanManageAttendance { get; set; }
    public bool CanManageUsersAndRoles { get; set; }
}

public sealed class RolesIndexViewModel
{
    public IReadOnlyList<RoleSummary> Roles { get; init; } = [];
    public RoleForm Form { get; init; } = new();
}

public enum RoleCommandFailureReason
{
    None,
    InvalidInput,
    NotFound,
    AlreadyExists,
    ForbiddenOperation
}

public sealed record RoleCommandResult(
    bool Succeeded,
    RoleCommandFailureReason FailureReason = RoleCommandFailureReason.None,
    string? ErrorMessage = null,
    RoleSummary? Role = null);
