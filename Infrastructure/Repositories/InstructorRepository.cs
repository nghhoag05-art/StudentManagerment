using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Infrastructure.Repositories;

public sealed class InstructorRepository(ApplicationDbContext dbContext) : IInstructorRepository
{
    public async Task<IReadOnlyList<Instructor>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Instructors.AsNoTracking().OrderBy(instructor => instructor.FullName).ToListAsync(cancellationToken);

    public Task<Instructor?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        dbContext.Instructors.AsNoTracking().FirstOrDefaultAsync(instructor => instructor.Id == id, cancellationToken);

    public Task<Instructor?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return dbContext.Instructors.AsNoTracking().FirstOrDefaultAsync(instructor => instructor.Email.ToLower() == normalized, cancellationToken);
    }

    public Task<bool> ExistsByEmailAsync(string email, int? excludedId = null, CancellationToken cancellationToken = default) =>
        dbContext.Instructors.AnyAsync(instructor => instructor.Email == email && (!excludedId.HasValue || instructor.Id != excludedId.Value), cancellationToken);

    public async Task AddAsync(Instructor instructor, CancellationToken cancellationToken = default)
    {
        dbContext.Instructors.Add(instructor);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Instructor instructor, CancellationToken cancellationToken = default)
    {
        dbContext.Instructors.Update(instructor);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Instructor instructor, CancellationToken cancellationToken = default)
    {
        dbContext.Instructors.Remove(instructor);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}