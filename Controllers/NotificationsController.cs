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
public sealed class NotificationsController(
    IGmailNotificationService notificationService,
    IGmailEmailSender emailSender,
    ApplicationDbContext db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? sectionId = null, int? userId = null, string? gmail = null, CancellationToken cancellationToken = default)
    {
        var form = new SendNotificationForm();
        if (!string.IsNullOrWhiteSpace(gmail))
        {
            form.AudienceType = "custom";
            form.CustomGmail = gmail.Trim();
        }
        else if (userId.HasValue)
        {
            form.AudienceType = "user";
            form.UserId = userId.Value;
        }
        else if (sectionId.HasValue)
        {
            form.AudienceType = "section";
            form.SectionId = sectionId.Value;
        }

        return View(await BuildViewModelAsync(form, null, cancellationToken));
    }

    [HttpGet]
    public IActionResult Send() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(SendNotificationForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(nameof(Index), await BuildViewModelAsync(form, null, cancellationToken));
        }

        var confirmUrl = Url.Action("ConfirmGmail", "Account", null, Request.Scheme);
        var result = await notificationService.SendCustomAnnouncementAsync(User, form, confirmUrl, cancellationToken);
        TempData[result.SentCount > 0 && result.FailedCount == 0 ? "Notice" : "Error"] = result.Summary;
        return View(nameof(Index), await BuildViewModelAsync(form, result, cancellationToken));
    }

    private async Task<NotificationsPageViewModel> BuildViewModelAsync(
        SendNotificationForm form,
        NotificationDispatchResult? dispatchResult,
        CancellationToken cancellationToken)
    {
        var isAdmin = User.IsInRole(UserRoles.Admin);
        var currentUserId = User.GetUserId();
        var smtpSettings = await emailSender.GetSettingsAsync(cancellationToken);

        IQueryable<ClassSection> sectionQuery = db.Set<ClassSection>().AsNoTracking();
        if (!isAdmin && currentUserId.HasValue)
        {
            var instructorId = await db.Instructors.AsNoTracking()
                .Where(i => i.UserId == currentUserId.Value)
                .Select(i => (int?)i.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (instructorId.HasValue)
            {
                var assignedSectionIds = await db.Set<TeachingAssignment>().AsNoTracking()
                    .Where(a => a.InstructorId == instructorId.Value && a.EndedAt == null)
                    .Select(a => a.ClassSectionId)
                    .Distinct()
                    .ToArrayAsync(cancellationToken);
                sectionQuery = sectionQuery.Where(s => Enumerable.Contains(assignedSectionIds, s.Id));
            }
            else
            {
                sectionQuery = sectionQuery.Where(_ => false);
            }
        }

        var sections = await sectionQuery.OrderBy(s => s.SectionCode).ToListAsync(cancellationToken);
        var sectionIds = sections.Select(s => s.Id).ToArray();
        var courseIds = sections.Select(s => s.CourseId).Distinct().ToArray();
        var courses = await db.Courses.AsNoTracking()
            .Where(c => Enumerable.Contains(courseIds, c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var activeEnrollments = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => Enumerable.Contains(sectionIds, e.ClassSectionId) && e.Status == SectionEnrollmentStatus.Active)
            .Select(e => new { e.ClassSectionId, e.StudentId })
            .ToListAsync(cancellationToken);

        var allUsers = await db.Users.AsNoTracking()
            .Where(u => u.IsActive)
            .OrderBy(u => u.FullName)
            .ToListAsync(cancellationToken);

        var userById = allUsers.ToDictionary(u => u.Id);
        var studentUserMap = await db.Students.AsNoTracking()
            .Where(s => s.UserId != null)
            .ToDictionaryAsync(s => s.Id, s => s.UserId!.Value, cancellationToken);

        var sectionOptions = sections.Select(sec =>
        {
            var secStudents = activeEnrollments.Where(e => e.ClassSectionId == sec.Id).Select(e => e.StudentId).Distinct().ToList();
            var gmailCount = secStudents.Count(stId =>
                studentUserMap.TryGetValue(stId, out var uid)
                && userById.TryGetValue(uid, out var u)
                && !string.IsNullOrWhiteSpace(GmailAccountService.ResolveRecoverableGmail(u)));
            return new NotificationSectionOption(
                sec.Id,
                sec.SectionCode,
                courses.TryGetValue(sec.CourseId, out var cname) ? cname : "",
                secStudents.Count,
                gmailCount);
        }).ToList();

        var usersWithGmail = allUsers
            .Where(u => !string.IsNullOrWhiteSpace(GmailAccountService.ResolveRecoverableGmail(u)))
            .Where(u => isAdmin || u.Role == UserRoles.Student)
            .Select(UserSummary.FromEntity)
            .ToList();

        var logs = await emailSender.GetRecentLogsAsync(isAdmin ? null : currentUserId, 25, cancellationToken);

        return new NotificationsPageViewModel
        {
            Form = form,
            IsGmailSmtpLive = smtpSettings.IsConfiguredForLiveDelivery,
            IsAdmin = isAdmin,
            Sections = sectionOptions,
            UsersWithGmail = usersWithGmail,
            RecentLogs = logs,
            LastDispatch = dispatchResult,
            StudentGmailCount = allUsers.Count(u => u.Role == UserRoles.Student && !string.IsNullOrWhiteSpace(GmailAccountService.ResolveRecoverableGmail(u))),
            InstructorGmailCount = allUsers.Count(u => u.Role == UserRoles.Instructor && !string.IsNullOrWhiteSpace(GmailAccountService.ResolveRecoverableGmail(u))),
            UnverifiedGmailCount = allUsers.Count(u => !string.IsNullOrWhiteSpace(u.LinkedGmail) && !u.IsGmailVerified)
        };
    }
}
