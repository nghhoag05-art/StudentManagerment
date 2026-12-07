using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Infrastructure.Email;

public sealed class GmailEmailSender(
    ApplicationDbContext db,
    IOptionsMonitor<GmailSmtpOptions> optionsMonitor,
    IDataProtectionProvider dataProtectionProvider,
    IHostEnvironment environment,
    ILogger<GmailEmailSender> logger) : IGmailEmailSender
{
    private const string KeyEnabled = "GmailSmtp.Enabled";
    private const string KeySenderEmail = "GmailSmtp.SenderEmail";
    private const string KeySenderName = "GmailSmtp.SenderName";
    private const string KeyAppPasswordProtected = "GmailSmtp.AppPasswordProtected";
    private const string ProtectorPurpose = "Campus.GmailSmtp.AppPassword.v1";

    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);

    public async Task<GmailSmtpSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var (settings, _) = await ResolveEffectiveConfigAsync(cancellationToken);
        return settings;
    }

    public async Task<(bool Succeeded, string Message)> SaveSettingsAsync(
        bool enabled,
        string senderEmail,
        string senderName,
        string? appPassword,
        bool clearAppPassword,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = (senderEmail ?? string.Empty).Trim().ToLowerInvariant();
        var trimmedName = string.IsNullOrWhiteSpace(senderName) ? "Campus Học vụ" : senderName.Trim();
        if (trimmedName.Length > 100)
        {
            trimmedName = trimmedName[..100];
        }

        if (enabled || !string.IsNullOrWhiteSpace(normalizedEmail))
        {
            var validation = GmailAddressValidator.Validate(normalizedEmail);
            if (!validation.IsValid)
            {
                return (false, $"Email gửi đi không hợp lệ: {validation.Message}");
            }

            normalizedEmail = validation.NormalizedGmail;
        }

        var cleanedPassword = string.IsNullOrWhiteSpace(appPassword)
            ? null
            : new string(appPassword.Where(ch => !char.IsWhiteSpace(ch)).ToArray());

        if (cleanedPassword is not null && cleanedPassword.Length is < 8 or > 64)
        {
            return (false, "Mật khẩu ứng dụng Google (App Password) cần từ 8 đến 64 ký tự (thường là 16 ký tự).");
        }

        var existingKeys = new[] { KeyEnabled, KeySenderEmail, KeySenderName, KeyAppPasswordProtected };
        var stored = await db.Set<PortalSetting>()
            .Where(x => Enumerable.Contains(existingKeys, x.Key))
            .ToDictionaryAsync(x => x.Key, cancellationToken);

        var hasStoredPassword = !clearAppPassword && (cleanedPassword is not null
            || (stored.TryGetValue(KeyAppPasswordProtected, out var existingPwd) && !string.IsNullOrWhiteSpace(existingPwd.Value))
            || !string.IsNullOrWhiteSpace(optionsMonitor.CurrentValue.AppPassword));

        if (enabled && (string.IsNullOrWhiteSpace(normalizedEmail) || !hasStoredPassword))
        {
            return (false, "Để bật gửi Gmail SMTP thật, vui lòng nhập địa chỉ Gmail gửi đi và Mật khẩu ứng dụng Google (App Password).");
        }

        UpsertSetting(stored, KeyEnabled, enabled ? "true" : "false");
        UpsertSetting(stored, KeySenderEmail, normalizedEmail);
        UpsertSetting(stored, KeySenderName, trimmedName);

        if (clearAppPassword)
        {
            UpsertSetting(stored, KeyAppPasswordProtected, string.Empty);
        }
        else if (cleanedPassword is not null)
        {
            UpsertSetting(stored, KeyAppPasswordProtected, _protector.Protect(cleanedPassword));
        }

        await db.SaveChangesAsync(cancellationToken);
        return (true, enabled
            ? $"Đã lưu cấu hình Gmail SMTP thật ({normalizedEmail}). Bạn có thể gửi email kiểm tra ngay bên dưới."
            : "Đã lưu cấu hình Gmail SMTP (đang ở chế độ tắt — dùng hộp thư thử nghiệm khi phát triển).");
    }

    public async Task<EmailSendOutcome> SendAsync(
        int? userId,
        string recipientGmail,
        string purpose,
        string subject,
        string plainTextBody,
        string htmlBody,
        string? otpForDevPreview = null,
        CancellationToken cancellationToken = default)
    {
        var (settings, appPassword) = await ResolveEffectiveConfigAsync(cancellationToken);
        var preview = Truncate(plainTextBody, 950);

        if (!settings.IsConfiguredForLiveDelivery || string.IsNullOrWhiteSpace(appPassword))
        {
            if (environment.IsDevelopment())
            {
                await RecordLogAsync(userId, recipientGmail, purpose, subject, preview, EmailDeliveryMode.DevPreview, null, cancellationToken);
                logger.LogInformation("[Gmail DevPreview] To={Recipient} Purpose={Purpose} Subject={Subject}", recipientGmail, purpose, subject);
                return new EmailSendOutcome(
                    true,
                    EmailDeliveryMode.DevPreview,
                    "Chưa bật Gmail SMTP thật nên hệ thống hiển thị mã thử nghiệm ở môi trường Development. Quản trị viên có thể bật gửi Gmail thật tại mục Cài đặt Gmail.",
                    otpForDevPreview);
            }

            const string notConfiguredError = "Hệ thống chưa cấu hình máy chủ Gmail SMTP. Vui lòng liên hệ quản trị viên.";
            await RecordLogAsync(userId, recipientGmail, purpose, subject, preview, EmailDeliveryMode.Failed, notConfiguredError, cancellationToken);
            return new EmailSendOutcome(false, EmailDeliveryMode.Failed, notConfiguredError);
        }

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(settings.SenderEmail, settings.SenderName, Encoding.UTF8),
                Subject = subject,
                SubjectEncoding = Encoding.UTF8,
                BodyEncoding = Encoding.UTF8,
                Body = plainTextBody,
                IsBodyHtml = false
            };
            message.To.Add(new MailAddress(recipientGmail));
            message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(htmlBody, Encoding.UTF8, MediaTypeNames.Text.Html));

            using var smtp = new SmtpClient(settings.Host, settings.Port)
            {
                EnableSsl = settings.UseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(settings.SenderEmail, appPassword),
                Timeout = 15000
            };

            await smtp.SendMailAsync(message, cancellationToken);
            await RecordLogAsync(userId, recipientGmail, purpose, subject, preview, EmailDeliveryMode.GmailSmtp, null, cancellationToken);
            logger.LogInformation("[Gmail SMTP] Sent email to {Recipient} ({Purpose})", recipientGmail, purpose);
            return new EmailSendOutcome(
                true,
                EmailDeliveryMode.GmailSmtp,
                $"Đã gửi email trực tiếp qua Gmail SMTP tới {GmailAddressValidator.MaskEmail(recipientGmail)}.");
        }
        catch (Exception ex)
        {
            var diagnostic = ex switch
            {
                SmtpException smtpEx when smtpEx.StatusCode == SmtpStatusCode.MustIssueStartTlsFirst
                    => "Máy chủ Gmail yêu cầu kết nối bảo mật STARTTLS (cổng 587).",
                SmtpException smtpEx when smtpEx.Message.Contains("5.7.8", StringComparison.OrdinalIgnoreCase)
                                       || smtpEx.Message.Contains("Username and Password not accepted", StringComparison.OrdinalIgnoreCase)
                    => "Gmail từ chối đăng nhập SMTP. Hãy kiểm tra đúng địa chỉ Gmail và Mật khẩu ứng dụng Google (App Password 16 ký tự, không phải mật khẩu đăng nhập thường).",
                SmtpException smtpEx => $"Lỗi gửi Gmail SMTP: {smtpEx.Message}",
                _ => $"Không kết nối được tới máy chủ Gmail: {ex.Message}"
            };

            logger.LogWarning(ex, "[Gmail SMTP] Failed sending email to {Recipient} ({Purpose})", recipientGmail, purpose);
            await RecordLogAsync(userId, recipientGmail, purpose, subject, preview, EmailDeliveryMode.Failed, Truncate(diagnostic, 490), cancellationToken);
            return new EmailSendOutcome(false, EmailDeliveryMode.Failed, diagnostic);
        }
    }

    public async Task<IReadOnlyList<EmailDeliveryLog>> GetRecentLogsAsync(
        int? userId = null,
        int take = 30,
        CancellationToken cancellationToken = default)
    {
        var query = db.EmailDeliveryLogs.AsNoTracking();
        if (userId.HasValue)
        {
            query = query.Where(x => x.UserId == userId.Value);
        }

        return await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(Math.Clamp(take, 1, 100))
            .ToListAsync(cancellationToken);
    }

    private async Task<(GmailSmtpSettingsModel Settings, string AppPassword)> ResolveEffectiveConfigAsync(CancellationToken cancellationToken)
    {
        var fileOptions = optionsMonitor.CurrentValue;
        var keys = new[] { KeyEnabled, KeySenderEmail, KeySenderName, KeyAppPasswordProtected };
        var stored = await db.Set<PortalSetting>()
            .AsNoTracking()
            .Where(x => Enumerable.Contains(keys, x.Key))
            .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);

        var hasDbOverride = stored.Count > 0;
        var enabled = stored.TryGetValue(KeyEnabled, out var enabledRaw)
            ? string.Equals(enabledRaw, "true", StringComparison.OrdinalIgnoreCase)
            : fileOptions.Enabled;

        var senderEmail = stored.TryGetValue(KeySenderEmail, out var dbSender) && !string.IsNullOrWhiteSpace(dbSender)
            ? dbSender.Trim().ToLowerInvariant()
            : (fileOptions.SenderEmail ?? string.Empty).Trim().ToLowerInvariant();

        var senderName = stored.TryGetValue(KeySenderName, out var dbName) && !string.IsNullOrWhiteSpace(dbName)
            ? dbName.Trim()
            : string.IsNullOrWhiteSpace(fileOptions.SenderName) ? "Campus Học vụ" : fileOptions.SenderName.Trim();

        var resolvedPassword = string.Empty;
        if (stored.TryGetValue(KeyAppPasswordProtected, out var protectedValue) && !string.IsNullOrWhiteSpace(protectedValue))
        {
            try
            {
                resolvedPassword = _protector.Unprotect(protectedValue);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Không thể giải mã mật khẩu ứng dụng Gmail SMTP đã lưu. Cần nhập lại trong Cài đặt Gmail.");
                resolvedPassword = string.Empty;
            }
        }
        else if (!hasDbOverride && !string.IsNullOrWhiteSpace(fileOptions.AppPassword))
        {
            resolvedPassword = new string(fileOptions.AppPassword.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
        }

        var source = !enabled && string.IsNullOrWhiteSpace(senderEmail) && string.IsNullOrWhiteSpace(resolvedPassword)
            ? "Chưa cấu hình"
            : hasDbOverride
                ? "Cài đặt trên web (đã mã hóa)"
                : "appsettings.json / biến môi trường";

        var model = new GmailSmtpSettingsModel
        {
            Enabled = enabled,
            Host = string.IsNullOrWhiteSpace(fileOptions.Host) ? "smtp.gmail.com" : fileOptions.Host,
            Port = fileOptions.Port > 0 ? fileOptions.Port : 587,
            UseSsl = fileOptions.UseSsl,
            SenderEmail = senderEmail,
            SenderName = senderName,
            HasAppPassword = !string.IsNullOrWhiteSpace(resolvedPassword),
            ConfigurationSource = source
        };

        return (model, resolvedPassword);
    }

    private void UpsertSetting(Dictionary<string, PortalSetting> existing, string key, string value)
    {
        if (existing.TryGetValue(key, out var entity))
        {
            entity.Value = value;
        }
        else
        {
            db.Set<PortalSetting>().Add(new PortalSetting { Key = key, Value = value });
        }
    }

    private async Task RecordLogAsync(
        int? userId,
        string recipientGmail,
        string purpose,
        string subject,
        string preview,
        string mode,
        string? errorMessage,
        CancellationToken cancellationToken)
    {
        db.EmailDeliveryLogs.Add(new EmailDeliveryLog
        {
            UserId = userId,
            RecipientGmail = recipientGmail,
            Purpose = purpose,
            Subject = Truncate(subject, 195),
            BodyPreview = Truncate(preview, 980),
            DeliveryMode = mode,
            ErrorMessage = errorMessage,
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..maxLength];
}
