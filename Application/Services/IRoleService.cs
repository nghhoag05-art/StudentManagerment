using StudentManagement.Application.Models;

namespace StudentManagement.Application.Services;

public interface IRoleService
{
    Task<IReadOnlyList<RoleSummary>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<RoleSummary?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<RoleSummary?> GetByNameAsync(string name, CancellationToken cancellationToken = default);
    Task<RoleCommandResult> CreateAsync(RoleForm form, CancellationToken cancellationToken = default);
    Task<RoleCommandResult> UpdateAsync(int id, RoleForm form, CancellationToken cancellationToken = default);
    Task<RoleCommandResult> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
