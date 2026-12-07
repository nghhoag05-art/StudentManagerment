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
[Authorize(Policy = AppPolicies.ViewInstructors)]
public sealed class InstructorsController(
    IInstructorService instructorService,
    ApplicationDbContext db,
    IGmailAccountService gmailService) : Controller
{
    public async Task<IActionResult> Index(string? q = null, string? department = null, CancellationToken cancellationToken = default) =>
        View(await LoadFilteredInstructorsAsync(q, department, cancellationToken));

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View("Index", await LoadFilteredInstructorsAsync(null, null, cancellationToken));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Create(
        Instructor instructor,
        string initialPassword,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            return View("Index", await LoadFilteredInstructorsAsync(null, null, cancellationToken));
        }

        var actorId = User.GetUserId() ?? 0;
        var result = await gmailService.StartAdminProfileCreationAsync(
            new AdminProfileCreateRequest(
                UserRoles.Instructor,
                instructor.InstructorCode,
                instructor.FullName,
                instructor.Email,
                initialPassword,
                Department: instructor.Department),
            actorId,
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message);
            return View("Index", await LoadFilteredInstructorsAsync(null, null, cancellationToken));
        }

        var normalizedEmail = instructor.Email.Trim().ToLowerInvariant();
        var trimmedCode = string.IsNullOrWhiteSpace(instructor.InstructorCode) ? null : instructor.InstructorCode.Trim().ToUpperInvariant();
        ViewBag.PendingCreation = new AdminPendingCreationViewModel
        {
            PendingToken = result.PendingToken!,
            Role = UserRoles.Instructor,
            ProfileCode = trimmedCode,
            FullName = instructor.FullName.Trim(),
            Email = normalizedEmail,
            MaskedGmail = result.MaskedGmail ?? normalizedEmail,
            DetailSummary = (trimmedCode is null ? string.Empty : $"Mã GV: {trimmedCode} · ") + $"Khoa: {instructor.Department.Trim()}",
            NoticeMessage = result.Message
        };
        return View("Index", await LoadFilteredInstructorsAsync(null, null, cancellationToken));
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public IActionResult ConfirmCreate() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> ConfirmCreate(
        AdminPendingCreationViewModel form,
        string otpCode,
        CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId() ?? 0;
        var result = await gmailService.CompleteAdminProfileCreationAsync(
            form.PendingToken,
            otpCode,
            UserRoles.Instructor,
            actorId,
            cancellationToken);

        if (!result.Succeeded)
        {
            ViewBag.PendingCreation = form;
            ViewBag.OtpError = result.Message;
            return View("Index", await LoadFilteredInstructorsAsync(null, null, cancellationToken));
        }

        TempData["Notice"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public IActionResult SendGmailVerification() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> SendGmailVerification(int id, CancellationToken cancellationToken)
    {
        var actorId = User.GetUserId();
        var instructor = await instructorService.GetByIdAsync(id, cancellationToken);
        if (actorId is null || instructor?.UserId is null)
        {
            TempData["Error"] = "Hồ sơ giảng viên chưa có tài khoản liên kết.";
            return RedirectToAction(nameof(Index));
        }

        var confirmUrl = Url.Action("ConfirmGmail", "Account", null, Request.Scheme);
        var result = await gmailService.SendVerificationInviteAsync(instructor.UserId.Value, actorId.Value, confirmUrl, cancellationToken);
        TempData[result.Succeeded ? "Notice" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var instructor = await instructorService.GetByIdAsync(id, cancellationToken);
        if (instructor is null)
        {
            return NotFound();
        }

        if (instructor.UserId.HasValue)
        {
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == instructor.UserId.Value, cancellationToken);
            ViewBag.LinkedGmail = user?.LinkedGmail ?? string.Empty;
            ViewBag.GmailVerified = user?.IsGmailVerified ?? false;
        }
        ViewBag.FacultyOptions = await db.Set<StudyProgram>().AsNoTracking().OrderBy(p => p.Name).Select(p => p.Name).ToListAsync(cancellationToken);
        return View(instructor);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Edit(
        int id,
        Instructor instructor,
        string? linkedGmail = null,
        CancellationToken cancellationToken = default)
    {
        var existing = await instructorService.GetByIdAsync(id, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        if (!await instructorService.IsEmailAvailableAsync(instructor.Email, id, cancellationToken))
        {
            ModelState.AddModelError(nameof(Instructor.Email), "Email giảng viên đã tồn tại.");
        }

        string? normalizedLinkedGmail = null;
        if (!string.IsNullOrWhiteSpace(linkedGmail))
        {
            var validation = GmailAddressValidator.Validate(linkedGmail);
            if (!validation.IsValid)
            {
                ModelState.AddModelError("linkedGmail", validation.Message);
            }
            else
            {
                normalizedLinkedGmail = validation.NormalizedGmail;
                var ownerConflict = await db.Users.AsNoTracking()
                    .AnyAsync(u => u.Id != (existing.UserId ?? -1) &&
                                   u.LinkedGmail != null &&
                                   u.LinkedGmail.Trim().ToLower() == normalizedLinkedGmail, cancellationToken);
                if (ownerConflict)
                {
                    ModelState.AddModelError("linkedGmail", "Địa chỉ Gmail này đã được liên kết với một tài khoản khác.");
                }
            }
        }

        if (!ModelState.IsValid)
        {
            ViewBag.LinkedGmail = linkedGmail;
            ViewBag.FacultyOptions = await db.Set<StudyProgram>().AsNoTracking().OrderBy(p => p.Name).Select(p => p.Name).ToListAsync(cancellationToken);
            return View(instructor);
        }

        if (!await instructorService.UpdateAsync(id, instructor, cancellationToken))
        {
            return NotFound();
        }

        if (existing.UserId.HasValue)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == existing.UserId.Value, cancellationToken);
            if (user is not null)
            {
                user.FullName = instructor.FullName.Trim();
                if (!string.Equals(user.LinkedGmail, normalizedLinkedGmail, StringComparison.OrdinalIgnoreCase))
                {
                    user.LinkedGmail = normalizedLinkedGmail;
                    user.GmailVerifiedAtUtc = null;
                }
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        TempData["Notice"] = "Đã cập nhật hồ sơ giảng viên.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageInstructors)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var activeClassCodes = await (
            from a in db.Set<TeachingAssignment>().AsNoTracking()
            join s in db.Set<ClassSection>().AsNoTracking() on a.ClassSectionId equals s.Id
            where a.InstructorId == id && a.EndedAt == null
            select s.SectionCode).ToListAsync(cancellationToken);

        if (activeClassCodes.Count > 0)
        {
            TempData["Error"] = $"Không thể xóa giảng viên vì đang phụ trách {activeClassCodes.Count} lớp ({string.Join(", ", activeClassCodes)}). Hãy đổi giảng viên phụ trách ở trang Lớp trước khi xóa.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var instructor = await instructorService.GetByIdAsync(id, cancellationToken);
            var linkedUserId = instructor?.UserId;
            await instructorService.DeleteAsync(id, cancellationToken);

            if (linkedUserId.HasValue)
            {
                await CleanupOrphanUserAccountAsync(linkedUserId.Value, cancellationToken);
            }

            TempData["Notice"] = "Đã xóa giảng viên và giải phóng tài khoản đăng nhập liên kết.";
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "Không thể xóa giảng viên vì đã có lịch sử phân công giảng dạy trong hệ thống.";
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task CleanupOrphanUserAccountAsync(int userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || string.Equals(user.Role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var hasOtherProfile = await db.Students.AnyAsync(s => s.UserId == userId, cancellationToken)
            || await db.Instructors.AnyAsync(i => i.UserId == userId, cancellationToken)
            || await db.Set<AcademicRequest>().AnyAsync(r => r.UserId == userId, cancellationToken)
            || await db.Set<TeachingAssignment>().AnyAsync(a => a.EndedByUserId == userId, cancellationToken);
        if (hasOtherProfile)
        {
            return;
        }

        var auditRows = await db.Set<AuditLog>().Where(a => a.ActorUserId == userId).ToListAsync(cancellationToken);
        foreach (var row in auditRows) row.ActorUserId = null;
        var deliveryRows = await db.EmailDeliveryLogs.Where(d => d.UserId == userId).ToListAsync(cancellationToken);
        foreach (var row in deliveryRows) row.UserId = null;
        var codes = await db.EmailVerificationCodes.Where(c => c.UserId == userId).ToListAsync(cancellationToken);
        db.EmailVerificationCodes.RemoveRange(codes);
        db.Users.Remove(user);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<Instructor>> LoadFilteredInstructorsAsync(
        string? q,
        string? department,
        CancellationToken cancellationToken)
    {
        var allInstructors = await instructorService.GetAllAsync(cancellationToken);
        var userIds = allInstructors.Where(i => i.UserId.HasValue).Select(i => i.UserId!.Value).Distinct().ToArray();
        var userGmails = await db.Users.AsNoTracking()
            .Where(u => Enumerable.Contains(userIds, u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.LinkedGmail, u.GmailVerifiedAtUtc), cancellationToken);

        var faculties = await db.Set<StudyProgram>().AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var facultyIdByName = faculties.ToDictionary(p => p.Name.Trim(), p => p.Id, StringComparer.OrdinalIgnoreCase);
        var assignments = await db.Set<TeachingAssignment>().AsNoTracking()
            .Where(a => a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary)
            .ToListAsync(cancellationToken);
        var sections = await db.Set<ClassSection>().AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var courses = await db.Courses.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken);
        var enrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.Status == SectionEnrollmentStatus.Active)
            .ToListAsync(cancellationToken);

        var instructorMeta = new Dictionary<int, Application.Models.InstructorHierarchyMeta>();
        foreach (var inst in allInstructors)
        {
            var instSecIds = assignments.Where(a => a.InstructorId == inst.Id).Select(a => a.ClassSectionId).Distinct().ToHashSet();
            var instSecs = instSecIds.Where(sections.ContainsKey).Select(id => sections[id]).OrderBy(s => s.SectionCode).ToList();
            var instCourses = instSecs.Select(s => s.CourseId).Distinct()
                .Where(courses.ContainsKey)
                .Select(cid => $"{courses[cid].CourseCode} — {courses[cid].Name}")
                .ToList();
            var instStudentCount = enrollments.Where(e => instSecIds.Contains(e.ClassSectionId)).Select(e => e.StudentId).Distinct().Count();
            int? facId = !string.IsNullOrWhiteSpace(inst.Department) && facultyIdByName.TryGetValue(inst.Department.Trim(), out var foundFacId)
                ? foundFacId : null;

            instructorMeta[inst.Id] = new Application.Models.InstructorHierarchyMeta(
                facId,
                instCourses.Count,
                instSecs.Count,
                instStudentCount,
                instCourses,
                instSecs.Select(s => s.SectionCode).ToList());
        }

        var departments = faculties.Select(f => f.Name)
            .Concat(allInstructors.Select(i => i.Department))
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d)
            .ToList();

        IEnumerable<Instructor> filtered = allInstructors;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var keyword = q.Trim();
            filtered = filtered.Where(i =>
                i.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(i.InstructorCode) && i.InstructorCode.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                || i.Email.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || i.Department.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (instructorMeta.TryGetValue(i.Id, out var m) && m.ClassCodes.Any(code => code.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
                || (i.UserId.HasValue && userGmails.TryGetValue(i.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail) && g.LinkedGmail.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(department))
        {
            filtered = filtered.Where(i => string.Equals(i.Department, department, StringComparison.OrdinalIgnoreCase));
        }

        ViewBag.UserGmails = userGmails;
        ViewBag.InstructorMeta = instructorMeta;
        ViewBag.Departments = departments;
        ViewBag.FacultyOptions = faculties.Select(f => f.Name).ToList();
        ViewBag.Query = q ?? string.Empty;
        ViewBag.DepartmentFilter = department ?? string.Empty;
        ViewBag.TotalCount = allInstructors.Count;
        ViewBag.DepartmentCount = departments.Count;
        ViewBag.LinkedGmailCount = allInstructors.Count(i => i.UserId.HasValue && userGmails.TryGetValue(i.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail));
        ViewBag.VerifiedGmailCount = allInstructors.Count(i => i.UserId.HasValue && userGmails.TryGetValue(i.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail) && g.GmailVerifiedAtUtc.HasValue);

        return filtered.ToList();
    }
}
