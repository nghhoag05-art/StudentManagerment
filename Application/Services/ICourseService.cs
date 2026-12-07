using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public interface ICourseService
{
    Task<IReadOnlyList<Course>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Course>> GetForStudentAsync(int? userId, int? courseId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Course>> GetForInstructorAsync(int? userId, int? courseId = null, CancellationToken cancellationToken = default);
    Task<Course?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task CreateAsync(Course course, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(int id, Course course, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
