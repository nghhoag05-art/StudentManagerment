using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Repositories;

public interface IUserRepository
{
    Task<IReadOnlyList<UserAccount>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<UserAccount?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<UserAccount?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken = default);
    Task<Dictionary<string, int>> GetUserCountsByRoleAsync(CancellationToken cancellationToken = default);
    Task<int> CountByRoleAsync(string roleName, CancellationToken cancellationToken = default);
    Task RenameRoleAsync(string oldRoleName, string newRoleName, CancellationToken cancellationToken = default);
    Task<bool> TryAddStudentAccountAsync(UserAccount user, CancellationToken cancellationToken = default);
    Task UpdateStudentAccountAsync(UserAccount user, CancellationToken cancellationToken = default);
    Task AddAsync(UserAccount user, CancellationToken cancellationToken = default);
    Task UpdateAsync(UserAccount user, CancellationToken cancellationToken = default);
    Task DeleteAsync(UserAccount user, CancellationToken cancellationToken = default);
}
