using StudentManagement.Application.Models;

namespace StudentManagement.Application.Services;

public interface IUserService
{
    Task<IReadOnlyList<UserSummary>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<UserSummary?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<UserCommandResult> CreateAsync(string email, string fullName, string password, string role, CancellationToken cancellationToken = default);
    Task<UserCommandResult> UpdateRoleAsync(int targetUserId, string role, int actingAdminId, CancellationToken cancellationToken = default);
    Task<UserCommandResult> SetActiveStatusAsync(int targetUserId, bool isActive, int actingAdminId, CancellationToken cancellationToken = default);
    Task<UserCommandResult> DeleteAsync(int targetUserId, int actingAdminId, CancellationToken cancellationToken = default);
}
