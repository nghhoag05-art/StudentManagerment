using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Controllers;

[ProtectedRoute]
[Authorize(Policy = AppPolicies.ViewCourses)]
public sealed class CoursesController(
    ICourseService courseService,
    ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(string? q = null, int? faculty = null, CancellationToken cancellationToken = default)
    {
        var list = await LoadCoursesWithHierarchyAsync(q, faculty, cancellationToken);
        return View(list);
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View("Index", await LoadCoursesWithHierarchyAsync(null, null, cancellationToken));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Create(
        [Bind("CourseCode,Name,Credits,Description")] Course course,
        int? facultyId = null,
        int semesterNo = 1,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            return View("Index", await LoadCoursesWithHierarchyAsync(null, null, cancellationToken));
        }

        try
        {
            await courseService.CreateAsync(course, cancellationToken);
            if (facultyId.HasValue && facultyId.Value > 0 && await db.Set<StudyProgram>().AnyAsync(p => p.Id == facultyId.Value, cancellationToken))
            {
                var created = await db.Courses.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.CourseCode == course.CourseCode.Trim(), cancellationToken);
                if (created is not null)
                {
                    db.Add(new ProgramCourse
                    {
                        StudyProgramId = facultyId.Value,
                        CourseId = created.Id,
                        SemesterNo = Math.Clamp(semesterNo, 1, 12)
                    });
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
        }
        catch (CourseConflictException exception)
        {
            ModelState.AddModelError(nameof(Course.CourseCode), exception.Message);
            Response.StatusCode = StatusCodes.Status409Conflict;
            return View("Index", await LoadCoursesWithHierarchyAsync(null, null, cancellationToken));
        }

        TempData["Notice"] = $"Đã thêm môn học {course.CourseCode}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var course = await courseService.GetByIdAsync(id, cancellationToken);
        if (course is null)
        {
            return NotFound();
        }

        await PopulateEditFacultiesAsync(id, cancellationToken);
        return View(course);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Edit(
        int id,
        [Bind("CourseCode,Name,Credits,Description")] Course course,
        int? facultyId = null,
        int semesterNo = 1,
        CancellationToken cancellationToken = default)
    {
        course.Id = id;
        if (!ModelState.IsValid)
        {
            await PopulateEditFacultiesAsync(id, cancellationToken);
            return View(course);
        }

        try
        {
            if (!await courseService.UpdateAsync(id, course, cancellationToken))
            {
                return NotFound();
            }

            var existingLinks = await db.Set<ProgramCourse>().Where(pc => pc.CourseId == id).ToListAsync(cancellationToken);
            if (facultyId.HasValue && facultyId.Value > 0 && await db.Set<StudyProgram>().AnyAsync(p => p.Id == facultyId.Value, cancellationToken))
            {
                var same = existingLinks.FirstOrDefault(pc => pc.StudyProgramId == facultyId.Value);
                if (same is not null)
                {
                    same.SemesterNo = Math.Clamp(semesterNo, 1, 12);
                }
                else
                {
                    db.RemoveRange(existingLinks);
                    db.Add(new ProgramCourse
                    {
                        StudyProgramId = facultyId.Value,
                        CourseId = id,
                        SemesterNo = Math.Clamp(semesterNo, 1, 12)
                    });
                }
                await db.SaveChangesAsync(cancellationToken);
            }
            else if (existingLinks.Count > 0)
            {
                db.RemoveRange(existingLinks);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (CourseConflictException exception)
        {
            ModelState.AddModelError(nameof(Course.CourseCode), exception.Message);
            Response.StatusCode = StatusCodes.Status409Conflict;
            await PopulateEditFacultiesAsync(id, cancellationToken);
            return View(course);
        }

        TempData["Notice"] = "Đã cập nhật môn học.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageCourses)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        try
        {
            var hasClasses = await db.Set<ClassSection>().AnyAsync(s => s.CourseId == id, cancellationToken);
            if (hasClasses)
            {
                TempData["Error"] = "Không thể xóa môn học vì đang có lớp mở cho môn này. Hãy xóa các lớp trống trước.";
                return RedirectToAction(nameof(Index));
            }

            var links = await db.Set<ProgramCourse>().Where(pc => pc.CourseId == id).ToListAsync(cancellationToken);
            if (links.Count > 0)
            {
                db.RemoveRange(links);
                await db.SaveChangesAsync(cancellationToken);
            }

            if (!await courseService.DeleteAsync(id, cancellationToken))
            {
                return NotFound();
            }
        }
        catch (CourseConflictException exception)
        {
            TempData["Error"] = exception.Message;
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "Không thể xóa môn học vì đang được tham chiếu trong dữ liệu đào tạo.";
            return RedirectToAction(nameof(Index));
        }

        TempData["Notice"] = "Đã xóa môn học.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IReadOnlyList<Course>> LoadCoursesWithHierarchyAsync(
        string? q,
        int? faculty,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        IReadOnlyList<Course> courses;
        if (User.HasRole(UserRoles.Student))
        {
            courses = await courseService.GetForStudentAsync(userId, cancellationToken: cancellationToken);
        }
        else if (User.HasRole(UserRoles.Instructor))
        {
            courses = await courseService.GetForInstructorAsync(userId, cancellationToken: cancellationToken);
        }
        else
        {
            courses = await courseService.GetAllAsync(cancellationToken);
        }

        var isAdmin = User.IsInRole(UserRoles.Admin);
        var isInstructor = !isAdmin && User.IsInRole(UserRoles.Instructor);
        var faculties = await db.Set<StudyProgram>().AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var facultyMap = faculties.ToDictionary(p => p.Id, p => p.Name);
        var programCourses = await db.Set<ProgramCourse>().AsNoTracking().ToListAsync(cancellationToken);
        var sections = await db.Set<ClassSection>().AsNoTracking().OrderBy(s => s.SectionCode).ToListAsync(cancellationToken);
        var assignments = await db.Set<TeachingAssignment>().AsNoTracking()
            .Where(a => a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary)
            .ToListAsync(cancellationToken);
        var enrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.Status == SectionEnrollmentStatus.Active)
            .ToListAsync(cancellationToken);
        var instructors = await db.Instructors.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.FullName, cancellationToken);

        if (isInstructor && userId.HasValue)
        {
            var myInstId = await db.Instructors.AsNoTracking()
                .Where(i => i.UserId == userId.Value)
                .Select(i => (int?)i.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (myInstId.HasValue)
            {
                var subSecIds = await db.Set<ClassSession>().AsNoTracking()
                    .Where(s => s.SubstituteInstructorId == myInstId.Value)
                    .Select(s => s.SectionId)
                    .Distinct()
                    .ToListAsync(cancellationToken);
                var mySecIds = assignments
                    .Where(a => a.InstructorId == myInstId.Value)
                    .Select(a => a.ClassSectionId)
                    .Concat(subSecIds)
                    .ToHashSet();
                sections = sections.Where(s => mySecIds.Contains(s.Id)).ToList();
                assignments = assignments.Where(a => mySecIds.Contains(a.ClassSectionId)).ToList();
                enrollments = enrollments.Where(e => mySecIds.Contains(e.ClassSectionId)).ToList();

                var myCourseIds = courses.Select(c => c.Id).ToHashSet();
                var myFacIds = programCourses
                    .Where(pc => myCourseIds.Contains(pc.CourseId))
                    .Select(pc => pc.StudyProgramId)
                    .ToHashSet();
                faculties = faculties.Where(f => myFacIds.Contains(f.Id)).ToList();
            }
            else
            {
                sections = [];
                assignments = [];
                enrollments = [];
                faculties = [];
            }
        }

        var meta = new Dictionary<int, CourseHierarchyMeta>();
        foreach (var c in courses)
        {
            var pc = programCourses.FirstOrDefault(x => x.CourseId == c.Id);
            var facId = pc?.StudyProgramId;
            var facName = facId.HasValue && facultyMap.TryGetValue(facId.Value, out var name) ? name : "Chưa phân khoa";
            var cSections = sections.Where(s => s.CourseId == c.Id).ToList();
            var secIds = cSections.Select(s => s.Id).ToHashSet();
            var studentCount = enrollments.Where(e => secIds.Contains(e.ClassSectionId)).Select(e => e.StudentId).Distinct().Count();
            var teacherNames = assignments
                .Where(a => secIds.Contains(a.ClassSectionId))
                .Select(a => instructors.TryGetValue(a.InstructorId, out var tn) ? tn : null)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .Select(n => n!)
                .ToList();

            meta[c.Id] = new CourseHierarchyMeta(
                facId,
                facName,
                pc?.SemesterNo ?? 1,
                cSections.Count,
                studentCount,
                cSections.Select(s => s.SectionCode).ToList(),
                teacherNames);
        }

        ViewBag.Faculties = faculties;
        ViewBag.CourseMeta = meta;
        ViewBag.Query = q ?? string.Empty;
        ViewBag.FacultyFilter = faculty;
        ViewBag.TotalCount = courses.Count;
        ViewBag.TotalCredits = courses.Sum(c => c.Credits);
        ViewBag.TotalClassesCount = meta.Values.Sum(m => m.ClassCount);

        IEnumerable<Course> filtered = courses;
        if (faculty.HasValue)
        {
            filtered = filtered.Where(c => meta.TryGetValue(c.Id, out var m) && m.FacultyId == faculty.Value);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var keyword = q.Trim();
            filtered = filtered.Where(c =>
                c.CourseCode.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || c.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(c.Description) && c.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                || (meta.TryGetValue(c.Id, out var m) && m.FacultyName.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        return filtered.ToList();
    }

    private async Task PopulateEditFacultiesAsync(int courseId, CancellationToken cancellationToken)
    {
        var faculties = await db.Set<StudyProgram>().AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var link = await db.Set<ProgramCourse>().AsNoTracking().FirstOrDefaultAsync(pc => pc.CourseId == courseId, cancellationToken);
        ViewBag.Faculties = faculties;
        ViewBag.CurrentFacultyId = link?.StudyProgramId;
        ViewBag.CurrentSemesterNo = link?.SemesterNo ?? 1;
    }
}
