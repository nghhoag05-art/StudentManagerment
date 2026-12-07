using StudentManagement.Application.Models;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Services;

public interface IGmailEmailSender
{
    Task<GmailSmtpSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<(bool Succeeded, string Message)> SaveSettingsAsync(
        bool enabled,
        string senderEmail,
        string senderName,
        string? appPassword,
        bool clearAppPassword,
        CancellationToken cancellationToken = default);

    Task<EmailSendOutcome> SendAsync(
        int? userId,
        string recipientGmail,
        string purpose,
        string subject,
        string plainTextBody,
        string htmlBody,
        string? otpForDevPreview = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EmailDeliveryLog>> GetRecentLogsAsync(
        int? userId = null,
        int take = 30,
        CancellationToken cancellationToken = default);
}
