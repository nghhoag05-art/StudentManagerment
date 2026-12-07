using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Repositories;

public interface IRoleRepository
{
    Task<IReadOnlyList<AppRole>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<AppRole?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<AppRole?> GetByNameAsync(string name, CancellationToken cancellationToken = default);
    Task<bool> ExistsByNameAsync(string name, int? excludedId = null, CancellationToken cancellationToken = default);
    Task AddAsync(AppRole role, CancellationToken cancellationToken = default);
    Task UpdateAsync(AppRole role, string previousName, CancellationToken cancellationToken = default);
    Task DeleteAsync(AppRole role, CancellationToken cancellationToken = default);
}
