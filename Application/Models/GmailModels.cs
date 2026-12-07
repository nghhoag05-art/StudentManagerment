using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed record GmailValidationResult(
    bool IsValid,
    string NormalizedGmail,
    string CanonicalGmail,
    string Message);

public sealed class GmailCheckResult
{
    public string Input { get; init; } = string.Empty;
    public string? AccountEmailInput { get; init; }
    public bool IsFormatValid { get; init; }
    public string FormatMessage { get; init; } = string.Empty;
    public string? NormalizedGmail { get; init; }
    public bool? MailServerReachable { get; init; }
    public string? MailServerMessage { get; init; }
    public bool AccountFound { get; init; }
    public string? MatchedRole { get; init; }
    public string? MaskedAccountEmail { get; init; }
    public string? MaskedLinkedGmail { get; init; }
    public bool IsAccountActive { get; init; }
    public bool IsGmailLinked { get; init; }
    public bool IsGmailVerified { get; init; }
    public DateTime? GmailVerifiedAtUtc { get; init; }
    public bool CanRecoverPassword { get; init; }
    public bool? PairMatchesAccount { get; init; }
    public string SummaryMessage { get; init; } = string.Empty;
}

public sealed record GmailOperationResult(
    bool Succeeded,
    string Message,
    string? MaskedTargetGmail = null,
    string? DeliveryMode = null,
    string? DevPreviewCode = null,
    DateTime? ExpiresAtUtc = null);

public sealed record EmailSendOutcome(
    bool Succeeded,
    string DeliveryMode,
    string Message,
    string? DevPreviewCode = null);

public sealed class GmailSmtpSettingsModel
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string SenderEmail { get; set; } = string.Empty;
    public string SenderName { get; set; } = "Campus Học vụ";
    public bool HasAppPassword { get; set; }
    public bool IsConfiguredForLiveDelivery => Enabled && !string.IsNullOrWhiteSpace(SenderEmail) && HasAppPassword;
    public string ConfigurationSource { get; set; } = "Chưa cấu hình";
}

public sealed class ForgotPasswordForm
{
    [Required(ErrorMessage = "Vui lòng nhập email tài khoản hoặc địa chỉ Gmail đã liên kết.")]
    [EmailAddress(ErrorMessage = "Địa chỉ email không đúng định dạng.")]
    [StringLength(256)]
    public string AccountOrGmail { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Gmail xác nhận không đúng định dạng.")]
    [StringLength(256)]
    public string? ConfirmGmail { get; set; }
}

public sealed record RegistrationOtpStartResult(
    bool Succeeded,
    string Message,
    string? PendingToken = null,
    string? MaskedGmail = null,
    string? DeliveryMode = null,
    string? DevPreviewCode = null);

public sealed record RegistrationCompleteResult(
    bool Succeeded,
    string Message,
    string? StudentCode = null,
    string? Email = null);

public sealed record AdminProfileCreateRequest(
    string Role,
    string? ProfileCode,
    string FullName,
    string Gmail,
    string InitialPassword,
    string? PhoneNumber = null,
    DateTime? EnrolledOn = null,
    string? Department = null);

public sealed class AdminPendingCreationViewModel
{
    public string PendingToken { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? ProfileCode { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string MaskedGmail { get; set; } = string.Empty;
    public string DetailSummary { get; set; } = string.Empty;
    public string? NoticeMessage { get; set; }
}

public sealed class ResetPasswordForm
{
    [Required(ErrorMessage = "Vui lòng nhập email tài khoản hoặc Gmail.")]
    [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    [StringLength(256)]
    public string AccountOrGmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mã xác thực 6 chữ số từ Gmail.")]
    [StringLength(12, MinimumLength = 6, ErrorMessage = "Mã xác thực gồm 6 chữ số.")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới.")]
    [StringLength(128, MinimumLength = 6, ErrorMessage = "Mật khẩu mới phải từ 6 đến 128 ký tự.")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu mới.")]
    [Compare(nameof(NewPassword), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public sealed class CheckGmailForm
{
    [Required(ErrorMessage = "Vui lòng nhập địa chỉ Gmail cần kiểm tra.")]
    [StringLength(256)]
    public string Gmail { get; set; } = string.Empty;

    [StringLength(256)]
    public string? AccountEmail { get; set; }

    public bool CheckMailServer { get; set; } = true;
}

public sealed class NotificationPreferences
{
    public bool WelcomeAndVerify { get; set; } = true;
    public bool Enrollment { get; set; } = true;
    public bool Attendance { get; set; } = true;
    public bool GradePublished { get; set; } = true;
    public bool ScheduleAndExam { get; set; } = true;
    public bool AcademicRequest { get; set; } = true;
    public bool SecurityAlerts { get; set; } = true;
}

public sealed class GmailSettingsViewModel
{
    public required GmailSmtpSettingsModel Settings { get; init; }
    public NotificationPreferences Notifications { get; init; } = new();
    public IReadOnlyList<EmailDeliveryLog> RecentLogs { get; init; } = [];
    public int TotalUsers { get; init; }
    public int LinkedGmailUsers { get; init; }
    public int VerifiedGmailUsers { get; init; }
    public bool IsDevelopment { get; init; }
}

public sealed class SendNotificationForm
{
    [Required(ErrorMessage = "Vui lòng chọn đối tượng nhận thông báo.")]
    public string AudienceType { get; set; } = "section";

    public int? SectionId { get; set; }

    public int? UserId { get; set; }

    [StringLength(256)]
    public string? CustomGmail { get; set; }

    public bool VerifiedOnly { get; set; }

    public bool IncludeVerificationLink { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tiêu đề thông báo.")]
    [StringLength(160, MinimumLength = 3, ErrorMessage = "Tiêu đề cần từ 3 đến 160 ký tự.")]
    public string Subject { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập nội dung thông báo.")]
    [StringLength(4000, MinimumLength = 5, ErrorMessage = "Nội dung cần từ 5 đến 4000 ký tự.")]
    public string Message { get; set; } = string.Empty;
}

public sealed record NotificationDispatchResult(
    bool Succeeded,
    int TotalRecipients,
    int SentCount,
    int FailedCount,
    int SkippedNoGmailCount,
    string Summary,
    IReadOnlyList<string> Details);

public sealed class NotificationsPageViewModel
{
    public SendNotificationForm Form { get; init; } = new();
    public bool IsGmailSmtpLive { get; init; }
    public bool IsAdmin { get; init; }
    public IReadOnlyList<NotificationSectionOption> Sections { get; init; } = [];
    public IReadOnlyList<UserSummary> UsersWithGmail { get; init; } = [];
    public IReadOnlyList<EmailDeliveryLog> RecentLogs { get; init; } = [];
    public NotificationDispatchResult? LastDispatch { get; init; }
    public int StudentGmailCount { get; init; }
    public int InstructorGmailCount { get; init; }
    public int UnverifiedGmailCount { get; init; }
}

public sealed record NotificationSectionOption(int Id, string SectionCode, string CourseName, int ActiveStudents, int GmailStudents);
