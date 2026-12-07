using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Repositories;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Infrastructure.Repositories;

public sealed class CourseRepository(ApplicationDbContext dbContext) : ICourseRepository
{
    private const int UniqueConstraintError = 2067;
    private const string DuplicateCourseCode = "Mã môn học đã tồn tại.";

    public async Task<IReadOnlyList<Course>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.Courses.AsNoTracking()
            .OrderBy(course => course.CourseCode).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Course>> GetForStudentAsync(
        int userId, int? courseId = null, CancellationToken cancellationToken = default)
    {
        var enrolledCourses = from enrollment in dbContext.Set<SectionEnrollment>()
                              join student in dbContext.Students on enrollment.StudentId equals student.Id
                              where student.UserId == userId
                              select enrollment.CourseId;

        return await dbContext.Courses.AsNoTracking()
            .Where(course => (!courseId.HasValue || course.Id == courseId) && enrolledCourses.Contains(course.Id))
            .OrderBy(course => course.CourseCode).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Course>> GetForInstructorAsync(
        int userId, int? courseId = null, CancellationToken cancellationToken = default)
    {
        var taughtCourses = from assignment in dbContext.Set<TeachingAssignment>()
                            join instructor in dbContext.Instructors on assignment.InstructorId equals instructor.Id
                            join section in dbContext.Set<ClassSection>() on assignment.ClassSectionId equals section.Id
                            where instructor.UserId == userId && assignment.EndedAt == null && assignment.Role == TeachingAssignmentRole.Primary
                            select section.CourseId;

        return await dbContext.Courses.AsNoTracking()
            .Where(course => (!courseId.HasValue || course.Id == courseId) && taughtCourses.Contains(course.Id))
            .OrderBy(course => course.CourseCode).ToListAsync(cancellationToken);
    }

    public Task<Course?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        dbContext.Courses.AsNoTracking().FirstOrDefaultAsync(course => course.Id == id, cancellationToken);

    public async Task AddAsync(Course course, CancellationToken cancellationToken = default)
    {
        dbContext.Courses.Add(course);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqliteException { SqliteExtendedErrorCode: UniqueConstraintError })
        {
            dbContext.Entry(course).State = EntityState.Detached;
            throw new CourseConflictException(DuplicateCourseCode, exception);
        }
    }

    public async Task<bool> UpdateAsync(int id, Course course, CancellationToken cancellationToken = default)
    {
        try
        {
            var updated = await dbContext.Courses.Where(existing => existing.Id == id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(existing => existing.CourseCode, course.CourseCode)
                    .SetProperty(existing => existing.Name, course.Name)
                    .SetProperty(existing => existing.Credits, course.Credits)
                    .SetProperty(existing => existing.Description, course.Description), cancellationToken);
            return updated > 0;
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode == UniqueConstraintError)
        {
            throw new CourseConflictException(DuplicateCourseCode, exception);
        }
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        try
        {
            var deleted = await SqliteWriteTransaction.ExecuteAsync(dbContext,
                token => dbContext.Courses.Where(course => course.Id == id).ExecuteDeleteAsync(token),
                cancellationToken);
            return deleted > 0;
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode is 787 or 1811)
        {
            throw new CourseConflictException("Môn học đang được sử dụng trong dữ liệu học vụ.", exception);
        }
        catch (SqliteWriteConflictException exception)
        {
            throw new CourseConflictException(exception.Message, exception);
        }
    }
}
