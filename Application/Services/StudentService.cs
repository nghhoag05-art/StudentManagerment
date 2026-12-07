using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public sealed class StudentService(IStudentRepository repository) : IStudentService
{
    public Task<IReadOnlyList<Student>> GetAllAsync(CancellationToken cancellationToken = default) =>
        repository.GetAllAsync(cancellationToken);

    public Task<Student?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        repository.GetByIdAsync(id, cancellationToken);

    public Task<Student?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        repository.GetByEmailAsync(email, cancellationToken);

    public async Task<bool> IsStudentEmailAvailableAsync(string email, int? excludedId = null, CancellationToken cancellationToken = default) =>
        !await repository.ExistsByEmailAsync(email, excludedId, cancellationToken);

    public async Task<bool> IsStudentCodeAvailableAsync(string studentCode, int? excludedId = null, CancellationToken cancellationToken = default) =>
        !await repository.ExistsByStudentCodeAsync(studentCode, excludedId, cancellationToken);

    public Task CreateAsync(Student student, CancellationToken cancellationToken = default) =>
        repository.AddAsync(student, cancellationToken);

    public async Task<bool> UpdateAsync(int id, Student student, CancellationToken cancellationToken = default)
    {
        var existing = await repository.GetByIdAsync(id, cancellationToken);
        if (existing is null)
        {
            return false;
        }

        existing.StudentCode = student.StudentCode.Trim();
        existing.FullName = student.FullName.Trim();
        existing.Email = student.Email.Trim().ToLowerInvariant();
        existing.PhoneNumber = string.IsNullOrWhiteSpace(student.PhoneNumber) ? null : student.PhoneNumber.Trim();
        existing.EnrolledOn = student.EnrolledOn;
        if (!string.IsNullOrWhiteSpace(student.Status) && Domain.Constants.StudentStatus.All.Contains(student.Status))
        {
            existing.Status = student.Status;
        }
        await repository.UpdateAsync(existing, cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var student = await repository.GetByIdAsync(id, cancellationToken);
        if (student is null)
        {
            return false;
        }

        await repository.DeleteAsync(student, cancellationToken);
        return true;
    }
}
