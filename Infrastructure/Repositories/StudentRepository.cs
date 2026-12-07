using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Infrastructure.Repositories;

public sealed class StudentRepository(ApplicationDbContext dbContext) : IStudentRepository
{
    public async Task<IReadOnlyList<Student>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Students.AsNoTracking().OrderBy(student => student.FullName).ToListAsync(cancellationToken);

    public Task<Student?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        dbContext.Students.AsNoTracking().FirstOrDefaultAsync(student => student.Id == id, cancellationToken);

    public async Task<Student?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var matches = await dbContext.Students.AsNoTracking()
            .Where(student => student.Email.Trim().ToLower() == normalized)
            .OrderBy(student => student.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        return matches.Count == 1 ? matches[0] : null;
    }

    public Task<bool> ExistsByEmailAsync(string email, int? excludedId = null, CancellationToken cancellationToken = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return dbContext.Students.AnyAsync(student => student.Email.Trim().ToLower() == normalized &&
            (!excludedId.HasValue || student.Id != excludedId.Value), cancellationToken);
    }

    public Task<bool> ExistsByStudentCodeAsync(string studentCode, int? excludedId = null, CancellationToken cancellationToken = default) =>
        dbContext.Students.AnyAsync(student => student.StudentCode == studentCode && (!excludedId.HasValue || student.Id != excludedId.Value), cancellationToken);

    public async Task AddAsync(Student student, CancellationToken cancellationToken = default)
    {
        dbContext.Students.Add(student);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Student student, CancellationToken cancellationToken = default)
    {
        dbContext.Students.Update(student);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Student student, CancellationToken cancellationToken = default)
    {
        dbContext.Students.Remove(student);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
