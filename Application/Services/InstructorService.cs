using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public sealed class InstructorService(IInstructorRepository repository) : IInstructorService
{
    public Task<IReadOnlyList<Instructor>> GetAllAsync(CancellationToken cancellationToken = default) =>
        repository.GetAllAsync(cancellationToken);

    public Task<Instructor?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        repository.GetByIdAsync(id, cancellationToken);

    public Task<Instructor?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        repository.GetByEmailAsync(email, cancellationToken);

    public async Task<bool> IsEmailAvailableAsync(string email, int? excludedId = null, CancellationToken cancellationToken = default) =>
        !await repository.ExistsByEmailAsync(email, excludedId, cancellationToken);

    public Task CreateAsync(Instructor instructor, CancellationToken cancellationToken = default) =>
        repository.AddAsync(instructor, cancellationToken);

    public async Task<bool> UpdateAsync(int id, Instructor instructor, CancellationToken cancellationToken = default)
    {
        var existing = await repository.GetByIdAsync(id, cancellationToken);
        if (existing is null)
        {
            return false;
        }

        existing.FullName = instructor.FullName.Trim();
        existing.Email = instructor.Email.Trim().ToLowerInvariant();
        existing.Department = instructor.Department.Trim();
        existing.InstructorCode = string.IsNullOrWhiteSpace(instructor.InstructorCode)
            ? null
            : instructor.InstructorCode.Trim().ToUpperInvariant();
        await repository.UpdateAsync(existing, cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var instructor = await repository.GetByIdAsync(id, cancellationToken);
        if (instructor is null)
        {
            return false;
        }

        await repository.DeleteAsync(instructor, cancellationToken);
        return true;
    }
}