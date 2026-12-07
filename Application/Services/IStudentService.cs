using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public interface IStudentService
{
    Task<IReadOnlyList<Student>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Student?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Student?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<bool> IsStudentEmailAvailableAsync(string email, int? excludedId = null, CancellationToken cancellationToken = default);
    Task<bool> IsStudentCodeAvailableAsync(string studentCode, int? excludedId = null, CancellationToken cancellationToken = default);
    Task CreateAsync(Student student, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(int id, Student student, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
