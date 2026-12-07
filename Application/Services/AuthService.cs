using StudentManagement.Application.Models;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public sealed class AuthService(
    IUserRepository userRepository,
    IPasswordHasher passwordHasher,
    IJwtTokenService jwtTokenService) : IAuthService
{
    public async Task<RegisterResult> RegisterStudentAsync(
        string email,
        string fullName,
        string password,
        string? requestedRole = null,
        CancellationToken cancellationToken = default)
    {
        if (requestedRole is not null &&
            !string.Equals(requestedRole.Trim(), UserRoles.Student, StringComparison.OrdinalIgnoreCase))
        {
            return new RegisterResult(false, AuthFailureReason.RoleNotAllowed, "Chỉ tài khoản sinh viên được tự đăng ký.");
        }

        var normalizedEmail = NormalizeEmail(email);
        var trimmedName = fullName.Trim();
        if (normalizedEmail.Length is < 1 or > 160 || trimmedName.Length is < 2 or > 120 || password.Length is < 6 or > 128)
        {
            return new RegisterResult(
                false,
                AuthFailureReason.InvalidInput,
                "Thông tin đăng ký không hợp lệ (mật khẩu tối thiểu 6 ký tự).");
        }

        var user = new UserAccount
        {
            Email = normalizedEmail,
            FullName = trimmedName,
            PasswordHash = passwordHasher.Hash(password),
            Role = UserRoles.Student,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

        if (!await userRepository.TryAddStudentAccountAsync(user, cancellationToken))
        {
            return new RegisterResult(false, AuthFailureReason.EmailAlreadyExists, "Email đã được sử dụng.");
        }

        return new RegisterResult(true, User: UserSummary.FromEntity(user));
    }

    public async Task<LoginResult> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = NormalizeEmail(email);
        if (string.IsNullOrWhiteSpace(normalizedEmail) || string.IsNullOrEmpty(password))
        {
            return new LoginResult(false, AuthFailureReason.InvalidCredentials, "Email hoặc mật khẩu không chính xác.");
        }

        var user = await userRepository.GetByEmailAsync(normalizedEmail, cancellationToken);
        if (user is null || !passwordHasher.Verify(password, user.PasswordHash))
        {
            return new LoginResult(false, AuthFailureReason.InvalidCredentials, "Email hoặc mật khẩu không chính xác.");
        }

        if (!user.IsActive)
        {
            return new LoginResult(false, AuthFailureReason.AccountDisabled, "Tài khoản đã bị vô hiệu hóa.");
        }

        var tokenResponse = BuildTokenResponse(user);
        return new LoginResult(true, Account: user, TokenResponse: tokenResponse);
    }

    public async Task<UserSummary?> GetProfileAsync(int userId, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken);
        return user is null ? null : UserSummary.FromEntity(user);
    }

    private AuthTokenResult BuildTokenResponse(UserAccount user)
    {
        var (token, expiresAt) = jwtTokenService.Create(user);
        return new AuthTokenResult(token, "Bearer", expiresAt, UserSummary.FromEntity(user));
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
