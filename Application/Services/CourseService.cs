using StudentManagement.Application.Repositories;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public sealed class CourseService(ICourseRepository repository) : ICourseService
{
    public Task<IReadOnlyList<Course>> GetAllAsync(CancellationToken cancellationToken = default) =>
        repository.GetAllAsync(cancellationToken);

    public async Task<IReadOnlyList<Course>> GetForStudentAsync(
        int? userId, int? courseId = null, CancellationToken cancellationToken = default) =>
        userId is int id ? await repository.GetForStudentAsync(id, courseId, cancellationToken) : [];

    public async Task<IReadOnlyList<Course>> GetForInstructorAsync(
        int? userId, int? courseId = null, CancellationToken cancellationToken = default) =>
        userId is int id ? await repository.GetForInstructorAsync(id, courseId, cancellationToken) : [];

    public Task<Course?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        repository.GetByIdAsync(id, cancellationToken);

    public Task CreateAsync(Course course, CancellationToken cancellationToken = default)
    {
        Normalize(course);
        return repository.AddAsync(course, cancellationToken);
    }

    public Task<bool> UpdateAsync(int id, Course course, CancellationToken cancellationToken = default)
    {
        Normalize(course);
        return repository.UpdateAsync(id, course, cancellationToken);
    }

    public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        repository.DeleteAsync(id, cancellationToken);

    private static void Normalize(Course course)
    {
        course.CourseCode = course.CourseCode.Trim();
        course.Name = course.Name.Trim();
        course.Description = string.IsNullOrWhiteSpace(course.Description) ? null : course.Description.Trim();
    }
}

public sealed class CourseConflictException(string message, Exception innerException) : Exception(message, innerException);
