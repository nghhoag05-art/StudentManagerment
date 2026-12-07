using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Infrastructure.Repositories;

public sealed class UserRepository(ApplicationDbContext dbContext) : IUserRepository
{
    public async Task<IReadOnlyList<UserAccount>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Users.AsNoTracking().OrderBy(user => user.Email).ToListAsync(cancellationToken);

    public Task<UserAccount?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        dbContext.Users.FirstOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<UserAccount?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        dbContext.Users.FirstOrDefaultAsync(user => user.Email.Trim().ToLower() == normalizedEmail, cancellationToken);

    public Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        dbContext.Users.AnyAsync(user => user.Email.Trim().ToLower() == normalizedEmail, cancellationToken);

    public Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken = default) =>
        dbContext.Users.CountAsync(user => user.Role == UserRoles.Admin && user.IsActive, cancellationToken);

    public async Task<Dictionary<string, int>> GetUserCountsByRoleAsync(CancellationToken cancellationToken = default)
    {
        var grouped = await dbContext.Users
            .AsNoTracking()
            .GroupBy(user => user.Role)
            .Select(group => new { Role = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        return grouped.ToDictionary(item => item.Role, item => item.Count, StringComparer.OrdinalIgnoreCase);
    }

    public Task<int> CountByRoleAsync(string roleName, CancellationToken cancellationToken = default)
    {
        var normalized = roleName.Trim().ToLowerInvariant();
        return dbContext.Users.CountAsync(user => user.Role.ToLower() == normalized, cancellationToken);
    }

    public async Task RenameRoleAsync(string oldRoleName, string newRoleName, CancellationToken cancellationToken = default)
    {
        var normalizedOld = oldRoleName.Trim().ToLowerInvariant();
        var affected = await dbContext.Users
            .Where(user => user.Role.ToLower() == normalizedOld)
            .ToListAsync(cancellationToken);

        if (affected.Count == 0)
        {
            return;
        }

        foreach (var user in affected)
        {
            user.Role = newRoleName;
            user.TokenVersion = NewTokenVersion();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> TryAddStudentAccountAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (await ExistsByEmailAsync(user.Email, cancellationToken))
        {
            return false;
        }

        await AddAsync(user, cancellationToken);
        await EnsureStudentProfileAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task UpdateStudentAccountAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await UpdateAsync(user, cancellationToken);
        await EnsureStudentProfileAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EnsureStudentProfileAsync(UserAccount user, CancellationToken cancellationToken)
    {
        var normalizedEmail = user.Email.Trim().ToLowerInvariant();
        if (user.Role == UserRoles.Instructor)
        {
            var existingInstructor = await dbContext.Instructors
                .FirstOrDefaultAsync(i => i.Email.Trim().ToLower() == normalizedEmail, cancellationToken);
            if (existingInstructor is null)
            {
                dbContext.Instructors.Add(new Instructor
                {
                    UserId = user.Id,
                    InstructorCode = $"GV{user.Id:D4}",
                    FullName = user.FullName,
                    Email = normalizedEmail,
                    Department = "Chưa phân khoa"
                });
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            else if (!existingInstructor.UserId.HasValue)
            {
                existingInstructor.UserId = user.Id;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            return;
        }
        var existingStudent = await dbContext.Students
            .FirstOrDefaultAsync(student => student.Email.Trim().ToLower() == normalizedEmail, cancellationToken);
        if (existingStudent is not null)
        {
            if (!existingStudent.UserId.HasValue)
            {
                existingStudent.UserId = user.Id;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            return;
        }

        var code = $"SV{user.Id:D4}";
        var suffix = 1;
        while (await dbContext.Students.AnyAsync(student => student.StudentCode == code, cancellationToken))
        {
            code = $"SV{user.Id:D4}{suffix++}";
        }

        dbContext.Students.Add(new Student
        {
            UserId = user.Id,
            StudentCode = code,
            FullName = user.FullName,
            Email = normalizedEmail,
            EnrolledOn = DateTime.Today
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task AddAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        user.TokenVersion = NewTokenVersion();
        dbContext.Users.Update(user);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        dbContext.Users.Remove(user);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string NewTokenVersion() => Guid.NewGuid().ToString("N");
}
