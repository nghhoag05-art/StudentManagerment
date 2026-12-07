using StudentManagement.Application.Models;

namespace StudentManagement.Application.Services;

public interface IAuthService
{
    Task<RegisterResult> RegisterStudentAsync(
        string email,
        string fullName,
        string password,
        string? requestedRole = null,
        CancellationToken cancellationToken = default);

    Task<LoginResult> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default);

    Task<UserSummary?> GetProfileAsync(int userId, CancellationToken cancellationToken = default);

}
