using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Controllers;

[ProtectedRoute]
[Authorize(Policy = AppPolicies.ManageUsersAndRoles)]
public sealed class SettingsController(
    IGmailEmailSender emailSender,
    IGmailAccountService gmailService,
    IGmailNotificationService notificationService,
    ApplicationDbContext db,
    IHostEnvironment environment) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Gmail(CancellationToken cancellationToken)
    {
        var settings = await emailSender.GetSettingsAsync(cancellationToken);
        var notifications = await notificationService.GetPreferencesAsync(cancellationToken);
        var logs = await emailSender.GetRecentLogsAsync(userId: null, take: 30, cancellationToken);
        var totalUsers = await db.Users.CountAsync(cancellationToken);
        var linkedUsers = await db.Users.CountAsync(u => u.LinkedGmail != null, cancellationToken);
        var verifiedUsers = await db.Users.CountAsync(u => u.LinkedGmail != null && u.GmailVerifiedAtUtc != null, cancellationToken);

        return View(new GmailSettingsViewModel
        {
            Settings = settings,
            Notifications = notifications,
            RecentLogs = logs,
            TotalUsers = totalUsers,
            LinkedGmailUsers = linkedUsers,
            VerifiedGmailUsers = verifiedUsers,
            IsDevelopment = environment.IsDevelopment()
        });
    }

    [HttpGet]
    public IActionResult SaveGmail() => RedirectToAction(nameof(Gmail));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveGmail(
        bool enabled,
        string? senderEmail,
        string? senderName,
        string? appPassword,
        bool clearAppPassword,
        CancellationToken cancellationToken)
    {
        var (succeeded, message) = await emailSender.SaveSettingsAsync(
            enabled,
            senderEmail ?? string.Empty,
            senderName ?? "Campus Học vụ",
            appPassword,
            clearAppPassword,
            cancellationToken);

        TempData[succeeded ? "Notice" : "Error"] = message;
        return RedirectToAction(nameof(Gmail));
    }

    [HttpGet]
    public IActionResult SaveNotifications() => RedirectToAction(nameof(Gmail));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveNotifications(NotificationPreferences preferences, CancellationToken cancellationToken)
    {
        await notificationService.SavePreferencesAsync(preferences, cancellationToken);
        TempData["Notice"] = "Đã lưu cấu hình thông báo Gmail tự động.";
        return RedirectToAction(nameof(Gmail));
    }

    [HttpGet]
    public IActionResult TestGmail() => RedirectToAction(nameof(Gmail));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TestGmail(string testRecipientGmail, CancellationToken cancellationToken)
    {
        var adminId = User.GetUserId();
        if (adminId is null)
        {
            return Challenge();
        }

        var result = await gmailService.SendTestEmailAsync(testRecipientGmail, adminId.Value, cancellationToken);
        TempData[result.Succeeded ? "Notice" : "Error"] = result.Message;
        return RedirectToAction(nameof(Gmail));
    }
}
