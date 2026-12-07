using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Controllers;

[ProtectedRoute]
[Authorize(Roles = UserRoles.Admin + "," + UserRoles.Instructor)]
public sealed class FacultiesController(ApplicationDbContext db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? q = null, CancellationToken cancellationToken = default)
    {
        var model = await BuildIndexAsync(q, cancellationToken);
        return View(model);
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult Create() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Create(string name, CancellationToken cancellationToken)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length is < 2 or > 120)
        {
            TempData["Error"] = "Tên khoa / ngành cần từ 2 đến 120 ký tự.";
            return RedirectToAction(nameof(Index));
        }

        var exists = await db.Set<StudyProgram>().AsNoTracking()
            .AnyAsync(p => p.Name.ToLower() == trimmed.ToLower(), cancellationToken);
        if (exists)
        {
            TempData["Error"] = $"Khoa / ngành '{trimmed}' đã tồn tại.";
            return RedirectToAction(nameof(Index));
        }

        db.Add(new StudyProgram { Name = trimmed });
        await db.SaveChangesAsync(cancellationToken);
        TempData["Notice"] = $"Đã thêm khoa / ngành '{trimmed}'.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var program = await db.Set<StudyProgram>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        return program is null ? NotFound() : View(program);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Edit(int id, string name, bool syncInstructorDepartments = true, CancellationToken cancellationToken = default)
    {
        var program = await db.Set<StudyProgram>().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (program is null)
        {
            return NotFound();
        }

        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length is < 2 or > 120)
        {
            ModelState.AddModelError(nameof(StudyProgram.Name), "Tên khoa / ngành cần từ 2 đến 120 ký tự.");
            return View(program);
        }

        var duplicate = await db.Set<StudyProgram>().AsNoTracking()
            .AnyAsync(p => p.Id != id && p.Name.ToLower() == trimmed.ToLower(), cancellationToken);
        if (duplicate)
        {
            ModelState.AddModelError(nameof(StudyProgram.Name), $"Tên khoa / ngành '{trimmed}' đã tồn tại.");
            return View(program);
        }

        var oldName = program.Name;
        program.Name = trimmed;
        if (syncInstructorDepartments && !string.Equals(oldName, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            var matchedInstructors = await db.Instructors
                .Where(i => i.Department.ToLower() == oldName.ToLower())
                .ToListAsync(cancellationToken);
            foreach (var instructor in matchedInstructors)
            {
                instructor.Department = trimmed;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        TempData["Notice"] = $"Đã cập nhật khoa / ngành thành '{trimmed}'.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult AssignCourse() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> AssignCourse(int facultyId, int courseId, int semesterNo = 1, CancellationToken cancellationToken = default)
    {
        if (semesterNo < 1 || semesterNo > 12)
        {
            semesterNo = 1;
        }

        var programExists = await db.Set<StudyProgram>().AnyAsync(p => p.Id == facultyId, cancellationToken);
        var courseExists = await db.Courses.AnyAsync(c => c.Id == courseId, cancellationToken);
        if (!programExists || !courseExists)
        {
            TempData["Error"] = "Khoa / ngành hoặc môn học không tồn tại.";
            return RedirectToAction(nameof(Index));
        }

        var existingLinks = await db.Set<ProgramCourse>()
            .Where(pc => pc.CourseId == courseId)
            .ToListAsync(cancellationToken);

        var same = existingLinks.FirstOrDefault(pc => pc.StudyProgramId == facultyId);
        if (same is not null)
        {
            same.SemesterNo = semesterNo;
        }
        else
        {
            db.RemoveRange(existingLinks);
            db.Add(new ProgramCourse
            {
                StudyProgramId = facultyId,
                CourseId = courseId,
                SemesterNo = semesterNo
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        TempData["Notice"] = "Đã gắn môn học vào khoa / ngành.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult RemoveCourse() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> RemoveCourse(int facultyId, int courseId, CancellationToken cancellationToken)
    {
        var link = await db.Set<ProgramCourse>()
            .FirstOrDefaultAsync(pc => pc.StudyProgramId == facultyId && pc.CourseId == courseId, cancellationToken);
        if (link is not null)
        {
            db.Remove(link);
            await db.SaveChangesAsync(cancellationToken);
            TempData["Notice"] = "Đã gỡ môn học khỏi khoa / ngành.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult Delete() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var program = await db.Set<StudyProgram>().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (program is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var hasCourses = await db.Set<ProgramCourse>().AnyAsync(pc => pc.StudyProgramId == id, cancellationToken);
        var hasIntakes = await db.Set<Intake>().AnyAsync(i => i.StudyProgramId == id, cancellationToken);
        var hasCohorts = await db.Set<Cohort>().AnyAsync(c => c.ProgramId == id, cancellationToken);
        if (hasCourses || hasIntakes || hasCohorts)
        {
            TempData["Error"] = $"Không thể xóa khoa / ngành '{program.Name}' vì đang có môn học hoặc dữ liệu đào tạo liên kết. Hãy chuyển hoặc gỡ môn học trước.";
            return RedirectToAction(nameof(Index));
        }

        db.Remove(program);
        await db.SaveChangesAsync(cancellationToken);
        TempData["Notice"] = $"Đã xóa khoa / ngành '{program.Name}'.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<FacultiesIndexViewModel> BuildIndexAsync(string? q, CancellationToken cancellationToken)
    {
        var isAdmin = User.IsInRole(UserRoles.Admin);
        var isInstructor = !isAdmin && User.IsInRole(UserRoles.Instructor);
        var currentUserId = User.GetUserId();

        var programs = await db.Set<StudyProgram>().AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var programCourses = await db.Set<ProgramCourse>().AsNoTracking().ToListAsync(cancellationToken);
        var courses = await db.Courses.AsNoTracking().OrderBy(c => c.CourseCode).ToListAsync(cancellationToken);
        var sections = await db.Set<ClassSection>().AsNoTracking().OrderBy(s => s.SectionCode).ToListAsync(cancellationToken);
        var assignments = await db.Set<TeachingAssignment>().AsNoTracking()
            .Where(a => a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary)
            .ToListAsync(cancellationToken);
        var enrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.Status == SectionEnrollmentStatus.Active)
            .ToListAsync(cancellationToken);
        var instructors = await db.Instructors.AsNoTracking().OrderBy(i => i.FullName).ToListAsync(cancellationToken);
        var userMap = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, cancellationToken);

        int totalStudentsScope;
        if (isInstructor)
        {
            var myInst = currentUserId.HasValue
                ? instructors.FirstOrDefault(i => i.UserId == currentUserId.Value)
                : null;
            if (myInst is null)
            {
                programs = [];
                courses = [];
                sections = [];
                assignments = [];
                enrollments = [];
                instructors = [];
                totalStudentsScope = 0;
            }
            else
            {
                var subSecIds = await db.Set<ClassSession>().AsNoTracking()
                    .Where(s => s.SubstituteInstructorId == myInst.Id)
                    .Select(s => s.SectionId)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                var mySectionIds = assignments
                    .Where(a => a.InstructorId == myInst.Id)
                    .Select(a => a.ClassSectionId)
                    .Concat(subSecIds)
                    .ToHashSet();

                sections = sections.Where(s => mySectionIds.Contains(s.Id)).ToList();
                var myCourseIds = sections.Select(s => s.CourseId).ToHashSet();
                courses = courses.Where(c => myCourseIds.Contains(c.Id)).ToList();
                assignments = assignments.Where(a => mySectionIds.Contains(a.ClassSectionId)).ToList();
                enrollments = enrollments.Where(e => mySectionIds.Contains(e.ClassSectionId)).ToList();
                totalStudentsScope = enrollments.Select(e => e.StudentId).Distinct().Count();

                var myFacultyIds = programCourses
                    .Where(pc => myCourseIds.Contains(pc.CourseId))
                    .Select(pc => pc.StudyProgramId)
                    .ToHashSet();

                programs = programs
                    .Where(p => myFacultyIds.Contains(p.Id)
                        || string.Equals(p.Name.Trim(), myInst.Department?.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();
                programCourses = programCourses
                    .Where(pc => myCourseIds.Contains(pc.CourseId))
                    .ToList();
                var allowedDeptNames = programs.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                instructors = instructors
                    .Where(i => i.Id == myInst.Id || allowedDeptNames.Contains(i.Department.Trim()))
                    .ToList();
            }
        }
        else
        {
            totalStudentsScope = await db.Students.CountAsync(cancellationToken);
        }

        var courseById = courses.ToDictionary(c => c.Id);
        var instructorById = instructors.ToDictionary(i => i.Id);
        var sectionById = sections.ToDictionary(s => s.Id);

        var facultySummaries = new List<FacultySummary>();
        foreach (var prog in programs)
        {
            var links = programCourses.Where(pc => pc.StudyProgramId == prog.Id).OrderBy(pc => pc.SemesterNo).ToList();
            var progCourseIds = links.Select(l => l.CourseId).ToHashSet();

            var courseRows = new List<FacultyCourseRow>();
            foreach (var link in links)
            {
                if (!courseById.TryGetValue(link.CourseId, out var c)) continue;
                var cSections = sections.Where(s => s.CourseId == c.Id).ToList();
                var cSecIds = cSections.Select(s => s.Id).ToHashSet();
                var cStudents = enrollments.Where(e => cSecIds.Contains(e.ClassSectionId)).Select(e => e.StudentId).Distinct().Count();
                var cTeacherNames = assignments
                    .Where(a => cSecIds.Contains(a.ClassSectionId))
                    .Select(a => instructorById.TryGetValue(a.InstructorId, out var inst) ? inst.FullName : null)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct()
                    .Select(n => n!)
                    .ToList();

                courseRows.Add(new FacultyCourseRow(
                    c.Id, c.CourseCode, c.Name, c.Credits, link.SemesterNo,
                    cSections.Count, cStudents,
                    cSections.Select(s => s.SectionCode).ToList(),
                    cTeacherNames));
            }

            var progSections = sections.Where(s => progCourseIds.Contains(s.CourseId)).ToList();
            var progSecIds = progSections.Select(s => s.Id).ToHashSet();
            var progUniqueStudents = enrollments.Where(e => progSecIds.Contains(e.ClassSectionId)).Select(e => e.StudentId).Distinct().Count();

            var progInstructors = instructors
                .Where(i => string.Equals(i.Department?.Trim(), prog.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(inst =>
                {
                    var instSectionIds = assignments.Where(a => a.InstructorId == inst.Id).Select(a => a.ClassSectionId).Distinct().ToHashSet();
                    var instSections = sections.Where(s => instSectionIds.Contains(s.Id)).ToList();
                    var instCourseCount = instSections.Select(s => s.CourseId).Distinct().Count();
                    var instStudents = enrollments.Where(e => instSectionIds.Contains(e.ClassSectionId)).Select(e => e.StudentId).Distinct().Count();
                    userMap.TryGetValue(inst.UserId ?? -1, out var u);
                    return new FacultyInstructorRow(
                        inst.Id,
                        inst.InstructorCode,
                        inst.FullName,
                        inst.Email,
                        u?.LinkedGmail,
                        u?.IsGmailVerified ?? false,
                        instCourseCount,
                        instSections.Count,
                        instStudents,
                        instSections.Select(s => s.SectionCode).ToList());
                }).ToList();

            facultySummaries.Add(new FacultySummary(
                prog.Id,
                prog.Name,
                courseRows,
                progInstructors,
                progSections.Count,
                progUniqueStudents,
                courseRows.Sum(c => c.Credits)));
        }

        var assignedCourseIds = programCourses.Select(pc => pc.CourseId).ToHashSet();
        var unassignedCourses = courses.Where(c => !assignedCourseIds.Contains(c.Id)).ToList();

        IEnumerable<FacultySummary> filtered = facultySummaries;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var kw = q.Trim();
            filtered = filtered.Where(f =>
                f.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || f.Courses.Any(c => c.CourseCode.Contains(kw, StringComparison.OrdinalIgnoreCase) || c.CourseName.Contains(kw, StringComparison.OrdinalIgnoreCase))
                || f.Instructors.Any(i => i.FullName.Contains(kw, StringComparison.OrdinalIgnoreCase) || (i.InstructorCode?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false)));
        }

        return new FacultiesIndexViewModel
        {
            Faculties = filtered.ToList(),
            UnassignedCourses = isAdmin ? unassignedCourses : [],
            AllCourses = isAdmin ? courses : [],
            TotalFaculties = programs.Count,
            TotalCourses = courses.Count,
            TotalClasses = sections.Count,
            TotalInstructors = instructors.Count,
            TotalStudents = totalStudentsScope,
            Query = q ?? string.Empty,
            CanManage = isAdmin
        };
    }
}
