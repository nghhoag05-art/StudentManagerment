using StudentManagement.Application.Models;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public sealed class UserService(
    IUserRepository userRepository,
    IRoleRepository roleRepository,
    IPasswordHasher passwordHasher) : IUserService
{
    public async Task<IReadOnlyList<UserSummary>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var users = await userRepository.GetAllAsync(cancellationToken);
        return users.Select(UserSummary.FromEntity).ToList();
    }

    public async Task<UserSummary?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(id, cancellationToken);
        return user is null ? null : UserSummary.FromEntity(user);
    }

    public async Task<UserCommandResult> CreateAsync(
        string email,
        string fullName,
        string password,
        string role,
        CancellationToken cancellationToken = default)
    {
        var existingRole = string.IsNullOrWhiteSpace(role)
            ? null
            : await roleRepository.GetByNameAsync(role.Trim(), cancellationToken);
        if (existingRole is null)
        {
            return new UserCommandResult(false, UserCommandFailureReason.InvalidInput, $"Vai trò '{role}' không tồn tại trong hệ thống. Hãy tạo vai trò trước.");
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var trimmedName = fullName.Trim();
        if (string.IsNullOrWhiteSpace(normalizedEmail) || string.IsNullOrWhiteSpace(trimmedName) || password.Length < 6)
        {
            return new UserCommandResult(false, UserCommandFailureReason.InvalidInput, "Thông tin tài khoản không hợp lệ (mật khẩu tối thiểu 6 ký tự).");
        }

        var isStudent = existingRole.Name is UserRoles.Student or UserRoles.Instructor;
        if (isStudent && normalizedEmail.Length > 160)
        {
            return new UserCommandResult(false, UserCommandFailureReason.InvalidInput, "Email sinh viên tối đa 160 ký tự.");
        }

        if (await userRepository.ExistsByEmailAsync(normalizedEmail, cancellationToken))
        {
            return new UserCommandResult(false, UserCommandFailureReason.EmailAlreadyExists, "Email đã được sử dụng.");
        }

        var linkedGmail = GmailAddressValidator.TryValidate(normalizedEmail, out var validGmail)
            ? validGmail.NormalizedGmail
            : null;

        var user = new UserAccount
        {
            Email = normalizedEmail,
            FullName = trimmedName,
            PasswordHash = passwordHasher.Hash(password),
            Role = existingRole.Name,
            IsActive = true,
            MustChangePassword = true,
            LinkedGmail = linkedGmail,
            CreatedAtUtc = DateTime.UtcNow
        };

        if (isStudent)
        {
            if (!await userRepository.TryAddStudentAccountAsync(user, cancellationToken))
            {
                return new UserCommandResult(false, UserCommandFailureReason.EmailAlreadyExists, "Email đã được sử dụng.");
            }
        }
        else
        {
            await userRepository.AddAsync(user, cancellationToken);
        }
        return new UserCommandResult(true, User: UserSummary.FromEntity(user));
    }

    public async Task<UserCommandResult> UpdateRoleAsync(
        int targetUserId,
        string role,
        int actingAdminId,
        CancellationToken cancellationToken = default)
    {
        var existingRole = string.IsNullOrWhiteSpace(role)
            ? null
            : await roleRepository.GetByNameAsync(role.Trim(), cancellationToken);
        if (existingRole is null)
        {
            return new UserCommandResult(false, UserCommandFailureReason.InvalidInput, $"Vai trò '{role}' không tồn tại trong hệ thống.");
        }

        var user = await userRepository.GetByIdAsync(targetUserId, cancellationToken);
        if (user is null)
        {
            return new UserCommandResult(false, UserCommandFailureReason.NotFound, "Không tìm thấy người dùng.");
        }

        if (user.Id == actingAdminId && !existingRole.Name.Equals(UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return new UserCommandResult(false, UserCommandFailureReason.ForbiddenOperation, "Không thể tự hạ quyền tài khoản đang đăng nhập.");
        }

        if (user.Role.Equals(UserRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
            user.IsActive &&
            !existingRole.Name.Equals(UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            var activeAdmins = await userRepository.CountActiveAdminsAsync(cancellationToken);
            if (activeAdmins <= 1)
            {
                return new UserCommandResult(false, UserCommandFailureReason.ForbiddenOperation, "Hệ thống phải giữ lại ít nhất một tài khoản Admin đang hoạt động.");
            }
        }

        if (existingRole.Name is UserRoles.Student or UserRoles.Instructor)
        {
            if (user.Email.Length > 160)
            {
                return new UserCommandResult(false, UserCommandFailureReason.InvalidInput, "Email sinh viên tối đa 160 ký tự.");
            }

            user.Role = existingRole.Name;
            await userRepository.UpdateStudentAccountAsync(user, cancellationToken);
        }
        else if (!string.Equals(user.Role, existingRole.Name, StringComparison.Ordinal))
        {
            user.Role = existingRole.Name;
            await userRepository.UpdateAsync(user, cancellationToken);
        }
        return new UserCommandResult(true, User: UserSummary.FromEntity(user));
    }

    public async Task<UserCommandResult> SetActiveStatusAsync(
        int targetUserId,
        bool isActive,
        int actingAdminId,
        CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(targetUserId, cancellationToken);
        if (user is null)
        {
            return new UserCommandResult(false, UserCommandFailureReason.NotFound, "Không tìm thấy người dùng.");
        }

        if (user.Id == actingAdminId && !isActive)
        {
            return new UserCommandResult(false, UserCommandFailureReason.ForbiddenOperation, "Không thể tự khóa tài khoản đang đăng nhập.");
        }

        if (user.Role.Equals(UserRoles.Admin, StringComparison.OrdinalIgnoreCase) && user.IsActive && !isActive)
        {
            var activeAdmins = await userRepository.CountActiveAdminsAsync(cancellationToken);
            if (activeAdmins <= 1)
            {
                return new UserCommandResult(false, UserCommandFailureReason.ForbiddenOperation, "Không thể khóa tài khoản Admin hoạt động cuối cùng.");
            }
        }

        user.IsActive = isActive;
        await userRepository.UpdateAsync(user, cancellationToken);
        return new UserCommandResult(true, User: UserSummary.FromEntity(user));
    }

    public async Task<UserCommandResult> DeleteAsync(
        int targetUserId,
        int actingAdminId,
        CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(targetUserId, cancellationToken);
        if (user is null)
        {
            return new UserCommandResult(false, UserCommandFailureReason.NotFound, "Không tìm thấy người dùng.");
        }

        if (user.Id == actingAdminId)
        {
            return new UserCommandResult(false, UserCommandFailureReason.ForbiddenOperation, "Không thể tự xóa tài khoản đang đăng nhập.");
        }

        if (user.Role.Equals(UserRoles.Admin, StringComparison.OrdinalIgnoreCase) && user.IsActive)
        {
            var activeAdmins = await userRepository.CountActiveAdminsAsync(cancellationToken);
            if (activeAdmins <= 1)
            {
                return new UserCommandResult(false, UserCommandFailureReason.ForbiddenOperation, "Không thể xóa tài khoản Admin hoạt động cuối cùng.");
            }
        }

        await userRepository.DeleteAsync(user, cancellationToken);
        return new UserCommandResult(true, User: UserSummary.FromEntity(user));
    }
}
