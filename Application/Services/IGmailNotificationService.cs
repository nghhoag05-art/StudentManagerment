using System.Security.Claims;
using StudentManagement.Application.Models;

namespace StudentManagement.Application.Services;

public interface IGmailNotificationService
{
    Task<NotificationPreferences> GetPreferencesAsync(CancellationToken cancellationToken = default);

    Task SavePreferencesAsync(NotificationPreferences preferences, CancellationToken cancellationToken = default);

    Task<bool> NotifyAccountCreatedAsync(
        int userId,
        string? profileCode,
        string roleLabel,
        string? confirmEndpointUrl,
        CancellationToken cancellationToken = default);

    Task NotifyEnrollmentAsync(
        int sectionId,
        int studentId,
        string? note,
        CancellationToken cancellationToken = default);

    Task NotifyAttendanceAsync(
        int sectionId,
        int sessionId,
        int studentId,
        string status,
        string? note,
        bool isEdit,
        CancellationToken cancellationToken = default);

    Task NotifyGradesPublishedAsync(
        int sectionId,
        int studentId,
        CancellationToken cancellationToken = default);

    Task NotifyExamScheduledAsync(
        int sectionId,
        DateOnly day,
        TimeOnly from,
        TimeOnly until,
        string room,
        string? note,
        CancellationToken cancellationToken = default);

    Task NotifySessionStatusChangedAsync(
        int sectionId,
        int sessionId,
        string newStatus,
        string reason,
        CancellationToken cancellationToken = default);

    Task NotifyAcademicRequestCreatedAsync(
        int sectionId,
        int requesterUserId,
        string kind,
        string reason,
        CancellationToken cancellationToken = default);

    Task NotifyAcademicRequestUpdatedAsync(
        int requestId,
        string action,
        string reply,
        CancellationToken cancellationToken = default);

    Task NotifyPasswordChangedAsync(int userId, CancellationToken cancellationToken = default);

    Task NotifyAccountStatusChangedAsync(int userId, bool isActive, CancellationToken cancellationToken = default);

    Task<NotificationDispatchResult> SendCustomAnnouncementAsync(
        ClaimsPrincipal actor,
        SendNotificationForm form,
        string? confirmEndpointUrl,
        CancellationToken cancellationToken = default);
}
