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
[Authorize(Policy = AppPolicies.ViewStudents)]
public sealed class StudentsController(
    IStudentService studentService,
    ApplicationDbContext db,
    IGmailAccountService gmailService,
    AcademicPortalService academicPortal) : Controller
{
    public async Task<IActionResult> Index(
        string? q = null,
        string? status = null,
        string? gmail = null,
        int? classId = null,
        string? tab = null,
        string? cohort = null,
        string? faculty = null,
        string? sort = null,
        string? group = null,
        int page = 1,
        int pageSize = 15,
        CancellationToken cancellationToken = default)
    {
        var list = await LoadFilteredStudentsAsync(q, status, gmail, classId, tab, cohort, faculty, sort, group, page, pageSize, cancellationToken);
        return View(list);
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View("Index", await LoadFilteredStudentsAsync(null, null, null, null, cancellationToken: cancellationToken));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> Create(
        [Bind("StudentCode,FullName,Email,PhoneNumber,EnrolledOn")] Student student,
        string initialPassword,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            return View("Index", await LoadFilteredStudentsAsync(null, null, null, null, cancellationToken: cancellationToken));
        }

        var actorId = User.GetUserId() ?? 0;
        var enrolledOn = student.EnrolledOn == default ? DateTime.Today : student.EnrolledOn;
        var result = await gmailService.StartAdminProfileCreationAsync(
            new AdminProfileCreateRequest(
                UserRoles.Student,
                student.StudentCode,
                student.FullName,
                student.Email,
                initialPassword,
                student.PhoneNumber,
                enrolledOn),
            actorId,
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message);
            return View("Index", await LoadFilteredStudentsAsync(null, null, null, null, cancellationToken: cancellationToken));
        }

        var normalizedEmail = student.Email.Trim().ToLowerInvariant();
        var trimmedCode = student.StudentCode.Trim();
        ViewBag.PendingCreation = new AdminPendingCreationViewModel
        {
            PendingToken = result.PendingToken!,
            Role = UserRoles.Student,
            ProfileCode = trimmedCode,
            FullName = student.FullName.Trim(),
            Email = normalizedEmail,
            MaskedGmail = result.MaskedGmail ?? normalizedEmail,
            DetailSummary = $"Mã SV: {trimmedCode}" + (string.IsNullOrWhiteSpace(student.PhoneNumber) ? string.Empty : $" · SĐT: {student.PhoneNumber.Trim()}"),
            NoticeMessage = result.Message
        };
        return View("Index", await LoadFilteredStudentsAsync(null, null, null, null, cancellationToken: cancellationToken));
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public IActionResult ConfirmCreate() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> ConfirmCreate(
        AdminPendingCreationViewModel form,
        string otpCode,
        CancellationToken cancellationToken = default)
    {
        var actorId = User.GetUserId() ?? 0;
        var result = await gmailService.CompleteAdminProfileCreationAsync(
            form.PendingToken,
            otpCode,
            UserRoles.Student,
            actorId,
            cancellationToken);

        if (!result.Succeeded)
        {
            ViewBag.PendingCreation = form;
            ViewBag.OtpError = result.Message;
            return View("Index", await LoadFilteredStudentsAsync(null, null, null, null, cancellationToken: cancellationToken));
        }

        TempData["HighlightStudentCode"] = result.StudentCode;
        TempData["Notice"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public IActionResult BulkAction() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> BulkAction(
        int[]? studentIds,
        string actionType,
        int? targetSectionId,
        string? targetStatus,
        string? note,
        string? returnTab,
        CancellationToken cancellationToken = default)
    {
        var ids = (studentIds ?? []).Distinct().Where(id => id > 0).ToArray();
        if (ids.Length == 0)
        {
            TempData["Error"] = "Vui lòng tích chọn ít nhất 1 sinh viên trong danh sách trước khi thao tác hàng loạt.";
            return RedirectToAction(nameof(Index), new { tab = returnTab });
        }

        if (string.Equals(actionType, "enroll", StringComparison.OrdinalIgnoreCase))
        {
            if (!targetSectionId.HasValue || targetSectionId.Value <= 0)
            {
                TempData["Error"] = "Vui lòng chọn lớp học cần xếp cho các sinh viên đã chọn.";
                return RedirectToAction(nameof(Index), new { tab = returnTab });
            }

            var sec = await db.Set<ClassSection>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == targetSectionId.Value, cancellationToken);
            if (sec is null)
            {
                TempData["Error"] = "Không tìm thấy lớp học đích.";
                return RedirectToAction(nameof(Index), new { tab = returnTab });
            }

            var studentMap = await db.Students.AsNoTracking()
                .Where(s => Enumerable.Contains(ids, s.Id))
                .ToDictionaryAsync(s => s.Id, cancellationToken);

            var added = 0;
            var skipped = new List<string>();
            foreach (var sid in ids)
            {
                var label = studentMap.TryGetValue(sid, out var st) ? $"{st.StudentCode} ({st.FullName})" : $"SV #{sid}";
                try
                {
                    await academicPortal.Apply(User, new AcademicCommand
                    {
                        Action = "enroll",
                        SectionId = targetSectionId.Value,
                        StudentId = sid,
                        Note = note ?? string.Empty
                    }, cancellationToken);
                    added++;
                }
                catch (Exception ex) when (ex is ArgumentException or EnrollmentConflictException or SqliteWriteConflictException)
                {
                    skipped.Add($"{label}: {ex.Message}");
                }
            }

            if (added > 0)
            {
                TempData["Notice"] = $"Đã xếp thành công {added}/{ids.Length} sinh viên vào lớp {sec.SectionCode}.";
            }
            if (skipped.Count > 0)
            {
                var preview = string.Join(" | ", skipped.Take(4));
                if (skipped.Count > 4) preview += $" ... (+{skipped.Count - 4} SV khác)";
                TempData["Error"] = $"Không thể xếp {skipped.Count} sinh viên: {preview}";
            }

            return RedirectToAction(nameof(Index), new { tab = returnTab });
        }

        if (string.Equals(actionType, "status", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(targetStatus) || !StudentStatus.All.Contains(targetStatus))
            {
                TempData["Error"] = "Vui lòng chọn trạng thái học tập hợp lệ.";
                return RedirectToAction(nameof(Index), new { tab = returnTab });
            }

            var targets = await db.Students.Where(s => Enumerable.Contains(ids, s.Id)).ToListAsync(cancellationToken);
            if (targets.Count == 0)
            {
                TempData["Error"] = "Không tìm thấy sinh viên nào để cập nhật.";
                return RedirectToAction(nameof(Index), new { tab = returnTab });
            }

            var openSectionIds = (await db.Set<ClassSection>().AsNoTracking()
                .Where(s => !s.Locked)
                .Select(s => s.Id)
                .ToListAsync(cancellationToken)).ToHashSet();
            var activeOpenEnrollments = await db.Set<SectionEnrollment>()
                .Where(e => Enumerable.Contains(ids, e.StudentId) && e.Status == SectionEnrollmentStatus.Active)
                .ToListAsync(cancellationToken);

            var now = DateTime.UtcNow;
            foreach (var st in targets)
            {
                st.Status = targetStatus;
                if (targetStatus != StudentStatus.Active)
                {
                    foreach (var enr in activeOpenEnrollments.Where(e => e.StudentId == st.Id && openSectionIds.Contains(e.ClassSectionId)))
                    {
                        if (targetStatus == StudentStatus.Graduated)
                        {
                            enr.Status = SectionEnrollmentStatus.Completed;
                            enr.EndedAt = now;
                            enr.Reason = "Chuyển trạng thái Tốt nghiệp hàng loạt";
                        }
                        else
                        {
                            enr.Status = SectionEnrollmentStatus.Dropped;
                            enr.EndReason = EnrollmentEndReason.AdminDrop;
                            enr.EndedAt = now;
                            enr.Reason = $"Cập nhật trạng thái {targetStatus} hàng loạt";
                        }
                    }
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            TempData["Notice"] = $"Đã cập nhật trạng thái cho {targets.Count} sinh viên.";
            return RedirectToAction(nameof(Index), new { tab = returnTab });
        }

        TempData["Error"] = "Thao tác hàng loạt không hợp lệ.";
        return RedirectToAction(nameof(Index), new { tab = returnTab });
    }

    [HttpGet]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public IActionResult SendGmailVerification() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> SendGmailVerification(int id, CancellationToken cancellationToken)
    {
        var actorId = User.GetUserId();
        var student = await studentService.GetByIdAsync(id, cancellationToken);
        if (actorId is null || student?.UserId is null)
        {
            TempData["Error"] = "Hồ sơ sinh viên chưa có tài khoản liên kết.";
            return RedirectToAction(nameof(Index));
        }

        var confirmUrl = Url.Action("ConfirmGmail", "Account", null, Request.Scheme);
        var result = await gmailService.SendVerificationInviteAsync(student.UserId.Value, actorId.Value, confirmUrl, cancellationToken);
        TempData[result.Succeeded ? "Notice" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var student = await studentService.GetByIdAsync(id, cancellationToken);
        if (student is null)
        {
            return NotFound();
        }

        await PopulateEditGmailInfoAsync(student, cancellationToken);
        return View(student);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.ManageStudents)]
    public async Task<IActionResult> Edit(
        int id,
        [Bind("StudentCode,FullName,Email,PhoneNumber,EnrolledOn,Status")] Student student,
        string? linkedGmail = null,
        CancellationToken cancellationToken = default)
    {
        student.Id = id;
        var existing = await studentService.GetByIdAsync(id, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        if (!await studentService.IsStudentCodeAvailableAsync(student.StudentCode, id, cancellationToken))
        {
            ModelState.AddModelError(nameof(Student.StudentCode), "Mã sinh viên đã tồn tại.");
        }

        if (!string.IsNullOrWhiteSpace(student.Email) && !await studentService.IsStudentEmailAvailableAsync(student.Email, id, cancellationToken))
        {
            ModelState.AddModelError(nameof(Student.Email), "Email đã được dùng cho một hồ sơ sinh viên.");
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
            return View(student);
        }

        if (!await studentService.UpdateAsync(id, student, cancellationToken))
        {
            return NotFound();
        }

        if (existing.UserId.HasValue)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == existing.UserId.Value, cancellationToken);
            if (user is not null)
            {
                user.FullName = student.FullName.Trim();
                if (!string.Equals(user.LinkedGmail, normalizedLinkedGmail, StringComparison.OrdinalIgnoreCase))
                {
                    user.LinkedGmail = normalizedLinkedGmail;
                    user.GmailVerifiedAtUtc = null;
                }
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        TempData["Notice"] = "Đã cập nhật hồ sơ sinh viên.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = AppPolicies.DeleteStudents)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        try
        {
            var student = await studentService.GetByIdAsync(id, cancellationToken);
            var linkedUserId = student?.UserId;
            await studentService.DeleteAsync(id, cancellationToken);

            if (linkedUserId.HasValue)
            {
                await CleanupOrphanUserAccountAsync(linkedUserId.Value, cancellationToken);
            }

            TempData["Notice"] = "Đã xóa sinh viên và giải phóng tài khoản đăng nhập liên kết.";
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "Không thể xóa sinh viên đang có dữ liệu ghi danh, điểm danh hoặc điểm học phần.";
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

    private async Task<IReadOnlyList<Student>> LoadFilteredStudentsAsync(
        string? q,
        string? status,
        string? gmail,
        int? classId,
        string? tab = null,
        string? cohort = null,
        string? faculty = null,
        string? sort = null,
        string? group = null,
        int page = 1,
        int pageSize = 15,
        CancellationToken cancellationToken = default)
    {
        var isAdmin = User.IsInRole(UserRoles.Admin);
        var isInstructor = !isAdmin && User.IsInRole(UserRoles.Instructor);
        var currentUserId = User.GetUserId();

        var allStudents = await studentService.GetAllAsync(cancellationToken);
        var sections = await db.Set<ClassSection>().AsNoTracking().OrderBy(s => s.SectionCode).ToListAsync(cancellationToken);
        var terms = await db.Set<AcademicTerm>().AsNoTracking().ToDictionaryAsync(t => t.Id, cancellationToken);
        var courses = await db.Courses.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken);
        var enrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.Status == SectionEnrollmentStatus.Active)
            .ToListAsync(cancellationToken);

        if (isInstructor)
        {
            var myInstId = currentUserId.HasValue
                ? await db.Instructors.AsNoTracking().Where(i => i.UserId == currentUserId.Value).Select(i => (int?)i.Id).FirstOrDefaultAsync(cancellationToken)
                : null;
            if (myInstId.HasValue)
            {
                var mySecIds = (await db.Set<TeachingAssignment>().AsNoTracking()
                    .Where(a => a.InstructorId == myInstId.Value && a.EndedAt == null)
                    .Select(a => a.ClassSectionId)
                    .ToListAsync(cancellationToken))
                    .Concat(await db.Set<ClassSession>().AsNoTracking()
                        .Where(s => s.SubstituteInstructorId == myInstId.Value)
                        .Select(s => s.SectionId)
                        .Distinct()
                        .ToListAsync(cancellationToken))
                    .ToHashSet();
                sections = sections.Where(s => mySecIds.Contains(s.Id)).ToList();
                enrollments = enrollments.Where(e => mySecIds.Contains(e.ClassSectionId)).ToList();
                var myStudentIds = enrollments.Select(e => e.StudentId).ToHashSet();
                allStudents = allStudents.Where(s => myStudentIds.Contains(s.Id)).ToList();
            }
            else
            {
                sections = [];
                enrollments = [];
                allStudents = [];
            }
        }

        var userIds = allStudents.Where(s => s.UserId.HasValue).Select(s => s.UserId!.Value).Distinct().ToArray();
        var userInfoMap = await db.Users.AsNoTracking()
            .Where(u => Enumerable.Contains(userIds, u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.LinkedGmail, u.GmailVerifiedAtUtc, u.CreatedAtUtc), cancellationToken);
        var userGmails = userInfoMap.ToDictionary(kv => kv.Key, kv => (kv.Value.LinkedGmail, kv.Value.GmailVerifiedAtUtc));

        var sectionById = sections.ToDictionary(s => s.Id);
        var faculties = await db.Set<StudyProgram>().AsNoTracking().ToDictionaryAsync(f => f.Id, f => f.Name, cancellationToken);
        var programCourses = await db.Set<ProgramCourse>().AsNoTracking().ToListAsync(cancellationToken);
        var courseFacMap = programCourses.GroupBy(pc => pc.CourseId).ToDictionary(
            g => g.Key,
            g => faculties.TryGetValue(g.First().StudyProgramId, out var fn) ? fn : "");

        var cohortsById = await db.Set<Cohort>().AsNoTracking().ToDictionaryAsync(co => co.Id, cancellationToken);
        var cohortSemMap = (await db.Set<CohortTerm>().AsNoTracking().ToListAsync(cancellationToken))
            .GroupBy(ct => ct.CohortId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.SemesterNo).First().SemesterNo);
        var primaryCohortByStudent = (await db.Set<CohortMembership>().AsNoTracking()
            .Where(m => m.IsCurrent)
            .ToListAsync(cancellationToken))
            .GroupBy(m => m.StudentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.Id).First().CohortId);

        static (int HasNumber, long Number, string Prefix, string Raw) StudentCodeSortKey(string? code)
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

        static (string Label, int Year) ResolveCohort(Student st)
        {
            var code = (st.StudentCode ?? string.Empty).Trim().ToUpperInvariant();
            if (code.StartsWith("SV", StringComparison.Ordinal) && code.Length >= 4
                && char.IsDigit(code[2]) && char.IsDigit(code[3]))
            {
                var yy = int.Parse(code.Substring(2, 2));
                if (yy is >= 20 and <= 35)
                {
                    return ($"Khóa {yy}", 2000 + yy);
                }
            }

            var yr = st.EnrolledOn.Year is >= 2000 and <= 2100 ? st.EnrolledOn.Year : DateTime.Today.Year;
            return ($"Khóa {yr % 100:D2}", yr);
        }

        var recentEnrolledCutoff = DateTime.Today.AddDays(-14);
        var recentAccountCutoffUtc = DateTime.UtcNow.AddDays(-7);

        var studentMeta = new Dictionary<int, StudentHierarchyMeta>();
        var studentSectionIdsMap = new Dictionary<int, HashSet<int>>();
        foreach (var st in allStudents)
        {
            var stEnrolls = enrollments.Where(e => e.StudentId == st.Id).ToList();
            var secIds = stEnrolls.Select(e => e.ClassSectionId).ToHashSet();
            studentSectionIdsMap[st.Id] = secIds;
            var subjectCodes = secIds
                .Where(sectionById.ContainsKey)
                .Select(id => sectionById[id].SectionCode)
                .OrderBy(c => c)
                .ToList();

            // Build distinct administrative classes (Cohort): 1 class for regular students; 2 classes ONLY for Học vượt / Học lại across 2 terms!
            var classNamesOrdered = new List<string>();
            var seenClassIds = new HashSet<int>();
            int? primaryCohortId = primaryCohortByStudent.TryGetValue(st.Id, out var pcId) && cohortsById.ContainsKey(pcId)
                ? pcId
                : null;
            if (primaryCohortId.HasValue && st.Status == StudentStatus.Active && secIds.Count > 0)
            {
                classNamesOrdered.Add(cohortsById[primaryCohortId.Value].Name);
                seenClassIds.Add(primaryCohortId.Value);
            }

            var secondaryCohortIds = new List<int>();
            foreach (var secId in secIds)
            {
                if (!sectionById.TryGetValue(secId, out var sec)) continue;
                if (sec.CohortId.HasValue && cohortsById.TryGetValue(sec.CohortId.Value, out var co))
                {
                    if (seenClassIds.Add(co.Id))
                    {
                        classNamesOrdered.Add(co.Name);
                        if (primaryCohortId.HasValue && co.Id != primaryCohortId.Value)
                        {
                            secondaryCohortIds.Add(co.Id);
                        }
                    }
                }
                else
                {
                    // Standalone non-cohort class section (if manually created)
                    classNamesOrdered.Add(sec.SectionCode);
                }
            }

            string? multiBadge = null;
            var hasAcceleratedNote = stEnrolls.Any(e => !string.IsNullOrWhiteSpace(e.Notes) && e.Notes.Contains("Học vượt", StringComparison.OrdinalIgnoreCase));
            var hasRetakeNote = stEnrolls.Any(e => !string.IsNullOrWhiteSpace(e.Notes) && e.Notes.Contains("Học lại", StringComparison.OrdinalIgnoreCase));
            if (classNamesOrdered.Count > 1)
            {
                var primarySem = primaryCohortId.HasValue && cohortSemMap.TryGetValue(primaryCohortId.Value, out var ps) ? ps : 0;
                var secSems = secondaryCohortIds.Where(cohortSemMap.ContainsKey).Select(id => cohortSemMap[id]).ToList();
                if (hasAcceleratedNote || (primarySem > 0 && secSems.Any(s => s > primarySem)))
                    multiBadge = "Học vượt · 2 kỳ";
                else if (hasRetakeNote || (primarySem > 0 && secSems.Any(s => s < primarySem)))
                    multiBadge = "Học lại · 2 kỳ";
                else
                    multiBadge = "Học 2 lớp";
            }
            else if (classNamesOrdered.Count == 1 && hasRetakeNote)
            {
                multiBadge = "Học lại";
            }

            var facNames = stEnrolls
                .Select(e => courseFacMap.TryGetValue(e.CourseId, out var fn) ? fn : "")
                .Where(fn => !string.IsNullOrWhiteSpace(fn))
                .Distinct()
                .ToList();
            if (facNames.Count == 0 && primaryCohortId.HasValue && cohortsById[primaryCohortId.Value].ProgramId is int pid && faculties.TryGetValue(pid, out var pName))
            {
                facNames.Add(pName);
            }

            var (cohortLabel, cohortYear) = ResolveCohort(st);
            DateTime? createdUtc = st.UserId.HasValue && userInfoMap.TryGetValue(st.UserId.Value, out var uInfo)
                ? uInfo.CreatedAtUtc
                : null;
            var isUnassigned = st.Status == StudentStatus.Active && classNamesOrdered.Count == 0;
            var isRecentlyAdded = st.EnrolledOn.Date >= recentEnrolledCutoff
                || (createdUtc.HasValue && createdUtc.Value >= recentAccountCutoffUtc && !st.StudentCode.StartsWith("SV2", StringComparison.OrdinalIgnoreCase));

            studentMeta[st.Id] = new StudentHierarchyMeta(
                classNamesOrdered.Count,
                classNamesOrdered,
                facNames,
                cohortLabel,
                cohortYear,
                isRecentlyAdded,
                isUnassigned,
                createdUtc,
                subjectCodes,
                multiBadge);
        }

        var totalCount = allStudents.Count;
        var activeCount = allStudents.Count(s => s.Status == StudentStatus.Active);
        var multiClassCount = allStudents.Count(s => studentMeta.TryGetValue(s.Id, out var m) && m.ClassCount > 1);
        var graduatedCount = allStudents.Count(s => s.Status == StudentStatus.Graduated);
        var deferredCount = allStudents.Count(s => s.Status == StudentStatus.Deferred);
        var suspendedCount = allStudents.Count(s => s.Status == StudentStatus.Suspended);
        var withdrawnCount = allStudents.Count(s => s.Status == StudentStatus.Withdrawn);
        var inactiveCount = deferredCount + suspendedCount + withdrawnCount;
        var newOrUnassignedCount = allStudents.Count(s =>
            studentMeta.TryGetValue(s.Id, out var m) && (m.IsUnassigned || m.IsRecentlyAdded));
        var linkedCount = allStudents.Count(s => s.UserId.HasValue && userGmails.TryGetValue(s.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail));
        var verifiedCount = allStudents.Count(s => s.UserId.HasValue && userGmails.TryGetValue(s.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail) && g.GmailVerifiedAtUtc.HasValue);

        var normalizedTab = (tab ?? "all").Trim().ToLowerInvariant();
        if (normalizedTab is not ("all" or "new" or "active" or "multi" or "graduated" or "inactive"))
            normalizedTab = "all";

        var normalizedSort = (sort ?? "newest").Trim().ToLowerInvariant();
        if (normalizedSort is not ("newest" or "unassigned" or "name" or "code"))
            normalizedSort = "newest";

        var normalizedGroup = (group ?? "none").Trim().ToLowerInvariant();
        if (normalizedGroup is not ("none" or "cohort" or "faculty" or "status"))
            normalizedGroup = "none";

        IEnumerable<Student> filtered = allStudents;
        filtered = normalizedTab switch
        {
            "new" => filtered.Where(s => studentMeta.TryGetValue(s.Id, out var m) && (m.IsUnassigned || m.IsRecentlyAdded)),
            "active" => filtered.Where(s => s.Status == StudentStatus.Active),
            "multi" => filtered.Where(s => studentMeta.TryGetValue(s.Id, out var m) && m.ClassCount > 1),
            "graduated" => filtered.Where(s => s.Status == StudentStatus.Graduated),
            "inactive" => filtered.Where(s => s.Status is StudentStatus.Deferred or StudentStatus.Suspended or StudentStatus.Withdrawn),
            _ => filtered
        };

        if (!string.IsNullOrWhiteSpace(q))
        {
            var keyword = q.Trim();
            filtered = filtered.Where(s =>
                s.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || s.StudentCode.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || s.Email.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(s.PhoneNumber) && s.PhoneNumber.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                || (studentMeta.TryGetValue(s.Id, out var sm) && (
                    sm.ClassCodes.Any(code => code.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    || (sm.SubjectCodes?.Any(code => code.Contains(keyword, StringComparison.OrdinalIgnoreCase)) == true)
                    || (!string.IsNullOrWhiteSpace(sm.MultiClassBadge) && sm.MultiClassBadge.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    || sm.CohortLabel.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || sm.FacultyNames.Any(fn => fn.Contains(keyword, StringComparison.OrdinalIgnoreCase))))
                || (s.UserId.HasValue && userGmails.TryGetValue(s.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail) && g.LinkedGmail.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(cohort))
        {
            filtered = filtered.Where(s => studentMeta.TryGetValue(s.Id, out var m) && string.Equals(m.CohortLabel, cohort, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(faculty))
        {
            if (string.Equals(faculty, "unassigned", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(s => !studentMeta.TryGetValue(s.Id, out var m) || m.FacultyNames.Count == 0);
            }
            else
            {
                filtered = filtered.Where(s => studentMeta.TryGetValue(s.Id, out var m) && m.FacultyNames.Any(fn => string.Equals(fn, faculty, StringComparison.OrdinalIgnoreCase)));
            }
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            filtered = filtered.Where(s => string.Equals(s.Status, status, StringComparison.OrdinalIgnoreCase));
        }

        if (classId.HasValue)
        {
            if (classId.Value == -1)
            {
                filtered = filtered.Where(s => !studentSectionIdsMap.TryGetValue(s.Id, out var set) || set.Count == 0);
            }
            else
            {
                filtered = filtered.Where(s => studentSectionIdsMap.TryGetValue(s.Id, out var set) && set.Contains(classId.Value));
            }
        }

        if (!string.IsNullOrWhiteSpace(gmail))
        {
            filtered = gmail switch
            {
                "verified" => filtered.Where(s => s.UserId.HasValue && userGmails.TryGetValue(s.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail) && g.GmailVerifiedAtUtc.HasValue),
                "unverified" => filtered.Where(s => s.UserId.HasValue && userGmails.TryGetValue(s.UserId.Value, out var g) && !string.IsNullOrWhiteSpace(g.LinkedGmail) && !g.GmailVerifiedAtUtc.HasValue),
                "none" => filtered.Where(s => !s.UserId.HasValue || !userGmails.TryGetValue(s.UserId.Value, out var g) || string.IsNullOrWhiteSpace(g.LinkedGmail)),
                _ => filtered
            };
        }

        var highlightCode = TempData["HighlightStudentCode"] as string;
        filtered = normalizedSort switch
        {
            "unassigned" => filtered
                .OrderByDescending(s => !string.IsNullOrWhiteSpace(highlightCode) && string.Equals(s.StudentCode, highlightCode, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(s => studentMeta.TryGetValue(s.Id, out var m) && m.IsUnassigned)
                .ThenByDescending(s => s.Id),
            "name" => filtered
                .OrderByDescending(s => !string.IsNullOrWhiteSpace(highlightCode) && string.Equals(s.StudentCode, highlightCode, StringComparison.OrdinalIgnoreCase))
                .ThenBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase),
            "code" => filtered
                .OrderByDescending(s => !string.IsNullOrWhiteSpace(highlightCode) && string.Equals(s.StudentCode, highlightCode, StringComparison.OrdinalIgnoreCase))
                .ThenBy(s => StudentCodeSortKey(s.StudentCode)),
            _ => filtered // "newest": mới nhất / vừa thêm lên dòng đầu ngay lập tức!
                .OrderByDescending(s => !string.IsNullOrWhiteSpace(highlightCode) && string.Equals(s.StudentCode, highlightCode, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(s => s.Id)
        };

        var filteredList = filtered.ToList();
        var totalFiltered = filteredList.Count;

        var cohortOptions = studentMeta.Values
            .GroupBy(m => m.CohortLabel)
            .OrderByDescending(g => g.First().CohortYear)
            .Select(g => (Label: g.Key, Count: g.Count()))
            .ToList();
        var facultyOptions = faculties.Values.OrderBy(n => n).ToList();

        var openClassOptions = sections
            .Where(s => !s.Locked && (!terms.TryGetValue(s.TermId, out var t) || !t.Closed))
            .Select(s =>
            {
                var enrolledCnt = enrollments.Count(e => e.ClassSectionId == s.Id);
                var courseName = courses.TryGetValue(s.CourseId, out var c) ? c.Name : "";
                var termName = terms.TryGetValue(s.TermId, out var t) ? t.Name : "";
                return (Id: s.Id, Label: $"{s.SectionCode} — {courseName} ({termName} · {enrolledCnt}/{s.Capacity} SV)", Remaining: Math.Max(0, s.Capacity - enrolledCnt));
            })
            .Where(x => x.Remaining > 0)
            .OrderBy(x => x.Label)
            .ToList();

        // Grouping vs Server-Side Pagination
        var allowedSizes = new[] { 15, 30, 50, 100 };
        var safePageSize = allowedSizes.Contains(pageSize) ? pageSize : 15;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalFiltered / (double)safePageSize));
        var safePage = Math.Clamp(page, 1, totalPages);

        List<Student> pageItems;
        var groupedStudents = new List<(string GroupTitle, string GroupSubtitle, List<Student> Items)>();

        if (normalizedGroup == "cohort")
        {
            pageItems = filteredList;
            var newGroup = filteredList.Where(s => studentMeta[s.Id].IsUnassigned).ToList();
            if (newGroup.Count > 0)
            {
                groupedStudents.Add(("Sinh viên mới / Chờ xếp lớp", $"{newGroup.Count} sinh viên cần xếp vào lớp đầu tiên", newGroup));
            }
            var assignedOnly = filteredList.Where(s => !studentMeta[s.Id].IsUnassigned).ToList();
            foreach (var g in assignedOnly.GroupBy(s => studentMeta[s.Id].CohortLabel).OrderByDescending(g => studentMeta[g.First().Id].CohortYear))
            {
                groupedStudents.Add((g.Key, $"{g.Count()} sinh viên", g.ToList()));
            }
        }
        else if (normalizedGroup == "faculty")
        {
            pageItems = filteredList;
            foreach (var g in filteredList.GroupBy(s => studentMeta[s.Id].FacultyNames.FirstOrDefault() ?? "Chưa phân khoa / Chưa xếp lớp")
                .OrderBy(g => g.Key.StartsWith("Chưa", StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(g => g.Key))
            {
                groupedStudents.Add((g.Key, $"{g.Count()} sinh viên", g.ToList()));
            }
        }
        else if (normalizedGroup == "status")
        {
            pageItems = filteredList;
            var statusOrder = new[]
            {
                (StudentStatus.Active, "Đang học"),
                (StudentStatus.Graduated, "Tốt nghiệp"),
                (StudentStatus.Deferred, "Bảo lưu"),
                (StudentStatus.Suspended, "Đình chỉ"),
                (StudentStatus.Withdrawn, "Thôi học")
            };
            foreach (var (code, label) in statusOrder)
            {
                var bucket = filteredList.Where(s => s.Status == code).ToList();
                if (bucket.Count > 0)
                {
                    groupedStudents.Add((label, $"{bucket.Count} sinh viên", bucket));
                }
            }
        }
        else
        {
            pageItems = filteredList.Skip((safePage - 1) * safePageSize).Take(safePageSize).ToList();
        }

        ViewBag.UserGmails = userGmails;
        ViewBag.StudentMeta = studentMeta;
        ViewBag.ClassOptions = sections;
        ViewBag.OpenClassOptions = openClassOptions;
        ViewBag.CohortOptions = cohortOptions;
        ViewBag.FacultyOptions = facultyOptions;
        ViewBag.GroupedStudents = groupedStudents;
        ViewBag.HighlightStudentCode = highlightCode;

        ViewBag.Tab = normalizedTab;
        ViewBag.Sort = normalizedSort;
        ViewBag.Group = normalizedGroup;
        ViewBag.CohortFilter = cohort ?? string.Empty;
        ViewBag.FacultyFilter = faculty ?? string.Empty;
        ViewBag.ClassFilter = classId;
        ViewBag.Query = q ?? string.Empty;
        ViewBag.StatusFilter = status ?? string.Empty;
        ViewBag.GmailFilter = gmail ?? string.Empty;

        ViewBag.Page = safePage;
        ViewBag.PageSize = safePageSize;
        ViewBag.TotalFilteredCount = totalFiltered;
        ViewBag.TotalPages = totalPages;

        ViewBag.TotalCount = totalCount;
        ViewBag.NewOrUnassignedCount = newOrUnassignedCount;
        ViewBag.ActiveCount = activeCount;
        ViewBag.MultiClassCount = multiClassCount;
        ViewBag.GraduatedCount = graduatedCount;
        ViewBag.DeferredCount = deferredCount;
        ViewBag.SuspendedCount = suspendedCount;
        ViewBag.WithdrawnCount = withdrawnCount;
        ViewBag.InactiveCount = inactiveCount;
        ViewBag.LinkedGmailCount = linkedCount;
        ViewBag.VerifiedGmailCount = verifiedCount;
        return pageItems;
    }

    private async Task PopulateEditGmailInfoAsync(Student student, CancellationToken cancellationToken)
    {
        if (student.UserId.HasValue)
        {
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == student.UserId.Value, cancellationToken);
            ViewBag.LinkedGmail = user?.LinkedGmail ?? string.Empty;
            ViewBag.GmailVerified = user?.IsGmailVerified ?? false;
        }
        else
        {
            ViewBag.LinkedGmail = string.Empty;
            ViewBag.GmailVerified = false;
        }
    }
}
