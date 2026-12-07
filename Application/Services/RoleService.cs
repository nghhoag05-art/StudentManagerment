using StudentManagement.Application.Models;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public sealed class RoleService(
    IRoleRepository roleRepository,
    IUserRepository userRepository) : IRoleService
{
    public async Task<IReadOnlyList<RoleSummary>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var roles = await roleRepository.GetAllAsync(cancellationToken);
        var counts = await userRepository.GetUserCountsByRoleAsync(cancellationToken);
        return roles
            .Select(role => RoleSummary.FromEntity(role, counts.GetValueOrDefault(role.Name)))
            .ToList();
    }

    public async Task<RoleSummary?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var role = await roleRepository.GetByIdAsync(id, cancellationToken);
        if (role is null)
        {
            return null;
        }

        var count = await userRepository.CountByRoleAsync(role.Name, cancellationToken);
        return RoleSummary.FromEntity(role, count);
    }

    public async Task<RoleSummary?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var role = await roleRepository.GetByNameAsync(name.Trim(), cancellationToken);
        if (role is null)
        {
            return null;
        }

        var count = await userRepository.CountByRoleAsync(role.Name, cancellationToken);
        return RoleSummary.FromEntity(role, count);
    }

    public async Task<RoleCommandResult> CreateAsync(RoleForm form, CancellationToken cancellationToken = default)
    {
        var trimmedName = form.Name.Trim();
        if (trimmedName.Length < 2 || trimmedName.Length > 50)
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.InvalidInput, "Tên vai trò phải từ 2 đến 50 ký tự.");
        }

        if (IsReservedName(trimmedName))
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.InvalidInput, "Hãy dùng tên Instructor cho vai trò giảng viên. Course là dữ liệu học phần.");
        }

        if (await roleRepository.ExistsByNameAsync(trimmedName, cancellationToken: cancellationToken))
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.AlreadyExists, $"Vai trò '{trimmedName}' đã tồn tại.");
        }

        var role = new AppRole
        {
            Name = trimmedName,
            Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim(),
            IsSystemRole = false,
            CanViewStudents = form.CanViewStudents || form.CanManageStudents || form.CanDeleteStudents,
            CanManageStudents = form.CanManageStudents,
            CanDeleteStudents = form.CanDeleteStudents,
            CanViewCourses = form.CanViewCourses || form.CanManageCourses,
            CanManageCourses = form.CanManageCourses,
            CanViewInstructors = form.CanViewInstructors || form.CanManageInstructors,
            CanManageInstructors = form.CanManageInstructors,
            CanManageEnrollments = form.CanManageEnrollments,
            CanViewAttendance = form.CanViewAttendance || form.CanManageAttendance,
            CanManageAttendance = form.CanManageAttendance,
            CanManageUsersAndRoles = form.CanManageUsersAndRoles,
            CreatedAtUtc = DateTime.UtcNow
        };

        await roleRepository.AddAsync(role, cancellationToken);
        return new RoleCommandResult(true, Role: RoleSummary.FromEntity(role));
    }

    public async Task<RoleCommandResult> UpdateAsync(int id, RoleForm form, CancellationToken cancellationToken = default)
    {
        var existing = await roleRepository.GetByIdAsync(id, cancellationToken);
        if (existing is null)
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.NotFound, "Không tìm thấy vai trò.");
        }

        var trimmedName = form.Name.Trim();
        if (trimmedName.Length < 2 || trimmedName.Length > 50)
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.InvalidInput, "Tên vai trò phải từ 2 đến 50 ký tự.");
        }

        if (existing.IsSystemRole && !string.Equals(existing.Name, trimmedName, StringComparison.Ordinal))
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.ForbiddenOperation, "Không thể đổi tên vai trò hệ thống mặc định.");
        }

        if (IsReservedName(trimmedName) && !string.Equals(existing.Name, trimmedName, StringComparison.Ordinal))
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.InvalidInput, "Hãy dùng tên Instructor cho vai trò giảng viên. Course là dữ liệu học phần.");
        }

        if (await roleRepository.ExistsByNameAsync(trimmedName, id, cancellationToken))
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.AlreadyExists, $"Vai trò '{trimmedName}' đã tồn tại.");
        }

        var isAdminRole = existing.Name.Equals(UserRoles.Admin, StringComparison.OrdinalIgnoreCase);
        var previousName = existing.Name;

        existing.Name = trimmedName;
        existing.Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim();

        if (isAdminRole)
        {
            existing.CanViewStudents = true;
            existing.CanManageStudents = true;
            existing.CanDeleteStudents = true;
            existing.CanViewCourses = true;
            existing.CanManageCourses = true;
            existing.CanViewInstructors = true;
            existing.CanManageInstructors = true;
            existing.CanManageEnrollments = true;
            existing.CanViewAttendance = true;
            existing.CanManageAttendance = true;
            existing.CanManageUsersAndRoles = true;
        }
        else if (existing.Name.Equals(UserRoles.Student, StringComparison.OrdinalIgnoreCase))
        {
            existing.CanViewStudents = false;
            existing.CanManageStudents = false;
            existing.CanDeleteStudents = false;
            existing.CanViewCourses = form.CanViewCourses;
            existing.CanManageCourses = false;
            existing.CanViewInstructors = false;
            existing.CanManageInstructors = false;
            existing.CanManageEnrollments = false;
            existing.CanViewAttendance = form.CanViewAttendance;
            existing.CanManageAttendance = false;
            existing.CanManageUsersAndRoles = false;
        }
        else
        {
            existing.CanViewStudents = form.CanViewStudents || form.CanManageStudents || form.CanDeleteStudents;
            existing.CanManageStudents = form.CanManageStudents;
            existing.CanDeleteStudents = form.CanDeleteStudents;
            existing.CanViewCourses = form.CanViewCourses || form.CanManageCourses;
            existing.CanManageCourses = form.CanManageCourses;
            existing.CanViewInstructors = form.CanViewInstructors || form.CanManageInstructors;
            existing.CanManageInstructors = form.CanManageInstructors;
            existing.CanManageEnrollments = form.CanManageEnrollments;
            existing.CanViewAttendance = form.CanViewAttendance || form.CanManageAttendance;
            existing.CanManageAttendance = form.CanManageAttendance;
            existing.CanManageUsersAndRoles = form.CanManageUsersAndRoles;
        }

        await roleRepository.UpdateAsync(existing, previousName, cancellationToken);

        var count = await userRepository.CountByRoleAsync(existing.Name, cancellationToken);
        return new RoleCommandResult(true, Role: RoleSummary.FromEntity(existing, count));
    }

    public async Task<RoleCommandResult> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var role = await roleRepository.GetByIdAsync(id, cancellationToken);
        if (role is null)
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.NotFound, "Không tìm thấy vai trò.");
        }

        if (role.IsSystemRole)
        {
            return new RoleCommandResult(false, RoleCommandFailureReason.ForbiddenOperation, "Không thể xóa vai trò hệ thống mặc định.");
        }

        var assignedCount = await userRepository.CountByRoleAsync(role.Name, cancellationToken);
        if (assignedCount > 0)
        {
            return new RoleCommandResult(
                false,
                RoleCommandFailureReason.ForbiddenOperation,
                $"Không thể xóa vai trò '{role.Name}' vì đang có {assignedCount} tài khoản sử dụng.");
        }

        await roleRepository.DeleteAsync(role, cancellationToken);
        return new RoleCommandResult(true, Role: RoleSummary.FromEntity(role, 0));
    }

    private static bool IsReservedName(string name) =>
        name.Equals("Course", StringComparison.OrdinalIgnoreCase) || name.Equals("Teacher", StringComparison.OrdinalIgnoreCase);
}
