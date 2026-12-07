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
[Authorize(Roles = UserRoles.Admin + "," + UserRoles.Instructor)]
public sealed class ClassesController(
    ApplicationDbContext db,
    AcademicPortalService academicPortal) : Controller
{
    public const int MinClassSize = 23;
    public const int MaxClassCapacity = 35;

    [HttpGet]
    public async Task<IActionResult> Index(
        string? q = null,
        int? faculty = null,
        int? course = null,
        int? instructor = null,
        int? term = null,
        string? status = null,
        string? view = null,
        int? semester = null,
        CancellationToken cancellationToken = default)
    {
        var model = await BuildIndexAsync(q, faculty, course, instructor, term, status, view, semester, cancellationToken);
        return View(model);
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult Create() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Create(
        string sectionCode,
        int courseId,
        int termId,
        int instructorId,
        int capacity = 35,
        CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var code = (sectionCode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(code) || capacity < 1 || capacity > 500)
        {
            TempData["Error"] = "Vui lòng nhập mã lớp hợp lệ và sĩ số tối đa từ 1 đến 500.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var createdId = await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                if (!await db.Courses.AnyAsync(c => c.Id == courseId, ct))
                    throw new ArgumentException("Môn học không tồn tại.");
                if (!await db.Set<AcademicTerm>().AnyAsync(t => t.Id == termId && !t.Closed, ct))
                    throw new ArgumentException("Học kỳ không tồn tại hoặc đã đóng.");
                if (!await db.Instructors.AnyAsync(i => i.Id == instructorId, ct))
                    throw new ArgumentException("Giảng viên không tồn tại.");
                if (await db.Set<ClassSection>().AnyAsync(s => s.TermId == termId && s.SectionCode.ToLower() == code.ToLower(), ct))
                    throw new ArgumentException($"Mã lớp '{code}' đã tồn tại trong học kỳ này.");

                var sec = new ClassSection
                {
                    SectionCode = code,
                    CourseId = courseId,
                    TermId = termId,
                    Capacity = capacity,
                    Status = ClassSectionStatus.Open
                };
                db.Add(sec);
                await db.SaveChangesAsync(ct);

                db.Add(new TeachingAssignment
                {
                    ClassSectionId = sec.Id,
                    InstructorId = instructorId,
                    StartedAt = DateTime.UtcNow,
                    AssignedByUserId = actorId.Value,
                    Reason = "Tạo lớp mới",
                    Role = TeachingAssignmentRole.Primary
                });
                db.Add(new AcademicChange
                {
                    SectionId = sec.Id,
                    ActorId = actorId.Value,
                    Action = "section",
                    Detail = $"Mở lớp {code}, sĩ số {capacity}",
                    Created = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
                return sec.Id;
            }, cancellationToken);

            TempData["HighlightClassId"] = createdId;
            TempData["Notice"] = $"Đã tạo lớp {code}. Bạn có thể tích chọn thêm nhiều học sinh vào lớp ngay bên dưới.";
        }
        catch (Exception ex) when (ex is ArgumentException or DbUpdateException)
        {
            TempData["Error"] = ex is ArgumentException ? ex.Message : "Mã lớp đã tồn tại hoặc dữ liệu không hợp lệ.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var model = await BuildEditViewModelAsync(id, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Edit(int id, ClassEditViewModel input, CancellationToken cancellationToken)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var code = (input.SectionCode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            ModelState.AddModelError(nameof(ClassEditViewModel.SectionCode), "Vui lòng nhập mã lớp.");
        }
        if (input.Capacity < 1 || input.Capacity > 500)
        {
            ModelState.AddModelError(nameof(ClassEditViewModel.Capacity), "Sĩ số tối đa phải từ 1 đến 500.");
        }

        var existing = await db.Set<ClassSection>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (existing is null) return NotFound();

        var activeCount = await db.Set<SectionEnrollment>().CountAsync(e => e.ClassSectionId == id && e.Status == SectionEnrollmentStatus.Active, cancellationToken);
        if (input.Capacity < activeCount)
        {
            ModelState.AddModelError(nameof(ClassEditViewModel.Capacity), $"Sĩ số tối đa không thể thấp hơn sĩ số hiện tại ({activeCount} học sinh).");
        }

        var duplicateCode = await db.Set<ClassSection>().AsNoTracking()
            .AnyAsync(s => s.Id != id && s.TermId == existing.TermId && s.SectionCode.ToLower() == code.ToLower(), cancellationToken);
        if (duplicateCode)
        {
            ModelState.AddModelError(nameof(ClassEditViewModel.SectionCode), $"Mã lớp '{code}' đã tồn tại trong học kỳ này.");
        }

        if (!ModelState.IsValid)
        {
            var reloaded = await BuildEditViewModelAsync(id, cancellationToken);
            if (reloaded is null) return NotFound();
            reloaded.SectionCode = input.SectionCode ?? string.Empty;
            reloaded.InstructorId = input.InstructorId;
            reloaded.Capacity = input.Capacity;
            reloaded.Locked = input.Locked;
            reloaded.Status = input.Status;
            return View(reloaded);
        }

        var validStatuses = new[]
        {
            ClassSectionStatus.Planned, ClassSectionStatus.Open, ClassSectionStatus.InProgress,
            ClassSectionStatus.Completed, ClassSectionStatus.Cancelled
        };
        var nextStatus = validStatuses.Contains(input.Status) ? input.Status : existing.Status;

        await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
        {
            var sec = await db.Set<ClassSection>().FirstAsync(s => s.Id == id, ct);
            var hasEnrollments = await db.Set<SectionEnrollment>().AnyAsync(e => e.ClassSectionId == id, ct);
            var hasCohortTermSec = await db.Set<CohortTermSection>().AnyAsync(c => c.ClassSectionId == id, ct);

            sec.SectionCode = code;
            sec.Capacity = input.Capacity;
            sec.Locked = input.Locked;
            sec.Status = nextStatus;

            if (!hasEnrollments && !hasCohortTermSec)
            {
                if (input.CourseId > 0 && await db.Courses.AnyAsync(c => c.Id == input.CourseId, ct))
                    sec.CourseId = input.CourseId;
                if (input.TermId > 0 && await db.Set<AcademicTerm>().AnyAsync(t => t.Id == input.TermId, ct))
                    sec.TermId = input.TermId;
            }

            if (input.InstructorId.HasValue && await db.Instructors.AnyAsync(i => i.Id == input.InstructorId.Value, ct))
            {
                var currentAssignment = await db.Set<TeachingAssignment>()
                    .FirstOrDefaultAsync(a => a.ClassSectionId == id && a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary, ct);
                if (currentAssignment is null || currentAssignment.InstructorId != input.InstructorId.Value)
                {
                    if (currentAssignment is not null)
                    {
                        currentAssignment.EndedAt = DateTime.UtcNow;
                        currentAssignment.EndedByUserId = actorId.Value;
                        currentAssignment.EndReason = "Đổi giảng viên phụ trách";
                        await db.SaveChangesAsync(ct);
                    }

                    db.Add(new TeachingAssignment
                    {
                        ClassSectionId = id,
                        InstructorId = input.InstructorId.Value,
                        StartedAt = DateTime.UtcNow,
                        AssignedByUserId = actorId.Value,
                        Reason = "Cập nhật giảng viên phụ trách",
                        Role = TeachingAssignmentRole.Primary
                    });
                }
            }

            db.Add(new AcademicChange
            {
                SectionId = id,
                ActorId = actorId.Value,
                Action = "edit_class",
                Detail = $"Cập nhật lớp {code} (sĩ số {sec.Capacity}, trạng thái {sec.Status})",
                Created = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);

        TempData["Notice"] = $"Đã cập nhật thông tin lớp {code}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult EnrollStudent() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> EnrollStudent(int sectionId, int studentId, string? note, CancellationToken cancellationToken)
    {
        try
        {
            await academicPortal.Apply(User, new AcademicCommand
            {
                Action = "enroll",
                SectionId = sectionId,
                StudentId = studentId,
                Note = note ?? string.Empty
            }, cancellationToken);
            TempData["Notice"] = "Đã xếp học sinh vào lớp.";
        }
        catch (Exception ex) when (ex is ArgumentException or EnrollmentConflictException or SqliteWriteConflictException)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult RemoveStudent() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> RemoveStudent(int sectionId, int studentId, CancellationToken cancellationToken)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var enrollment = await db.Set<SectionEnrollment>()
            .FirstOrDefaultAsync(e => e.ClassSectionId == sectionId && e.StudentId == studentId && e.Status == SectionEnrollmentStatus.Active, cancellationToken);
        if (enrollment is null)
        {
            TempData["Error"] = "Học sinh không có trong danh sách đang học của lớp.";
            return RedirectToAction(nameof(Index));
        }

        enrollment.Status = SectionEnrollmentStatus.Dropped;
        enrollment.EndReason = EnrollmentEndReason.AdminDrop;
        enrollment.EndedAt = DateTime.UtcNow;
        enrollment.Reason = "Admin gỡ khỏi lớp";
        db.Add(new AcademicChange
        {
            SectionId = sectionId,
            ActorId = actorId.Value,
            Action = "drop",
            Detail = $"Gỡ sinh viên #{studentId} khỏi lớp",
            Created = DateTime.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
        TempData["Notice"] = "Đã gỡ học sinh khỏi lớp.";
        TempData["HighlightClassId"] = sectionId;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult BulkEnroll() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> BulkEnroll(
        int sectionId,
        int[]? studentIds,
        string? note,
        CancellationToken cancellationToken = default)
    {
        var ids = (studentIds ?? []).Distinct().Where(id => id > 0).ToArray();
        if (ids.Length == 0)
        {
            TempData["Error"] = "Vui lòng tích chọn ít nhất 1 sinh viên để thêm vào lớp.";
            TempData["HighlightClassId"] = sectionId;
            return RedirectToAction(nameof(Index));
        }

        var sec = await db.Set<ClassSection>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == sectionId, cancellationToken);
        if (sec is null)
        {
            TempData["Error"] = "Không tìm thấy lớp học.";
            return RedirectToAction(nameof(Index));
        }

        var studentMap = await db.Students.AsNoTracking()
            .Where(s => Enumerable.Contains(ids, s.Id))
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var added = new List<string>();
        var skipped = new List<string>();
        foreach (var sid in ids)
        {
            var label = studentMap.TryGetValue(sid, out var st) ? $"{st.StudentCode} ({st.FullName})" : $"SV #{sid}";
            try
            {
                await academicPortal.Apply(User, new AcademicCommand
                {
                    Action = "enroll",
                    SectionId = sectionId,
                    StudentId = sid,
                    Note = note ?? string.Empty
                }, cancellationToken);
                added.Add(label);
            }
            catch (Exception ex) when (ex is ArgumentException or EnrollmentConflictException or SqliteWriteConflictException)
            {
                skipped.Add($"{label}: {ex.Message}");
            }
        }

        if (added.Count > 0)
        {
            TempData["Notice"] = $"Đã thêm thành công {added.Count}/{ids.Length} học sinh vào lớp {sec.SectionCode}.";
        }
        if (skipped.Count > 0)
        {
            var preview = string.Join(" | ", skipped.Take(4));
            if (skipped.Count > 4) preview += $" ... (+{skipped.Count - 4} SV khác)";
            TempData["Error"] = $"Không thể thêm {skipped.Count} học sinh: {preview}";
        }

        TempData["HighlightClassId"] = sectionId;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult PromoteClass() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> PromoteClass(
        int sourceSectionId,
        string newSectionCode,
        int targetCourseId,
        int targetTermId,
        int targetInstructorId,
        int capacity = 35,
        bool onlyPassed = true,
        CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var code = (newSectionCode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(code) || capacity < 1 || capacity > 500)
        {
            TempData["Error"] = "Vui lòng nhập mã lớp kỳ sau hợp lệ và sĩ số từ 1 đến 500.";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        var sourceSec = await db.Set<ClassSection>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceSectionId, cancellationToken);
        if (sourceSec is null)
        {
            TempData["Error"] = "Không tìm thấy lớp nguồn.";
            return RedirectToAction(nameof(Index));
        }

        var targetTerm = await db.Set<AcademicTerm>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == targetTermId && !t.Closed, cancellationToken);
        if (targetTerm is null)
        {
            TempData["Error"] = "Học kỳ đích không tồn tại hoặc đã đóng.";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        var targetCourse = await db.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == targetCourseId, cancellationToken);
        if (targetCourse is null)
        {
            TempData["Error"] = "Môn học kỳ sau không tồn tại.";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        var targetInstructor = await db.Instructors.AsNoTracking().FirstOrDefaultAsync(i => i.Id == targetInstructorId, cancellationToken);
        if (targetInstructor is null)
        {
            TempData["Error"] = "Giảng viên kỳ sau không tồn tại.";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        if (await db.Set<ClassSection>().AsNoTracking().AnyAsync(s => s.TermId == targetTermId && s.SectionCode.ToLower() == code.ToLower(), cancellationToken))
        {
            TempData["Error"] = $"Mã lớp '{code}' đã tồn tại trong học kỳ {targetTerm.Name}.";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        var sourceEnrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.ClassSectionId == sourceSectionId && (e.Status == SectionEnrollmentStatus.Active || e.Status == SectionEnrollmentStatus.Completed))
            .ToListAsync(cancellationToken);
        if (sourceEnrollments.Count == 0)
        {
            TempData["Error"] = $"Lớp nguồn {sourceSec.SectionCode} chưa có sinh viên nào để chuyển lên kỳ sau.";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        var sourceAssessments = await db.Set<Assessment>().AsNoTracking()
            .Where(a => a.SectionId == sourceSectionId)
            .ToListAsync(cancellationToken);
        var assessmentWeights = sourceAssessments.ToDictionary(a => a.Id, a => a.Weight);
        var hasCompleteRubric = sourceAssessments.Count > 0 && sourceAssessments.Sum(a => a.Weight) == 100;

        var enrollIds = sourceEnrollments.Select(e => e.Id).ToArray();
        var publishedGrades = await db.Set<Grade>().AsNoTracking()
            .Where(g => Enumerable.Contains(enrollIds, g.SectionEnrollmentId) && g.State == "Published")
            .ToListAsync(cancellationToken);

        var studentIds = sourceEnrollments.Select(e => e.StudentId).Distinct().ToArray();
        var studentMap = await db.Students.AsNoTracking()
            .Where(s => Enumerable.Contains(studentIds, s.Id))
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var eligibleIds = new List<int>();
        var heldBackOrSkipped = new List<string>();

        foreach (var enr in sourceEnrollments)
        {
            if (!studentMap.TryGetValue(enr.StudentId, out var st)) continue;
            var label = $"{st.StudentCode} ({st.FullName})";

            if (st.Status != StudentStatus.Active)
            {
                heldBackOrSkipped.Add($"{label}: trạng thái {st.Status} (không còn đang học)");
                continue;
            }

            if (onlyPassed)
            {
                var stGrades = publishedGrades.Where(g => g.SectionEnrollmentId == enr.Id && assessmentWeights.ContainsKey(g.AssessmentId)).ToList();
                if (!hasCompleteRubric || stGrades.Count != sourceAssessments.Count)
                {
                    heldBackOrSkipped.Add($"{label}: chưa có đủ điểm công bố ở lớp {sourceSec.SectionCode}");
                    continue;
                }

                var finalScore = stGrades.Sum(g => g.Score * assessmentWeights[g.AssessmentId] / 100.0);
                if (finalScore < 5.0)
                {
                    heldBackOrSkipped.Add($"{label}: chưa đạt ({finalScore:0.00} < 5.0 — giữ lại học lại)");
                    continue;
                }
            }

            eligibleIds.Add(st.Id);
        }

        if (eligibleIds.Count == 0)
        {
            var reasonPreview = string.Join(" | ", heldBackOrSkipped.Take(4));
            TempData["Error"] = $"Không có sinh viên nào đủ điều kiện lên lớp từ {sourceSec.SectionCode}. Chi tiết: {reasonPreview}";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        var finalCapacity = Math.Max(capacity, eligibleIds.Count);
        int newSectionId;
        try
        {
            newSectionId = await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                var sec = new ClassSection
                {
                    SectionCode = code,
                    CourseId = targetCourseId,
                    TermId = targetTermId,
                    Capacity = finalCapacity,
                    Status = ClassSectionStatus.Open
                };
                db.Add(sec);
                await db.SaveChangesAsync(ct);

                db.Add(new TeachingAssignment
                {
                    ClassSectionId = sec.Id,
                    InstructorId = targetInstructorId,
                    StartedAt = DateTime.UtcNow,
                    AssignedByUserId = actorId.Value,
                    Reason = $"Lên lớp từ {sourceSec.SectionCode} sang {targetTerm.Name}",
                    Role = TeachingAssignmentRole.Primary
                });
                db.Add(new AcademicChange
                {
                    SectionId = sec.Id,
                    ActorId = actorId.Value,
                    Action = "section",
                    Detail = $"Lên lớp từ {sourceSec.SectionCode} → {code} ({targetCourse.CourseCode} · {targetTerm.Name} · GV: {targetInstructor.FullName})",
                    Created = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
                return sec.Id;
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is ArgumentException or DbUpdateException)
        {
            TempData["Error"] = "Không thể tạo lớp kỳ sau do mã lớp đã tồn tại hoặc xung đột dữ liệu.";
            TempData["HighlightClassId"] = sourceSectionId;
            return RedirectToAction(nameof(Index));
        }

        var promotedCount = 0;
        foreach (var sid in eligibleIds)
        {
            var st = studentMap[sid];
            try
            {
                await academicPortal.Apply(User, new AcademicCommand
                {
                    Action = "enroll",
                    SectionId = newSectionId,
                    StudentId = sid,
                    Note = $"Lên lớp từ {sourceSec.SectionCode}"
                }, cancellationToken);
                promotedCount++;
            }
            catch (Exception ex) when (ex is ArgumentException or EnrollmentConflictException or SqliteWriteConflictException)
            {
                heldBackOrSkipped.Add($"{st.StudentCode} ({st.FullName}): {ex.Message}");
            }
        }

        TempData["Notice"] =
            $"Đã tạo lớp kỳ sau {code} ({targetCourse.CourseCode} — {targetTerm.Name} · GV: {targetInstructor.FullName}) và giữ nguyên {promotedCount} sinh viên từ {sourceSec.SectionCode} lên lớp mới!";
        if (heldBackOrSkipped.Count > 0)
        {
            var preview = string.Join(" | ", heldBackOrSkipped.Take(4));
            if (heldBackOrSkipped.Count > 4) preview += $" ... (+{heldBackOrSkipped.Count - 4} SV khác)";
            TempData["Error"] = $"Không chuyển {heldBackOrSkipped.Count} sinh viên: {preview}";
        }

        TempData["HighlightClassId"] = newSectionId;
        return RedirectToAction(nameof(Index), new { view = "sections" });
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult CreateCohort() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> CreateCohort(
        string cohortName,
        int facultyId,
        int termId,
        int semesterNo,
        int[]? courseIds,
        int instructorId,
        int capacity = 35,
        CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var name = (cohortName ?? string.Empty).Trim();
        var selectedCourses = (courseIds ?? []).Distinct().Where(id => id > 0).ToArray();
        var safeSem = Math.Clamp(semesterNo, 1, 12);

        if (string.IsNullOrWhiteSpace(name) || selectedCourses.Length == 0 || capacity < MinClassSize || capacity > MaxClassCapacity)
        {
            TempData["Error"] = $"Vui lòng nhập tên lớp chính quy, chọn ít nhất 1 môn của ngành và sĩ số tối đa từ {MinClassSize} đến {MaxClassCapacity} SV.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var createdCohortId = await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                var fac = await db.Set<StudyProgram>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == facultyId, ct)
                    ?? throw new ArgumentException("Ngành đào tạo không tồn tại.");
                var t = await db.Set<AcademicTerm>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == termId && !x.Closed, ct)
                    ?? throw new ArgumentException("Học kỳ không tồn tại hoặc đã đóng.");
                if (!await db.Instructors.AsNoTracking().AnyAsync(i => i.Id == instructorId, ct))
                    throw new ArgumentException("Giảng viên phụ trách không tồn tại.");
                if (await db.Set<Cohort>().AsNoTracking().AnyAsync(c => c.Name.ToLower() == name.ToLower(), ct))
                    throw new ArgumentException($"Tên lớp chính quy '{name}' đã tồn tại.");

                // Enforce strictly: EVERY course chosen for this Cohort MUST belong to this Cohort's single Faculty!
                var facCourseIds = (await db.Set<ProgramCourse>().AsNoTracking()
                    .Where(pc => pc.StudyProgramId == facultyId)
                    .Select(pc => pc.CourseId)
                    .ToListAsync(ct)).ToHashSet();
                var chosenCourseObjs = await db.Courses.AsNoTracking()
                    .Where(c => Enumerable.Contains(selectedCourses, c.Id))
                    .ToListAsync(ct);
                if (chosenCourseObjs.Count != selectedCourses.Length || chosenCourseObjs.Any(c => !facCourseIds.Contains(c.Id)))
                {
                    throw new ArgumentException($"Mọi môn học của lớp '{name}' phải thuộc đúng 1 ngành duy nhất ({fac.Name}).");
                }

                var intake = await db.Set<Intake>().FirstOrDefaultAsync(i => i.StudyProgramId == facultyId, ct);
                if (intake is null)
                {
                    intake = new Intake { StudyProgramId = facultyId, Name = $"Khóa mới · {fac.Name}" };
                    db.Add(intake);
                    await db.SaveChangesAsync(ct);
                }

                var cohort = new Cohort { Name = name, ProgramId = facultyId, IntakeId = intake.Id };
                db.Add(cohort);
                await db.SaveChangesAsync(ct);

                db.Add(new CohortTerm { CohortId = cohort.Id, TermId = termId, SemesterNo = safeSem });
                await db.SaveChangesAsync(ct);

                foreach (var cObj in chosenCourseObjs)
                {
                    var baseCode = $"{cObj.CourseCode}-{name}";
                    var secCode = baseCode.Length <= 30 ? baseCode : $"{cObj.CourseCode}-{cohort.Id}";
                    var suffix = 1;
                    while (await db.Set<ClassSection>().AnyAsync(s => s.TermId == termId && s.SectionCode.ToLower() == secCode.ToLower(), ct))
                    {
                        secCode = $"{cObj.CourseCode}-{cohort.Id}-{suffix++}";
                    }

                    var sec = new ClassSection
                    {
                        SectionCode = secCode,
                        CourseId = cObj.Id,
                        TermId = termId,
                        CohortId = cohort.Id,
                        Capacity = capacity,
                        Status = ClassSectionStatus.Open
                    };
                    db.Add(sec);
                    await db.SaveChangesAsync(ct);

                    db.Add(new CohortTermSection { CohortId = cohort.Id, CourseId = cObj.Id, TermId = termId, ClassSectionId = sec.Id });
                    db.Add(new TeachingAssignment
                    {
                        ClassSectionId = sec.Id,
                        InstructorId = instructorId,
                        StartedAt = DateTime.UtcNow,
                        AssignedByUserId = actorId.Value,
                        Reason = $"Mở lớp chính quy {name} (Kỳ {safeSem})",
                        Role = TeachingAssignmentRole.Primary
                    });
                    db.Add(new AcademicChange
                    {
                        SectionId = sec.Id,
                        ActorId = actorId.Value,
                        Action = "section",
                        Detail = $"Mở lớp chính quy {name} (Ngành {fac.Name} · Kỳ {safeSem}) — môn {cObj.CourseCode}",
                        Created = DateTime.UtcNow
                    });
                }

                await db.SaveChangesAsync(ct);
                return cohort.Id;
            }, cancellationToken);

            TempData["HighlightCohortId"] = createdCohortId;
            TempData["Notice"] = $"Đã tạo lớp chính quy {name} (Học kỳ {safeSem}) gồm {selectedCourses.Length} môn học. Hãy tích chọn tối thiểu {MinClassSize} sinh viên để thêm vào lớp ngay bên dưới.";
        }
        catch (Exception ex) when (ex is ArgumentException or DbUpdateException)
        {
            TempData["Error"] = ex is ArgumentException ? ex.Message : "Không thể tạo lớp chính quy do trùng mã hoặc xung đột dữ liệu.";
        }

        return RedirectToAction(nameof(Index), new { view = "cohorts" });
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult BulkEnrollCohort() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> BulkEnrollCohort(
        int cohortId,
        int[]? studentIds,
        string? note,
        CancellationToken cancellationToken = default)
    {
        var ids = (studentIds ?? []).Distinct().Where(id => id > 0).ToArray();
        if (ids.Length == 0)
        {
            TempData["Error"] = "Vui lòng tích chọn ít nhất 1 sinh viên để thêm vào lớp chính quy.";
            TempData["HighlightCohortId"] = cohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var cohort = await db.Set<Cohort>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == cohortId, cancellationToken);
        if (cohort is null)
        {
            TempData["Error"] = "Không tìm thấy lớp chính quy.";
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var openSections = await db.Set<ClassSection>().AsNoTracking()
            .Where(s => s.CohortId == cohortId && !s.Locked)
            .ToListAsync(cancellationToken);
        if (openSections.Count == 0)
        {
            TempData["Error"] = $"Lớp {cohort.Name} đã đóng hoặc đã tách giải thể nên không thể thêm sinh viên.";
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var studentMap = await db.Students.AsNoTracking()
            .Where(s => Enumerable.Contains(ids, s.Id))
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var orderedIds = ids
            .OrderBy(id => studentMap.TryGetValue(id, out var s) ? StudentCodeSortKey(s.StudentCode) : (1, long.MaxValue, "", ""))
            .ToArray();

        var addedMembers = 0;
        var skipped = new List<string>();
        var now = DateTime.UtcNow;

        foreach (var sid in orderedIds)
        {
            if (!studentMap.TryGetValue(sid, out var st)) continue;
            if (st.Status != StudentStatus.Active)
            {
                skipped.Add($"{st.StudentCode}: trạng thái {st.Status}");
                continue;
            }

            // If student was previously in a DIFFERENT cohort, cleanly transfer them out of that old cohort's open sections first
            int? previousCohortId = null;
            await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                var currentMem = await db.Set<CohortMembership>()
                    .FirstOrDefaultAsync(m => m.StudentId == sid && m.IsCurrent, ct);
                if (currentMem is not null && currentMem.CohortId != cohortId)
                {
                    previousCohortId = currentMem.CohortId;
                    var oldOpenSecIds = await db.Set<ClassSection>().AsNoTracking()
                        .Where(s => s.CohortId == currentMem.CohortId && !s.Locked)
                        .Select(s => s.Id)
                        .ToArrayAsync(ct);
                    if (oldOpenSecIds.Length > 0)
                    {
                        var oldEnrs = await db.Set<SectionEnrollment>()
                            .Where(e => e.StudentId == sid && Enumerable.Contains(oldOpenSecIds, e.ClassSectionId) && e.Status == SectionEnrollmentStatus.Active)
                            .ToListAsync(ct);
                        foreach (var oe in oldEnrs)
                        {
                            oe.Status = SectionEnrollmentStatus.Transferred;
                            oe.EndReason = EnrollmentEndReason.Transferred;
                            oe.EndedAt = now;
                            oe.Reason = $"Chuyển lớp chính quy sang {cohort.Name}";
                        }
                    }

                    currentMem.IsCurrent = false;
                    currentMem.LeftAt = now;
                    currentMem.Reason = $"Chuyển sang lớp {cohort.Name}";
                    await db.SaveChangesAsync(ct);
                }

                if (currentMem is null || currentMem.CohortId != cohortId)
                {
                    db.Add(new CohortMembership
                    {
                        StudentId = sid,
                        CohortId = cohortId,
                        JoinedAt = now,
                        IsCurrent = true,
                        Reason = string.IsNullOrWhiteSpace(note) ? $"Xếp vào lớp {cohort.Name}" : note.Trim()
                    });
                    await db.SaveChangesAsync(ct);
                }
                return true;
            }, cancellationToken);

            var enrolledAny = false;
            var enrollNote = string.IsNullOrWhiteSpace(note)
                ? (previousCohortId.HasValue ? $"Chuyển lớp chính quy {cohort.Name}" : $"Lớp chính quy {cohort.Name}")
                : note.Trim();

            foreach (var sec in openSections)
            {
                try
                {
                    await academicPortal.Apply(User, new AcademicCommand
                    {
                        Action = "enroll",
                        SectionId = sec.Id,
                        StudentId = sid,
                        Note = enrollNote
                    }, cancellationToken);
                    enrolledAny = true;
                }
                catch (Exception ex) when (ex is ArgumentException or EnrollmentConflictException or SqliteWriteConflictException)
                {
                    skipped.Add($"{st.StudentCode} ({sec.SectionCode}): {ex.Message}");
                }
            }

            if (enrolledAny)
            {
                addedMembers++;
            }
            else
            {
                // Roll back the empty CohortMembership if every section rejected this student
                await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
                {
                    var badMem = await db.Set<CohortMembership>()
                        .FirstOrDefaultAsync(m => m.StudentId == sid && m.CohortId == cohortId && m.IsCurrent, ct);
                    if (badMem is not null)
                    {
                        db.Remove(badMem);
                        await db.SaveChangesAsync(ct);
                    }
                    return true;
                }, cancellationToken);
            }
        }

        if (addedMembers > 0)
        {
            TempData["Notice"] = $"Đã thêm {addedMembers} sinh viên vào lớp chính quy {cohort.Name} (tự ghi danh đồng loạt vào {openSections.Count} môn đang mở của lớp).";
        }
        if (skipped.Count > 0)
        {
            var preview = string.Join(" | ", skipped.Take(4));
            if (skipped.Count > 4) preview += $" ... (+{skipped.Count - 4} ghi chú khác)";
            TempData["Error"] = $"Có {skipped.Count} mục bị bỏ qua: {preview}";
        }

        TempData["HighlightCohortId"] = cohortId;
        return RedirectToAction(nameof(Index), new { view = "cohorts" });
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult DeleteCohort() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> DeleteCohort(int cohortId, CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var cohort = await db.Set<Cohort>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == cohortId, cancellationToken);
        if (cohort is null)
        {
            TempData["Error"] = "Không tìm thấy lớp chính quy cần xóa.";
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var activeMembers = await db.Set<CohortMembership>().AsNoTracking()
            .CountAsync(m => m.CohortId == cohortId && m.IsCurrent, cancellationToken);
        if (activeMembers > 0)
        {
            TempData["Error"] = $"Lớp {cohort.Name} đang có {activeMembers} sinh viên. Hãy dùng nút 'Tách lớp & Bù sĩ số' để chuyển toàn bộ sinh viên sang lớp cùng ngành trước.";
            TempData["HighlightCohortId"] = cohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var deleted = await DissolveOrDeleteCohortAsync(cohortId, actorId.Value, $"Xóa lớp rỗng {cohort.Name}", cancellationToken);
        TempData["Notice"] = deleted
            ? $"Đã xóa gọn lớp rỗng {cohort.Name} khỏi hệ thống."
            : $"Đã khóa & lưu trữ lớp {cohort.Name} (giữ lại lịch sử điểm/điểm danh cũ).";
        return RedirectToAction(nameof(Index), new { view = "cohorts" });
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult MergeUnderfilledCohort() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> MergeUnderfilledCohort(int cohortId, CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var source = await db.Set<Cohort>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == cohortId, cancellationToken);
        if (source is null || !source.ProgramId.HasValue)
        {
            TempData["Error"] = "Không tìm thấy lớp chính quy cần tách gộp.";
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var sourceMembers = await db.Set<CohortMembership>().AsNoTracking()
            .Where(m => m.CohortId == cohortId && m.IsCurrent)
            .Select(m => m.StudentId)
            .ToListAsync(cancellationToken);
        var activeSourceStudents = (await db.Students.AsNoTracking()
            .Where(s => Enumerable.Contains(sourceMembers, s.Id) && s.Status == StudentStatus.Active)
            .ToListAsync(cancellationToken))
            .OrderBy(s => StudentCodeSortKey(s.StudentCode))
            .ToList();

        // If the cohort has 0 students, cleanly delete/dissolve it instead of running a bogus 0-student split!
        if (activeSourceStudents.Count == 0)
        {
            var removed = await DissolveOrDeleteCohortAsync(cohortId, actorId.Value, $"Giải thể lớp rỗng {source.Name} (0 SV)", cancellationToken);
            TempData["Notice"] = removed
                ? $"Lớp {source.Name} chưa có sinh viên nào — đã tự động xóa gọn lớp rỗng khỏi danh sách."
                : $"Lớp {source.Name} đã được đóng và chuyển sang trạng thái giải thể.";
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        if (activeSourceStudents.Count >= MinClassSize)
        {
            TempData["Error"] = $"Lớp {source.Name} hiện có {activeSourceStudents.Count} sinh viên (đã đạt ngưỡng tối thiểu {MinClassSize} SV), không cần tách lớp.";
            TempData["HighlightCohortId"] = cohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var sourceSemNo = await db.Set<CohortTerm>().AsNoTracking()
            .Where(ct => ct.CohortId == cohortId)
            .OrderByDescending(ct => ct.SemesterNo)
            .Select(ct => (int?)ct.SemesterNo)
            .FirstOrDefaultAsync(cancellationToken) ?? 1;

        // Find sibling open cohorts in the EXACT SAME FACULTY with real free seats (prioritize SAME SEMESTER first!)
        var siblingCohorts = await db.Set<Cohort>().AsNoTracking()
            .Where(c => c.Id != cohortId && c.ProgramId == source.ProgramId)
            .ToListAsync(cancellationToken);
        var siblingIds = siblingCohorts.Select(c => c.Id).ToArray();
        var siblingSections = await db.Set<ClassSection>().AsNoTracking()
            .Where(s => s.CohortId != null && Enumerable.Contains(siblingIds, s.CohortId.Value) && !s.Locked)
            .ToListAsync(cancellationToken);
        var siblingSecIds = siblingSections.Select(s => s.Id).ToArray();
        var siblingSecEnrollCounts = (await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => Enumerable.Contains(siblingSecIds, e.ClassSectionId) && e.Status == SectionEnrollmentStatus.Active)
            .GroupBy(e => e.ClassSectionId)
            .Select(g => new { SectionId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken))
            .ToDictionary(x => x.SectionId, x => x.Count);
        var siblingMembers = await db.Set<CohortMembership>().AsNoTracking()
            .Where(m => Enumerable.Contains(siblingIds, m.CohortId) && m.IsCurrent)
            .ToListAsync(cancellationToken);
        var siblingSemMap = (await db.Set<CohortTerm>().AsNoTracking()
            .Where(ct => Enumerable.Contains(siblingIds, ct.CohortId))
            .ToListAsync(cancellationToken))
            .GroupBy(ct => ct.CohortId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.SemesterNo).First().SemesterNo);

        var siblingCapacities = siblingCohorts
            .Select(c =>
            {
                var secs = siblingSections.Where(s => s.CohortId == c.Id).ToList();
                var maxCap = secs.Count > 0 ? secs.Min(s => s.Capacity) : MaxClassCapacity;
                var curMembers = siblingMembers.Count(m => m.CohortId == c.Id);
                var maxSecUsed = secs.Count > 0
                    ? secs.Max(s => siblingSecEnrollCounts.TryGetValue(s.Id, out var cnt) ? cnt : 0)
                    : 0;
                var effectiveUsed = Math.Max(curMembers, maxSecUsed);
                var semNo = siblingSemMap.TryGetValue(c.Id, out var sn) ? sn : 1;
                return (Cohort: c, Sections: secs, SemesterNo: semNo, CurrentCount: effectiveUsed, FreeSeats: Math.Max(0, maxCap - effectiveUsed));
            })
            .Where(x => x.Sections.Count > 0 && x.FreeSeats > 0)
            .OrderBy(x => x.SemesterNo == sourceSemNo ? 0 : 1) // Prioritize same-semester same-faculty class first!
            .ThenBy(x => x.CurrentCount)                       // Then balance evenly into least-full class!
            .ToList();

        var totalFreeSeats = siblingCapacities.Sum(x => x.FreeSeats);
        if (totalFreeSeats < activeSourceStudents.Count)
        {
            TempData["Error"] = $"Các lớp cùng ngành còn trống tổng {totalFreeSeats} chỗ, chưa đủ để tách bù toàn bộ {activeSourceStudents.Count} sinh viên của lớp {source.Name}. Hãy tăng sĩ số tối đa hoặc mở lớp cùng ngành.";
            TempData["HighlightCohortId"] = cohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var sourceOpenSecIds = await db.Set<ClassSection>().AsNoTracking()
            .Where(s => s.CohortId == cohortId && !s.Locked)
            .Select(s => s.Id)
            .ToArrayAsync(cancellationToken);

        var movedSummary = new List<string>();
        var mergeWarnings = new List<string>();
        var usedSeats = siblingCapacities.ToDictionary(x => x.Cohort.Id, x => 0);
        var now = DateTime.UtcNow;

        foreach (var st in activeSourceStudents)
        {
            var target = siblingCapacities
                .Where(x => usedSeats[x.Cohort.Id] < x.FreeSeats)
                .OrderBy(x => x.SemesterNo == sourceSemNo ? 0 : 1)
                .ThenBy(x => x.CurrentCount + usedSeats[x.Cohort.Id])
                .First();

            await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                // Transfer ALL active enrollments in the underfilled source class first
                var oldEnrs = await db.Set<SectionEnrollment>()
                    .Where(e => e.StudentId == st.Id && Enumerable.Contains(sourceOpenSecIds, e.ClassSectionId) && e.Status == SectionEnrollmentStatus.Active)
                    .ToListAsync(ct);
                foreach (var oe in oldEnrs)
                {
                    oe.Status = SectionEnrollmentStatus.Transferred;
                    oe.EndReason = EnrollmentEndReason.Transferred;
                    oe.EndedAt = now;
                    oe.Reason = $"Tách lớp thiếu sĩ số {source.Name} bù sang {target.Cohort.Name}";
                }

                // Also close any stray active enrollment in other non-target cohorts of the same semester so transfer is spotless
                var targetSecIds = target.Sections.Select(s => s.Id).ToArray();
                var otherActiveEnrs = await db.Set<SectionEnrollment>()
                    .Where(e => e.StudentId == st.Id && e.Status == SectionEnrollmentStatus.Active && !Enumerable.Contains(targetSecIds, e.ClassSectionId))
                    .ToListAsync(ct);
                if (otherActiveEnrs.Count > 0)
                {
                    var otherSecIds = otherActiveEnrs.Select(e => e.ClassSectionId).Distinct().ToArray();
                    var otherCohortIds = await db.Set<ClassSection>().AsNoTracking()
                        .Where(s => Enumerable.Contains(otherSecIds, s.Id) && s.CohortId != null && s.CohortId != target.Cohort.Id)
                        .Select(s => new { s.Id, CohortId = s.CohortId!.Value })
                        .ToListAsync(ct);
                    var strayIds = otherCohortIds.Select(x => x.Id).ToHashSet();
                    foreach (var oe in otherActiveEnrs.Where(e => strayIds.Contains(e.ClassSectionId)
                        && !(e.Notes ?? string.Empty).Contains("Học vượt", StringComparison.OrdinalIgnoreCase)
                        && !(e.Notes ?? string.Empty).Contains("Học lại", StringComparison.OrdinalIgnoreCase)))
                    {
                        oe.Status = SectionEnrollmentStatus.Transferred;
                        oe.EndReason = EnrollmentEndReason.Transferred;
                        oe.EndedAt = now;
                        oe.Reason = $"Tách ghép sang lớp chính quy {target.Cohort.Name}";
                    }
                }

                var curMem = await db.Set<CohortMembership>()
                    .FirstOrDefaultAsync(m => m.StudentId == st.Id && m.IsCurrent, ct);
                if (curMem is not null)
                {
                    curMem.IsCurrent = false;
                    curMem.LeftAt = now;
                    curMem.Reason = $"Tách lớp thiếu sĩ số {source.Name}";
                    await db.SaveChangesAsync(ct);
                }

                db.Add(new CohortMembership
                {
                    StudentId = st.Id,
                    CohortId = target.Cohort.Id,
                    JoinedAt = now,
                    IsCurrent = true,
                    Reason = $"Bù sĩ số từ lớp {source.Name}"
                });
                await db.SaveChangesAsync(ct);
                return true;
            }, cancellationToken);

            var enrolledIntoTarget = 0;
            foreach (var sec in target.Sections)
            {
                try
                {
                    await academicPortal.Apply(User, new AcademicCommand
                    {
                        Action = "enroll",
                        SectionId = sec.Id,
                        StudentId = st.Id,
                        Note = $"Tách ghép bù từ lớp thiếu sĩ số {source.Name}"
                    }, cancellationToken);
                    enrolledIntoTarget++;
                }
                catch (Exception ex) when (ex is ArgumentException or EnrollmentConflictException or SqliteWriteConflictException)
                {
                    mergeWarnings.Add($"{st.StudentCode} ({sec.SectionCode}): {ex.Message}");
                }
            }

            usedSeats[target.Cohort.Id]++;
            movedSummary.Add($"{st.StudentCode} → {target.Cohort.Name} ({enrolledIntoTarget}/{target.Sections.Count} môn)");
        }

        // Completely delete the dissolved underfilled cohort if it has no historical grades/marks; otherwise lock & hide it!
        var dissolvedDeleted = await DissolveOrDeleteCohortAsync(
            cohortId,
            actorId.Value,
            $"Giải thể lớp thiếu sĩ số ({activeSourceStudents.Count} < {MinClassSize} SV) — đã tách bù toàn bộ SV sang lớp cùng ngành",
            cancellationToken);

        var statusSuffix = dissolvedDeleted ? "và đã xóa gọn lớp thiếu sĩ số khỏi danh sách" : "và đã khóa lưu trữ lớp cũ";
        TempData["Notice"] = $"Đã tách lớp {source.Name} ({activeSourceStudents.Count} SV) bù sang lớp cùng ngành {statusSuffix}: {string.Join(", ", movedSummary)}.";
        if (mergeWarnings.Count > 0)
        {
            TempData["Error"] = $"Lưu ý một số môn được miễn/bỏ qua khi ghép lớp: {string.Join(" | ", mergeWarnings.Take(4))}";
        }
        return RedirectToAction(nameof(Index), new { view = "cohorts" });
    }

    private async Task<bool> DissolveOrDeleteCohortAsync(
        int cohortId,
        int actorId,
        string reason,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
        {
            var secIds = await db.Set<ClassSection>().AsNoTracking()
                .Where(s => s.CohortId == cohortId)
                .Select(s => s.Id)
                .ToArrayAsync(ct);
            var enrIds = secIds.Length == 0
                ? []
                : await db.Set<SectionEnrollment>().AsNoTracking()
                    .Where(e => Enumerable.Contains(secIds, e.ClassSectionId))
                    .Select(e => e.Id)
                    .ToArrayAsync(ct);

            var hasHistory = (enrIds.Length > 0 && (
                    await db.Set<Grade>().AnyAsync(g => Enumerable.Contains(enrIds, g.SectionEnrollmentId), ct)
                    || await db.Set<SessionMark>().AnyAsync(m => Enumerable.Contains(enrIds, m.SectionEnrollmentId), ct)))
                || (secIds.Length > 0 && await db.Set<AcademicRequest>().AnyAsync(r => Enumerable.Contains(secIds, r.SectionId), ct));

            if (!hasHistory)
            {
                db.RemoveRange(await db.Set<CohortTermSection>().Where(x => x.CohortId == cohortId || Enumerable.Contains(secIds, x.ClassSectionId)).ToListAsync(ct));
                if (secIds.Length > 0)
                {
                    db.RemoveRange(await db.Set<SectionEnrollment>().Where(e => Enumerable.Contains(secIds, e.ClassSectionId)).ToListAsync(ct));
                    db.RemoveRange(await db.Set<ClassSession>().Where(s => Enumerable.Contains(secIds, s.SectionId)).ToListAsync(ct));
                    db.RemoveRange(await db.Set<Schedule>().Where(s => Enumerable.Contains(secIds, s.SectionId)).ToListAsync(ct));
                    db.RemoveRange(await db.Set<Exam>().Where(e => Enumerable.Contains(secIds, e.SectionId)).ToListAsync(ct));
                    db.RemoveRange(await db.Set<Assessment>().Where(a => Enumerable.Contains(secIds, a.SectionId)).ToListAsync(ct));
                    db.RemoveRange(await db.Set<TeachingAssignment>().Where(a => Enumerable.Contains(secIds, a.ClassSectionId)).ToListAsync(ct));
                    db.RemoveRange(await db.Set<AcademicChange>().Where(c => Enumerable.Contains(secIds, c.SectionId)).ToListAsync(ct));
                    db.RemoveRange(await db.Set<ClassSection>().Where(s => Enumerable.Contains(secIds, s.Id)).ToListAsync(ct));
                }
                db.RemoveRange(await db.Set<CohortTerm>().Where(t => t.CohortId == cohortId).ToListAsync(ct));
                db.RemoveRange(await db.Set<CohortMembership>().Where(m => m.CohortId == cohortId).ToListAsync(ct));
                var coEntity = await db.Set<Cohort>().FirstOrDefaultAsync(c => c.Id == cohortId, ct);
                if (coEntity is not null) db.Remove(coEntity);
                await db.SaveChangesAsync(ct);
                return true;
            }

            var srcSecs = await db.Set<ClassSection>()
                .Where(s => s.CohortId == cohortId && !s.Locked)
                .ToListAsync(ct);
            foreach (var sec in srcSecs)
            {
                sec.Locked = true;
                sec.Status = ClassSectionStatus.Cancelled;
                db.Add(new AcademicChange
                {
                    SectionId = sec.Id,
                    ActorId = actorId,
                    Action = "lock",
                    Detail = reason,
                    Created = now
                });
            }
            await db.SaveChangesAsync(ct);
            return false;
        }, cancellationToken);
    }

    private static (int HasNumber, long Number, string Prefix, string Raw) StudentCodeSortKey(string? code)
    {
        var raw = (code ?? string.Empty).Trim().ToUpperInvariant();
        var idx = 0;
        while (idx < raw.Length && !char.IsDigit(raw[idx])) idx++;
        var prefix = raw[..idx];
        var digitEnd = idx;
        while (digitEnd < raw.Length && char.IsDigit(raw[digitEnd])) digitEnd++;
        if (digitEnd > idx && long.TryParse(raw[idx..digitEnd], out var num))
        {
            return (0, num, prefix, raw);
        }
        return (1, long.MaxValue, prefix, raw);
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult PromoteCohort() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> PromoteCohort(
        int sourceCohortId,
        int targetTermId,
        int[]? targetCourseIds,
        int targetInstructorId,
        int capacity = 35,
        bool onlyPassed = true,
        bool autoMergeIfUnderfilled = false,
        CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId();
        if (actorId is null) return Challenge();

        var cohort = await db.Set<Cohort>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == sourceCohortId, cancellationToken);
        if (cohort is null || !cohort.ProgramId.HasValue)
        {
            TempData["Error"] = "Không tìm thấy lớp chính quy nguồn.";
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var targetTerm = await db.Set<AcademicTerm>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == targetTermId && !t.Closed, cancellationToken);
        if (targetTerm is null)
        {
            TempData["Error"] = "Học kỳ tiếp theo không tồn tại hoặc đã đóng.";
            TempData["HighlightCohortId"] = sourceCohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var targetInst = await db.Instructors.AsNoTracking().FirstOrDefaultAsync(i => i.Id == targetInstructorId, cancellationToken);
        if (targetInst is null)
        {
            TempData["Error"] = "Giảng viên phụ trách kỳ sau không tồn tại.";
            TempData["HighlightCohortId"] = sourceCohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var chosenCourseIds = (targetCourseIds ?? []).Distinct().Where(id => id > 0).ToArray();
        if (chosenCourseIds.Length == 0)
        {
            TempData["Error"] = "Vui lòng chọn ít nhất 1 môn học thuộc ngành cho học kỳ tiếp theo.";
            TempData["HighlightCohortId"] = sourceCohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        // Enforce 1 Faculty rule
        var facCourseIds = (await db.Set<ProgramCourse>().AsNoTracking()
            .Where(pc => pc.StudyProgramId == cohort.ProgramId.Value)
            .Select(pc => pc.CourseId)
            .ToListAsync(cancellationToken)).ToHashSet();
        var chosenCourses = await db.Courses.AsNoTracking()
            .Where(c => Enumerable.Contains(chosenCourseIds, c.Id))
            .ToListAsync(cancellationToken);
        if (chosenCourses.Any(c => !facCourseIds.Contains(c.Id)))
        {
            TempData["Error"] = "Chỉ được chọn các môn thuộc đúng ngành của lớp chính quy này.";
            TempData["HighlightCohortId"] = sourceCohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var curMemberIds = await db.Set<CohortMembership>().AsNoTracking()
            .Where(m => m.CohortId == sourceCohortId && m.IsCurrent)
            .Select(m => m.StudentId)
            .ToListAsync(cancellationToken);
        var curStudents = await db.Students.AsNoTracking()
            .Where(s => Enumerable.Contains(curMemberIds, s.Id))
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var curSections = await db.Set<ClassSection>().AsNoTracking()
            .Where(s => s.CohortId == sourceCohortId && !s.Locked)
            .ToListAsync(cancellationToken);
        var curSecIds = curSections.Select(s => s.Id).ToArray();
        var curAssess = await db.Set<Assessment>().AsNoTracking()
            .Where(a => Enumerable.Contains(curSecIds, a.SectionId))
            .ToListAsync(cancellationToken);
        var curEnrs = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => Enumerable.Contains(curSecIds, e.ClassSectionId) && (e.Status == SectionEnrollmentStatus.Active || e.Status == SectionEnrollmentStatus.Completed))
            .ToListAsync(cancellationToken);
        var curEnrIds = curEnrs.Select(e => e.Id).ToArray();
        var curGrades = await db.Set<Grade>().AsNoTracking()
            .Where(g => Enumerable.Contains(curEnrIds, g.SectionEnrollmentId) && g.State == "Published")
            .ToListAsync(cancellationToken);

        var eligibleIds = new List<int>();
        var heldBack = new List<string>();
        foreach (var sid in curMemberIds)
        {
            if (!curStudents.TryGetValue(sid, out var st)) continue;
            if (st.Status != StudentStatus.Active)
            {
                heldBack.Add($"{st.StudentCode} ({st.Status})");
                continue;
            }

            if (onlyPassed)
            {
                var stEnrs = curEnrs.Where(e => e.StudentId == sid).ToList();
                var passedAll = stEnrs.Count > 0;
                foreach (var enr in stEnrs)
                {
                    var secAssess = curAssess.Where(a => a.SectionId == enr.ClassSectionId).ToList();
                    if (secAssess.Count == 0 || secAssess.Sum(a => a.Weight) != 100) { passedAll = false; break; }
                    var stGrades = curGrades.Where(g => g.SectionEnrollmentId == enr.Id).ToList();
                    if (stGrades.Count != secAssess.Count) { passedAll = false; break; }
                    var avg = stGrades.Sum(g => g.Score * secAssess.First(a => a.Id == g.AssessmentId).Weight / 100.0);
                    if (avg < 5.0) { passedAll = false; break; }
                }

                if (!passedAll)
                {
                    heldBack.Add($"{st.StudentCode} ({st.FullName}: chưa đạt hết các môn kỳ hiện tại)");
                    continue;
                }
            }

            eligibleIds.Add(sid);
        }

        if (eligibleIds.Count == 0)
        {
            TempData["Error"] = $"Chưa có sinh viên nào của lớp {cohort.Name} đủ điều kiện lên học kỳ tiếp theo.";
            TempData["HighlightCohortId"] = sourceCohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        // Enforce Minimum Class Size rule: if too few passed students (< 8), cannot keep an underfilled solo class!
        if (eligibleIds.Count < MinClassSize)
        {
            if (!autoMergeIfUnderfilled)
            {
                TempData["Error"] = $"Lớp {cohort.Name} chỉ có {eligibleIds.Count} sinh viên đủ điều kiện (dưới ngưỡng tối thiểu {MinClassSize} SV nên không thể mở lớp riêng ít học sinh). Hãy tích chọn 'Tự tách bù sang lớp cùng ngành nếu thiếu sĩ số' hoặc bấm nút Tách & Bù sĩ số.";
                TempData["HighlightCohortId"] = sourceCohortId;
                return RedirectToAction(nameof(Index), new { view = "cohorts" });
            }

            return await MergeUnderfilledCohort(sourceCohortId, cancellationToken);
        }

        var latestSem = await db.Set<CohortTerm>().AsNoTracking()
            .Where(ct => ct.CohortId == sourceCohortId)
            .Select(ct => (int?)ct.SemesterNo)
            .MaxAsync(cancellationToken) ?? 1;
        var nextSem = latestSem + 1;
        var now = DateTime.UtcNow;

        List<int> newSectionIds;
        try
        {
            newSectionIds = await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                // Close previous term sections
                var oldSecs = await db.Set<ClassSection>().Where(s => s.CohortId == sourceCohortId && !s.Locked).ToListAsync(ct);
                foreach (var os in oldSecs)
                {
                    os.Locked = true;
                    os.Status = ClassSectionStatus.Completed;
                }

                if (!await db.Set<CohortTerm>().AnyAsync(x => x.CohortId == sourceCohortId && x.TermId == targetTermId, ct))
                {
                    db.Add(new CohortTerm { CohortId = sourceCohortId, TermId = targetTermId, SemesterNo = nextSem });
                    await db.SaveChangesAsync(ct);
                }

                var createdSecIds = new List<int>();
                foreach (var cObj in chosenCourses)
                {
                    var secCode = $"{cObj.CourseCode}-{cohort.Name}-K{nextSem}";
                    if (secCode.Length > 30) secCode = $"{cObj.CourseCode}-C{cohort.Id}-K{nextSem}";
                    var suffix = 1;
                    while (await db.Set<ClassSection>().AnyAsync(s => s.TermId == targetTermId && s.SectionCode.ToLower() == secCode.ToLower(), ct))
                    {
                        secCode = $"{cObj.CourseCode}-C{cohort.Id}-K{nextSem}-{suffix++}";
                    }

                    var sec = new ClassSection
                    {
                        SectionCode = secCode,
                        CourseId = cObj.Id,
                        TermId = targetTermId,
                        CohortId = sourceCohortId,
                        Capacity = Math.Max(capacity, eligibleIds.Count),
                        Status = ClassSectionStatus.Open
                    };
                    db.Add(sec);
                    await db.SaveChangesAsync(ct);

                    if (!await db.Set<CohortTermSection>().AnyAsync(x => x.CohortId == sourceCohortId && x.CourseId == cObj.Id && x.TermId == targetTermId, ct))
                    {
                        db.Add(new CohortTermSection { CohortId = sourceCohortId, CourseId = cObj.Id, TermId = targetTermId, ClassSectionId = sec.Id });
                    }
                    db.Add(new TeachingAssignment
                    {
                        ClassSectionId = sec.Id,
                        InstructorId = targetInstructorId,
                        StartedAt = now,
                        AssignedByUserId = actorId.Value,
                        Reason = $"Giữ nguyên lớp {cohort.Name} lên Học kỳ {nextSem}",
                        Role = TeachingAssignmentRole.Primary
                    });
                    db.Add(new AcademicChange
                    {
                        SectionId = sec.Id,
                        ActorId = actorId.Value,
                        Action = "section",
                        Detail = $"Giữ nguyên lớp chính quy {cohort.Name} lên Học kỳ {nextSem} ({targetTerm.Name} · môn {cObj.CourseCode} · GV: {targetInst.FullName})",
                        Created = now
                    });
                    createdSecIds.Add(sec.Id);
                }

                await db.SaveChangesAsync(ct);
                return createdSecIds;
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is ArgumentException or DbUpdateException)
        {
            TempData["Error"] = "Không thể chuyển lớp sang học kỳ tiếp theo (kiểm tra môn đã mở trong học kỳ đích chưa).";
            TempData["HighlightCohortId"] = sourceCohortId;
            return RedirectToAction(nameof(Index), new { view = "cohorts" });
        }

        var promotedStudentCount = 0;
        foreach (var sid in eligibleIds)
        {
            var enrolledAny = false;
            foreach (var secId in newSectionIds)
            {
                try
                {
                    await academicPortal.Apply(User, new AcademicCommand
                    {
                        Action = "enroll",
                        SectionId = secId,
                        StudentId = sid,
                        Note = $"Giữ nguyên lớp {cohort.Name} lên Học kỳ {nextSem}"
                    }, cancellationToken);
                    enrolledAny = true;
                }
                catch (Exception ex) when (ex is ArgumentException or EnrollmentConflictException or SqliteWriteConflictException)
                {
                    // E.g. student already passed this subject -> exempted automatically
                }
            }
            if (enrolledAny) promotedStudentCount++;
        }

        TempData["Notice"] = $"Đã giữ nguyên tập thể lớp {cohort.Name} ({promotedStudentCount} sinh viên) lên Học kỳ {nextSem} ({targetTerm.Name}) với {chosenCourses.Count} môn học · GV: {targetInst.FullName}!";
        if (heldBack.Count > 0)
        {
            TempData["Error"] = $"Giữ lại {heldBack.Count} sinh viên chưa đủ điều kiện lên kỳ: {string.Join(" | ", heldBack.Take(4))}";
        }
        TempData["HighlightCohortId"] = sourceCohortId;
        return RedirectToAction(nameof(Index), new { view = "cohorts" });
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.Admin)]
    public IActionResult Delete() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var sec = await db.Set<ClassSection>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (sec is null) return RedirectToAction(nameof(Index));

        var hasEnrollments = await db.Set<SectionEnrollment>().AnyAsync(e => e.ClassSectionId == id, cancellationToken);
        var hasRequests = await db.Set<AcademicRequest>().AnyAsync(r => r.SectionId == id, cancellationToken);
        var hasCohortLink = await db.Set<CohortTermSection>().AnyAsync(c => c.ClassSectionId == id, cancellationToken);

        if (hasEnrollments || hasRequests || hasCohortLink)
        {
            TempData["Error"] = $"Không thể xóa lớp '{sec.SectionCode}' vì đã có dữ liệu ghi danh, điểm danh, điểm hoặc yêu cầu học vụ. Hãy khóa lớp hoặc đổi trạng thái sang Đã hủy.";
            return RedirectToAction(nameof(Index));
        }

        await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
        {
            var target = await db.Set<ClassSection>().FirstOrDefaultAsync(s => s.Id == id, ct);
            if (target is null) return false;

            var sessions = await db.Set<ClassSession>().Where(x => x.SectionId == id).ToListAsync(ct);
            var schedules = await db.Set<Schedule>().Where(x => x.SectionId == id).ToListAsync(ct);
            var exams = await db.Set<Exam>().Where(x => x.SectionId == id).ToListAsync(ct);
            var assessments = await db.Set<Assessment>().Where(x => x.SectionId == id).ToListAsync(ct);
            var assignments = await db.Set<TeachingAssignment>().Where(x => x.ClassSectionId == id).ToListAsync(ct);
            var changes = await db.Set<AcademicChange>().Where(x => x.SectionId == id).ToListAsync(ct);

            db.RemoveRange(sessions);
            db.RemoveRange(schedules);
            db.RemoveRange(exams);
            db.RemoveRange(assessments);
            db.RemoveRange(assignments);
            db.RemoveRange(changes);
            db.Remove(target);
            await db.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);

        TempData["Notice"] = $"Đã xóa lớp {sec.SectionCode}.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<ClassesIndexViewModel> BuildIndexAsync(
        string? q,
        int? faculty,
        int? course,
        int? instructor,
        int? term,
        string? status,
        string? view,
        int? semester,
        CancellationToken cancellationToken)
    {
        var isAdmin = User.IsInRole(UserRoles.Admin);
        var isInstructor = User.IsInRole(UserRoles.Instructor);
        var currentUserId = User.GetUserId();

        var faculties = await db.Set<StudyProgram>().AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var programCourses = await db.Set<ProgramCourse>().AsNoTracking().ToListAsync(cancellationToken);
        var courses = await db.Courses.AsNoTracking().OrderBy(c => c.CourseCode).ToListAsync(cancellationToken);
        var terms = await db.Set<AcademicTerm>().AsNoTracking().OrderByDescending(t => t.Start).ThenBy(t => t.Name).ToListAsync(cancellationToken);
        var instructors = await db.Instructors.AsNoTracking().OrderBy(i => i.FullName).ToListAsync(cancellationToken);
        var students = (await db.Students.AsNoTracking().ToListAsync(cancellationToken))
            .OrderBy(s => StudentCodeSortKey(s.StudentCode))
            .ToList();
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, cancellationToken);
        var cohorts = await db.Set<Cohort>().AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var cohortMembers = await db.Set<CohortMembership>().AsNoTracking().Where(m => m.IsCurrent).ToListAsync(cancellationToken);
        var cohortTerms = await db.Set<CohortTerm>().AsNoTracking().ToListAsync(cancellationToken);
        var sections = await db.Set<ClassSection>().AsNoTracking().OrderBy(s => s.SectionCode).ToListAsync(cancellationToken);
        var assignments = await db.Set<TeachingAssignment>().AsNoTracking()
            .Where(a => a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary)
            .ToListAsync(cancellationToken);
        var enrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.Status == SectionEnrollmentStatus.Active || e.Status == SectionEnrollmentStatus.Completed)
            .ToListAsync(cancellationToken);
        var assessments = await db.Set<Assessment>().AsNoTracking().ToListAsync(cancellationToken);
        var publishedGrades = await db.Set<Grade>().AsNoTracking()
            .Where(g => g.State == "Published")
            .ToListAsync(cancellationToken);
        var schedules = await db.Set<Schedule>().AsNoTracking().ToListAsync(cancellationToken);

        var facultyById = faculties.ToDictionary(f => f.Id);
        var courseById = courses.ToDictionary(c => c.Id);
        var termById = terms.ToDictionary(t => t.Id);
        var cohortById = cohorts.ToDictionary(c => c.Id);
        var instructorById = instructors.ToDictionary(i => i.Id);
        var studentById = students.ToDictionary(s => s.Id);
        var assignmentBySec = assignments.GroupBy(a => a.ClassSectionId).ToDictionary(g => g.Key, g => g.First());

        var courseFacultyIdMap = programCourses
            .GroupBy(pc => pc.CourseId)
            .ToDictionary(g => g.Key, g => g.First().StudyProgramId);
        var courseSemMap = programCourses
            .GroupBy(pc => pc.CourseId)
            .ToDictionary(g => g.Key, g => g.First().SemesterNo);
        var courseFacultyNameMap = courses.ToDictionary(
            c => c.Id,
            c => courseFacultyIdMap.TryGetValue(c.Id, out var fid) && facultyById.TryGetValue(fid, out var fac)
                ? fac.Name
                : "Chưa phân khoa");

        int? myInstructorId = null;
        HashSet<int> mySubstituteSectionIds = [];
        if (!isAdmin && isInstructor && currentUserId.HasValue)
        {
            myInstructorId = instructors.FirstOrDefault(i => i.UserId == currentUserId.Value)?.Id;
            if (myInstructorId.HasValue)
            {
                mySubstituteSectionIds = (await db.Set<ClassSession>().AsNoTracking()
                    .Where(s => s.SubstituteInstructorId == myInstructorId.Value)
                    .Select(s => s.SectionId)
                    .Distinct()
                    .ToListAsync(cancellationToken)).ToHashSet();
            }
        }

        string DayName(int weekday) => weekday switch
        {
            1 => "Thứ 2",
            2 => "Thứ 3",
            3 => "Thứ 4",
            4 => "Thứ 5",
            5 => "Thứ 6",
            6 => "Thứ 7",
            0 => "CN",
            _ => $"Thứ {weekday}"
        };

        int ResolveTermSemesterNo(ClassSection sec)
        {
            if (sec.CohortId.HasValue)
            {
                var ct = cohortTerms.FirstOrDefault(x => x.CohortId == sec.CohortId.Value && x.TermId == sec.TermId);
                if (ct is not null) return ct.SemesterNo;
            }
            if (termById.TryGetValue(sec.TermId, out var t))
            {
                if (t.Name.Contains("Học kỳ 3", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("HK3", StringComparison.OrdinalIgnoreCase)) return 3;
                if (t.Name.Contains("Học kỳ 2", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("HK2", StringComparison.OrdinalIgnoreCase)) return 2;
                if (t.Name.Contains("Học kỳ 1", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("HK1", StringComparison.OrdinalIgnoreCase)) return 1;
            }
            return courseSemMap.TryGetValue(sec.CourseId, out var sem) ? sem : 1;
        }

        var allRows = new List<ClassRowModel>();
        foreach (var sec in sections)
        {
            assignmentBySec.TryGetValue(sec.Id, out var assign);
            if (!isAdmin && isInstructor && assign?.InstructorId != myInstructorId && !mySubstituteSectionIds.Contains(sec.Id))
            {
                continue;
            }

            courseById.TryGetValue(sec.CourseId, out var c);
            termById.TryGetValue(sec.TermId, out var t);
            Instructor? inst = assign is not null && instructorById.TryGetValue(assign.InstructorId, out var foundInst) ? foundInst : null;
            int? facId = courseFacultyIdMap.TryGetValue(sec.CourseId, out var mappedFacId) ? mappedFacId : null;
            var facName = facId.HasValue && facultyById.TryGetValue(facId.Value, out var fac) ? fac.Name : "Chưa phân khoa";
            var cohortName = sec.CohortId.HasValue && cohortById.TryGetValue(sec.CohortId.Value, out var coObj) ? coObj.Name : null;
            var semNo = ResolveTermSemesterNo(sec);

            var secEnrollments = enrollments
                .Where(e => e.ClassSectionId == sec.Id)
                .ToList();
            var secStudents = secEnrollments
                .Select(e => studentById.TryGetValue(e.StudentId, out var st) ? st : null)
                .Where(st => st is not null)
                .DistinctBy(st => st!.Id)
                .OrderBy(st => StudentCodeSortKey(st!.StudentCode))
                .Select(st =>
                {
                    users.TryGetValue(st!.UserId ?? -1, out var u);
                    return new ClassStudentItem(
                        st.Id, st.StudentCode, st.FullName, st.Email,
                        u?.LinkedGmail, u?.IsGmailVerified ?? false, st.Status);
                }).ToList();

            var secAssess = assessments.Where(a => a.SectionId == sec.Id).ToList();
            var secWeightMap = secAssess.ToDictionary(a => a.Id, a => a.Weight);
            var fullRubric = secAssess.Count > 0 && secAssess.Sum(a => a.Weight) == 100;
            var passedCount = 0;
            var failedCount = 0;
            if (fullRubric)
            {
                foreach (var enr in secEnrollments)
                {
                    var stGrades = publishedGrades.Where(g => g.SectionEnrollmentId == enr.Id && secWeightMap.ContainsKey(g.AssessmentId)).ToList();
                    if (stGrades.Count == secAssess.Count)
                    {
                        var avg = stGrades.Sum(g => g.Score * secWeightMap[g.AssessmentId] / 100.0);
                        if (avg >= 5.0) passedCount++;
                        else failedCount++;
                    }
                }
            }

            var secSchedules = schedules
                .Where(sch => sch.SectionId == sec.Id)
                .OrderBy(sch => (sch.Weekday + 6) % 7)
                .ThenBy(sch => sch.From)
                .Select(sch => $"{DayName(sch.Weekday)} {sch.From:HH:mm}–{sch.Until:HH:mm} ({sch.Room})")
                .ToList();

            var isClosedSec = sec.Locked || (t?.Closed ?? false);
            var isUnderfilled = !isClosedSec && secStudents.Count < MinClassSize;

            allRows.Add(new ClassRowModel(
                sec.Id,
                sec.SectionCode,
                sec.CourseId,
                c?.CourseCode ?? "",
                c?.Name ?? "",
                c?.Credits ?? 0,
                facId,
                facName,
                sec.TermId,
                t?.Name ?? "",
                t?.Closed ?? false,
                inst?.Id,
                inst?.InstructorCode,
                inst?.FullName ?? "Chưa phân công",
                inst?.Department,
                sec.Capacity,
                secStudents.Count,
                passedCount,
                failedCount,
                sec.Locked,
                sec.Status,
                secSchedules,
                secStudents,
                sec.CohortId,
                cohortName,
                semNo,
                isUnderfilled));
        }

        // Build CohortClassSummary list (Administrative Classes strictly belonging to 1 Faculty, across Terms 1/2/3!)
        var allCohorts = new List<CohortClassSummary>();
        foreach (var co in cohorts)
        {
            var coRows = allRows.Where(r => r.CohortId == co.Id).OrderBy(r => r.Locked).ThenBy(r => r.CourseCode).ToList();
            var openCoRows = coRows.Where(r => !r.Locked && !r.TermClosed).ToList();
            if (!isAdmin && isInstructor && coRows.Count == 0) continue;

            var facId = co.ProgramId ?? coRows.FirstOrDefault()?.FacultyId ?? 0;
            var facName = facultyById.TryGetValue(facId, out var facObj) ? facObj.Name : "Chưa phân khoa";

            var latestCt = cohortTerms.Where(x => x.CohortId == co.Id).OrderByDescending(x => x.SemesterNo).FirstOrDefault();
            var activeRow = openCoRows.FirstOrDefault() ?? coRows.FirstOrDefault();
            var curTermId = latestCt?.TermId ?? activeRow?.TermId;
            var curTermName = curTermId.HasValue && termById.TryGetValue(curTermId.Value, out var curT) ? curT.Name : (activeRow?.TermName ?? "Chưa xếp kỳ");
            var semNo = latestCt?.SemesterNo ?? activeRow?.SemesterNo ?? 1;

            var memStudentIds = cohortMembers.Where(m => m.CohortId == co.Id).Select(m => m.StudentId).ToHashSet();
            var members = memStudentIds
                .Select(id => studentById.TryGetValue(id, out var st) ? st : null)
                .Where(st => st is not null && st.Status == StudentStatus.Active)
                .OrderBy(st => StudentCodeSortKey(st!.StudentCode))
                .Select(st =>
                {
                    users.TryGetValue(st!.UserId ?? -1, out var u);
                    return new ClassStudentItem(st.Id, st.StudentCode, st.FullName, st.Email, u?.LinkedGmail, u?.IsGmailVerified ?? false, st.Status);
                }).ToList();

            var maxCap = openCoRows.Count > 0 ? openCoRows.Min(r => r.Capacity) : (coRows.FirstOrDefault()?.Capacity ?? MaxClassCapacity);
            var isDissolved = openCoRows.Count == 0 && members.Count == 0;
            var isUnderfilled = openCoRows.Count > 0 && members.Count < MinClassSize;

            allCohorts.Add(new CohortClassSummary(
                co.Id,
                co.Name,
                facId,
                facName,
                curTermId,
                curTermName,
                semNo,
                members.Count,
                maxCap,
                isUnderfilled,
                false,
                openCoRows.Count > 0 ? openCoRows : coRows,
                members,
                isDissolved));
        }

        // Compute HasSiblingCapacity for each cohort (real free seats based on max of cohort members & section active count!)
        allCohorts = allCohorts.Select(co =>
        {
            var freeInSiblings = allCohorts
                .Where(other => other.CohortId != co.CohortId && !other.IsDissolved && other.FacultyId == co.FacultyId && other.SubjectSections.Any(s => !s.Locked && !s.TermClosed))
                .Sum(other =>
                {
                    var maxSecUsed = other.SubjectSections.Where(s => !s.Locked && !s.TermClosed).Select(s => s.ActiveStudentCount).DefaultIfEmpty(0).Max();
                    var used = Math.Max(other.ActiveStudentCount, maxSecUsed);
                    return Math.Max(0, other.MaxCapacity - used);
                });
            return co with { HasSiblingCapacity = co.ActiveStudentCount > 0 && freeInSiblings >= co.ActiveStudentCount };
        }).ToList();

        // Build StudentCurrentClassMap for every active student: "" = Chưa có lớp, otherwise current class name(s)
        var openSectionById = sections.Where(s => !s.Locked).ToDictionary(s => s.Id);
        var activeEnrollmentsByStudent = enrollments
            .Where(e => e.Status == SectionEnrollmentStatus.Active && openSectionById.ContainsKey(e.ClassSectionId))
            .GroupBy(e => e.StudentId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var activeCohortByStudent = cohortMembers
            .GroupBy(m => m.StudentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First().CohortId);

        var studentCurrentClassMap = new Dictionary<int, string>();
        foreach (var st in students.Where(s => s.Status == StudentStatus.Active))
        {
            var names = new List<string>();
            if (activeCohortByStudent.TryGetValue(st.Id, out var cid) && cohortById.TryGetValue(cid, out var coObj))
            {
                names.Add(coObj.Name);
            }
            if (activeEnrollmentsByStudent.TryGetValue(st.Id, out var stEnrs))
            {
                foreach (var e in stEnrs)
                {
                    var sec = openSectionById[e.ClassSectionId];
                    var lbl = sec.CohortId.HasValue && cohortById.TryGetValue(sec.CohortId.Value, out var sco)
                        ? sco.Name
                        : sec.SectionCode;
                    if (!names.Contains(lbl, StringComparer.OrdinalIgnoreCase)) names.Add(lbl);
                }
            }
            studentCurrentClassMap[st.Id] = names.Count == 0 ? string.Empty : string.Join(" + ", names);
        }

        var viewMode = string.Equals(view, "sections", StringComparison.OrdinalIgnoreCase) ? "sections" : "cohorts";

        IEnumerable<ClassRowModel> filtered = allRows;
        IEnumerable<CohortClassSummary> filteredCohorts = status == "locked"
            ? allCohorts
            : allCohorts.Where(c => !c.IsDissolved);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var kw = q.Trim();
            filtered = filtered.Where(r =>
                r.SectionCode.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || (r.CohortName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false)
                || r.CourseCode.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || r.CourseName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || r.FacultyName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || r.InstructorName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || r.Students.Any(s => s.FullName.Contains(kw, StringComparison.OrdinalIgnoreCase) || s.StudentCode.Contains(kw, StringComparison.OrdinalIgnoreCase)));
            filteredCohorts = filteredCohorts.Where(c =>
                c.CohortName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.FacultyName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.CurrentTermName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.SubjectSections.Any(r => r.SectionCode.Contains(kw, StringComparison.OrdinalIgnoreCase) || r.CourseCode.Contains(kw, StringComparison.OrdinalIgnoreCase) || r.CourseName.Contains(kw, StringComparison.OrdinalIgnoreCase) || r.InstructorName.Contains(kw, StringComparison.OrdinalIgnoreCase))
                || c.Members.Any(s => s.FullName.Contains(kw, StringComparison.OrdinalIgnoreCase) || s.StudentCode.Contains(kw, StringComparison.OrdinalIgnoreCase)));
        }
        if (faculty.HasValue)
        {
            filtered = filtered.Where(r => r.FacultyId == faculty.Value);
            filteredCohorts = filteredCohorts.Where(c => c.FacultyId == faculty.Value);
        }
        if (course.HasValue)
        {
            filtered = filtered.Where(r => r.CourseId == course.Value);
            filteredCohorts = filteredCohorts.Where(c => c.SubjectSections.Any(s => s.CourseId == course.Value));
        }
        if (instructor.HasValue)
        {
            filtered = filtered.Where(r => r.InstructorId == instructor.Value);
            filteredCohorts = filteredCohorts.Where(c => c.SubjectSections.Any(s => s.InstructorId == instructor.Value));
        }
        if (term.HasValue)
        {
            filtered = filtered.Where(r => r.TermId == term.Value);
            filteredCohorts = filteredCohorts.Where(c => c.CurrentTermId == term.Value);
        }
        if (semester.HasValue)
        {
            filtered = filtered.Where(r => r.SemesterNo == semester.Value && !r.Locked && !r.TermClosed);
            filteredCohorts = filteredCohorts.Where(c => c.SemesterNo == semester.Value && c.SubjectSections.Any(s => !s.Locked && !s.TermClosed));
        }
        if (status == "open")
        {
            filtered = filtered.Where(r => !r.Locked && !r.TermClosed);
            filteredCohorts = filteredCohorts.Where(c => c.SubjectSections.Any(s => !s.Locked && !s.TermClosed));
        }
        else if (status == "locked")
        {
            filtered = filtered.Where(r => r.Locked || r.TermClosed);
            filteredCohorts = filteredCohorts.Where(c => c.SubjectSections.All(s => s.Locked || s.TermClosed));
        }
        else if (status == "underfilled")
        {
            filtered = filtered.Where(r => r.IsUnderfilled);
            filteredCohorts = filteredCohorts.Where(c => c.IsUnderfilled);
        }

        var scopedFaculties = isAdmin
            ? faculties
            : faculties.Where(f => allRows.Any(r => r.FacultyId == f.Id)).ToList();
        var scopedCourses = isAdmin
            ? courses
            : courses.Where(c => allRows.Any(r => r.CourseId == c.Id)).ToList();
        var scopedTerms = isAdmin
            ? terms
            : terms.Where(t => allRows.Any(r => r.TermId == t.Id)).ToList();

        int? highlightId = TempData["HighlightClassId"] is int hid ? hid : null;
        int? highlightCohortId = TempData["HighlightCohortId"] is int hcid ? hcid : null;

        var finalClasses = filtered
            .OrderByDescending(c => highlightId.HasValue && c.Id == highlightId.Value)
            .ThenBy(c => c.Locked || c.TermClosed ? 1 : 0)
            .ThenBy(c => c.SemesterNo)
            .ThenBy(c => c.SectionCode)
            .ToList();

        var finalCohorts = filteredCohorts
            .OrderByDescending(c => highlightCohortId.HasValue && c.CohortId == highlightCohortId.Value)
            .ThenByDescending(c => c.IsUnderfilled)
            .ThenBy(c => c.SemesterNo)
            .ThenBy(c => c.FacultyName)
            .ThenBy(c => c.CohortName)
            .ToList();

        return new ClassesIndexViewModel
        {
            Cohorts = finalCohorts,
            Classes = finalClasses,
            Faculties = scopedFaculties,
            Courses = scopedCourses,
            Terms = scopedTerms,
            Instructors = isAdmin ? instructors : [],
            ActiveStudents = isAdmin ? students.Where(s => s.Status == StudentStatus.Active).ToList() : [],
            StudentCurrentClassMap = isAdmin ? studentCurrentClassMap : [],
            CourseFacultyMap = courseFacultyNameMap,
            CourseFacultyIdMap = courseFacultyIdMap,
            TotalCohorts = allCohorts.Count(c => !c.IsDissolved),
            TotalClasses = allRows.Count,
            OpenClasses = allRows.Count(r => !r.Locked && !r.TermClosed),
            TotalEnrolledSeats = allCohorts.Where(c => !c.IsDissolved).Sum(c => c.ActiveStudentCount),
            DistinctCoursesWithClasses = allRows.Select(r => r.CourseId).Distinct().Count(),
            MinClassSize = MinClassSize,
            MaxClassSize = MaxClassCapacity,
            UnderfilledCount = allCohorts.Count(c => c.IsUnderfilled),
            Term1CohortCount = allCohorts.Count(c => c.SemesterNo == 1 && c.SubjectSections.Any(s => !s.Locked && !s.TermClosed)),
            Term2CohortCount = allCohorts.Count(c => c.SemesterNo == 2 && c.SubjectSections.Any(s => !s.Locked && !s.TermClosed)),
            Term3CohortCount = allCohorts.Count(c => c.SemesterNo == 3 && c.SubjectSections.Any(s => !s.Locked && !s.TermClosed)),
            ViewMode = viewMode,
            SemesterFilter = semester,
            Query = q ?? string.Empty,
            FacultyFilter = faculty,
            CourseFilter = course,
            InstructorFilter = instructor,
            TermFilter = term,
            StatusFilter = status ?? string.Empty,
            HighlightClassId = highlightId,
            HighlightCohortId = highlightCohortId,
            CanManage = isAdmin,
            IsInstructor = isInstructor && !isAdmin
        };
    }

    private async Task<ClassEditViewModel?> BuildEditViewModelAsync(int id, CancellationToken cancellationToken)
    {
        var sec = await db.Set<ClassSection>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (sec is null) return null;

        var currentInstructorId = await db.Set<TeachingAssignment>().AsNoTracking()
            .Where(a => a.ClassSectionId == id && a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary)
            .Select(a => (int?)a.InstructorId)
            .FirstOrDefaultAsync(cancellationToken);
        var activeCount = await db.Set<SectionEnrollment>()
            .CountAsync(e => e.ClassSectionId == id && e.Status == SectionEnrollmentStatus.Active, cancellationToken);

        var faculties = await db.Set<StudyProgram>().AsNoTracking().ToDictionaryAsync(f => f.Id, f => f.Name, cancellationToken);
        var programCourses = await db.Set<ProgramCourse>().AsNoTracking().ToListAsync(cancellationToken);
        var courses = await db.Courses.AsNoTracking().OrderBy(c => c.CourseCode).ToListAsync(cancellationToken);
        var courseFacMap = courses.ToDictionary(
            c => c.Id,
            c =>
            {
                var pc = programCourses.FirstOrDefault(x => x.CourseId == c.Id);
                return pc is not null && faculties.TryGetValue(pc.StudyProgramId, out var fname) ? fname : "Chưa phân khoa";
            });

        return new ClassEditViewModel
        {
            Id = sec.Id,
            SectionCode = sec.SectionCode,
            CourseId = sec.CourseId,
            TermId = sec.TermId,
            InstructorId = currentInstructorId,
            Capacity = sec.Capacity,
            Locked = sec.Locked,
            Status = sec.Status,
            ActiveStudentCount = activeCount,
            Courses = courses,
            Terms = await db.Set<AcademicTerm>().AsNoTracking().OrderByDescending(t => t.Start).ToListAsync(cancellationToken),
            Instructors = await db.Instructors.AsNoTracking().OrderBy(i => i.Department).ThenBy(i => i.FullName).ToListAsync(cancellationToken),
            CourseFacultyMap = courseFacMap
        };
    }
}
