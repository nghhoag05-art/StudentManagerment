using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Infrastructure.Repositories;

public sealed class RoleRepository(ApplicationDbContext dbContext, IUserRepository userRepository) : IRoleRepository
{
    public async Task<IReadOnlyList<AppRole>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Roles.AsNoTracking()
            .OrderByDescending(role => role.IsSystemRole)
            .ThenBy(role => role.Name)
            .ToListAsync(cancellationToken);

    public Task<AppRole?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        dbContext.Roles.FirstOrDefaultAsync(role => role.Id == id, cancellationToken);

    public Task<AppRole?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        var normalized = name.Trim().ToLowerInvariant();
        return dbContext.Roles.AsNoTracking()
            .FirstOrDefaultAsync(role => role.Name.ToLower() == normalized, cancellationToken);
    }

    public Task<bool> ExistsByNameAsync(string name, int? excludedId = null, CancellationToken cancellationToken = default)
    {
        var normalized = name.Trim().ToLowerInvariant();
        return dbContext.Roles.AnyAsync(
            role => role.Name.ToLower() == normalized && (!excludedId.HasValue || role.Id != excludedId.Value),
            cancellationToken);
    }

    public async Task AddAsync(AppRole role, CancellationToken cancellationToken = default)
    {
        dbContext.Roles.Add(role);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(AppRole role, string previousName, CancellationToken cancellationToken = default)
    {
        dbContext.Roles.Update(role);
        if (string.Equals(previousName, role.Name, StringComparison.Ordinal))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await userRepository.RenameRoleAsync(previousName, role.Name, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteAsync(AppRole role, CancellationToken cancellationToken = default)
    {
        dbContext.Roles.Remove(role);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
