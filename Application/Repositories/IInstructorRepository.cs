using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Repositories;

public interface IInstructorRepository
{
    Task<IReadOnlyList<Instructor>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Instructor?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Instructor?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<bool> ExistsByEmailAsync(string email, int? excludedId = null, CancellationToken cancellationToken = default);
    Task AddAsync(Instructor instructor, CancellationToken cancellationToken = default);
    Task UpdateAsync(Instructor instructor, CancellationToken cancellationToken = default);
    Task DeleteAsync(Instructor instructor, CancellationToken cancellationToken = default);
}