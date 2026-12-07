using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Auth;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Controllers;

[ProtectedRoute]
public sealed class AcademicController(
    AcademicPortalService service,
    AcademicProgressionService progression,
    ApplicationDbContext db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        DateOnly? week,
        int? term,
        int? section,
        int? instructor,
        int? student,
        string? status,
        int? course,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var portal = await service.Read(User, week, term, section, instructor, student, status, course);
            if (portal.MyStudentId.HasValue)
            {
                var myReport = await progression.GetStudentReportAsync(portal.MyStudentId.Value, cancellationToken);
                ViewBag.ProgressionReports = myReport is null ? Array.Empty<StudentProgressionReport>() : [myReport];
            }
            else if (portal.Staff)
            {
                var allReports = await progression.GetAllReportsAsync(cancellationToken);
                ViewBag.ProgressionReports = allReports
                    .Where(r => r.PassedCourses.Count > 0 || r.UnresolvedFailedCourses.Count > 0 || r.AcceleratedClassCodes.Count > 0)
                    .OrderByDescending(r => r.ProgressionState == "HeldBack")
                    .ThenBy(r => r.StudentCode)
                    .ToList();
            }
            else
            {
                ViewBag.ProgressionReports = Array.Empty<StudentProgressionReport>();
            }

            var actorIds = portal.History.Select(h => h.ActorId)
                .Concat(portal.Requests.Select(r => r.UserId))
                .Distinct()
                .ToArray();
            if (actorIds.Length > 0)
            {
                var actorUsers = await db.Users.AsNoTracking()
                    .Where(u => Enumerable.Contains(actorIds, u.Id))
                    .Select(u => new { u.Id, u.FullName, u.Role })
                    .ToListAsync(cancellationToken);
                ViewBag.ActorNames = actorUsers.ToDictionary(
                    u => u.Id,
                    u => $"{u.FullName} ({(u.Role == "Admin" ? "Phòng đào tạo" : u.Role == "Instructor" ? "Giảng viên" : "Sinh viên")})");
            }
            else
            {
                ViewBag.ActorNames = new Dictionary<int, string>();
            }

            if (portal.Staff)
            {
                var openSectionIds = portal.Sections.Where(s => !s.Locked).Select(s => s.Id).ToArray();
                ViewBag.OpenSchedules = await db.Set<Schedule>().AsNoTracking()
                    .Where(sc => Enumerable.Contains(openSectionIds, sc.SectionId))
                    .OrderBy(sc => (sc.Weekday + 6) % 7)
                    .ThenBy(sc => sc.From)
                    .ToListAsync(cancellationToken);
                ViewBag.RoomCodes = await db.Set<Room>().AsNoTracking()
                    .OrderBy(r => r.Code)
                    .Select(r => r.Code)
                    .ToListAsync(cancellationToken);
            }
            else
            {
                ViewBag.OpenSchedules = Array.Empty<Domain.Entities.Schedule>();
                ViewBag.RoomCodes = Array.Empty<string>();
            }

            ViewBag.VietnamNow = AcademicPortalService.CurrentVietnamTime();
            return View(portal);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet]
    public IActionResult Save() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(AcademicCommand command, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Kiểm tra định dạng các trường.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await service.Apply(User, command, cancellationToken);
            TempData["Notice"] = "Đã lưu thay đổi thành công.";
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException e)
        {
            TempData["Error"] = e.Message;
        }
        catch (EnrollmentConflictException e)
        {
            TempData["Error"] = e.Message;
        }
        catch (SqliteWriteConflictException e)
        {
            TempData["Error"] = e.Message;
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "Dữ liệu đã tồn tại hoặc không còn hợp lệ.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult SaveClassAttendance() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveClassAttendance(
        int sectionId,
        int sessionId,
        Dictionary<int, string>? statuses,
        Dictionary<int, string>? notes,
        CancellationToken cancellationToken = default)
    {
        if (statuses is null || statuses.Count == 0)
        {
            TempData["Error"] = "Không có sinh viên nào được chọn để điểm danh.";
            return Redirect($"{Url.Action(nameof(Index))}#diem-danh-gv");
        }

        var payload = new Dictionary<int, (string Status, string Note)>();
        foreach (var (studentId, st) in statuses)
        {
            var note = notes != null && notes.TryGetValue(studentId, out var n) ? n : string.Empty;
            payload[studentId] = (st, note);
        }

        try
        {
            var count = await service.SaveClassAttendanceAsync(User, sectionId, sessionId, payload, cancellationToken);
            TempData["Notice"] = count > 0
                ? $"Đã lưu điểm danh đúng giờ cho {count} sinh viên."
                : "Không có thay đổi điểm danh mới.";
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException e)
        {
            TempData["Error"] = e.Message;
        }
        catch (SqliteWriteConflictException e)
        {
            TempData["Error"] = e.Message;
        }

        return Redirect($"{Url.Action(nameof(Index))}#diem-danh-gv");
    }
}

[ApiController, ProtectedRoute, Route("api/academic")]
public sealed class AcademicApiController(AcademicPortalService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(DateOnly? week, int? term, int? section, int? instructor, int? student, string? status, int? course)
    {
        try { return Ok(await service.Read(User, week, term, section, instructor, student, status, course)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpPost]
    public async Task<IActionResult> Save(AcademicCommand command, CancellationToken cancellationToken = default)
    {
        try { await service.Apply(User, command, cancellationToken); return NoContent(); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException e) { return BadRequest(new { message = e.Message }); }
        catch (EnrollmentConflictException e) { return Conflict(new { message = e.Message }); }
        catch (SqliteWriteConflictException e) { return Conflict(new { message = e.Message }); }
        catch (DbUpdateException) { return Conflict(new { message = "Dữ liệu trùng hoặc không hợp lệ." }); }
    }
}
