using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Application.Services;

public sealed class AcademicProfileQueries(ApplicationDbContext db)
{
    private IQueryable<TeachingAssignment> CurrentAssignments => db.Set<TeachingAssignment>().AsNoTracking()
        .Where(a => a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary);

    public Task<Student?> GetStudentAsync(int userId, CancellationToken cancellationToken) =>
        db.Students.AsNoTracking().SingleOrDefaultAsync(student => student.UserId == userId, cancellationToken);

    public Task<Instructor?> GetInstructorAsync(int userId, CancellationToken cancellationToken) =>
        db.Instructors.AsNoTracking().SingleOrDefaultAsync(instructor => instructor.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<EnrollmentSummary>> GetEnrollmentsAsync(
        int studentId, CancellationToken cancellationToken)
    {
        var query =
            from enrollment in db.Set<SectionEnrollment>().AsNoTracking()
            join student in db.Students on enrollment.StudentId equals student.Id
            join course in db.Courses on enrollment.CourseId equals course.Id
            where enrollment.StudentId == studentId
            orderby enrollment.Created descending, enrollment.Id
            let instructor = (from assignment in CurrentAssignments
                              join teacher in db.Instructors on assignment.InstructorId equals teacher.Id
                              where assignment.ClassSectionId == enrollment.ClassSectionId
                              select teacher.FullName).FirstOrDefault()
            select new EnrollmentSummary(enrollment.Id, student.Id, student.StudentCode, student.FullName,
                student.Email, course.Id, course.CourseCode, course.Name, course.Credits, instructor,
                enrollment.Notes, enrollment.Created);
        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Course>> GetAssignedCoursesAsync(int instructorId, CancellationToken cancellationToken)
    {
        var assignments = CurrentAssignments.Where(a => a.InstructorId == instructorId);
        var sections = db.Set<ClassSection>().Where(section => assignments.Any(a => a.ClassSectionId == section.Id));
        return await db.Courses.AsNoTracking().Where(course => sections.Any(section => section.CourseId == course.Id))
            .OrderBy(course => course.CourseCode).ToListAsync(cancellationToken);
    }

    public Task<int> CountActiveEnrollmentsAsync(CancellationToken cancellationToken) =>
        db.Set<SectionEnrollment>().CountAsync(enrollment => enrollment.Status == SectionEnrollmentStatus.Active, cancellationToken);

    public Task<int> CountSessionsAsync(CancellationToken cancellationToken) =>
        db.Set<ClassSession>().CountAsync(session => session.Status == ClassSessionStatus.Scheduled, cancellationToken);
}
