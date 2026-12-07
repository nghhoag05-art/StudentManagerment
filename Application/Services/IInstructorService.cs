using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public interface IInstructorService
{
    Task<IReadOnlyList<Instructor>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Instructor?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Instructor?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<bool> IsEmailAvailableAsync(string email, int? excludedId = null, CancellationToken cancellationToken = default);
    Task CreateAsync(Instructor instructor, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(int id, Instructor instructor, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);
}