using System.ComponentModel.DataAnnotations;

namespace StudentManagement.Domain.Entities;

public static class EmailVerificationPurpose
{
    public const string LinkGmail = "LinkGmail";
    public const string PasswordReset = "PasswordReset";
}

public static class EmailDeliveryMode
{
    public const string GmailSmtp = "GmailSmtp";
    public const string DevPreview = "DevPreview";
    public const string Failed = "Failed";
}

public sealed class EmailVerificationCode
{
    public int Id { get; set; }

    public int UserId { get; set; }

    [Required, EmailAddress, StringLength(256)]
    public string TargetGmail { get; set; } = string.Empty;

    [Required, StringLength(32)]
    public string Purpose { get; set; } = EmailVerificationPurpose.LinkGmail;

    [Required, StringLength(128)]
    public string CodeHash { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime ExpiresAtUtc { get; set; }

    public DateTime? UsedAtUtc { get; set; }

    public int FailedAttempts { get; set; }
}

public sealed class EmailDeliveryLog
{
    public int Id { get; set; }

    public int? UserId { get; set; }

    [Required, StringLength(256)]
    public string RecipientGmail { get; set; } = string.Empty;

    [Required, StringLength(32)]
    public string Purpose { get; set; } = string.Empty;

    [Required, StringLength(200)]
    public string Subject { get; set; } = string.Empty;

    [Required, StringLength(1000)]
    public string BodyPreview { get; set; } = string.Empty;

    [Required, StringLength(32)]
    public string DeliveryMode { get; set; } = EmailDeliveryMode.DevPreview;

    [StringLength(500)]
    public string? ErrorMessage { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
