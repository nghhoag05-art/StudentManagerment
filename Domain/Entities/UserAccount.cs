using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Constants;

namespace StudentManagement.Domain.Entities;

public sealed class UserAccount
{
    public int Id { get; set; }

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    [Required, StringLength(32)]
    public string Role { get; set; } = UserRoles.Student;

    public bool MustChangePassword {get;set;}
    public bool IsActive { get; set; } = true;

    public string TokenVersion { get; set; } = string.Empty;

    [EmailAddress, StringLength(256)]
    public string? LinkedGmail { get; set; }

    public DateTime? GmailVerifiedAtUtc { get; set; }

    public bool IsGmailVerified => !string.IsNullOrWhiteSpace(LinkedGmail) && GmailVerifiedAtUtc.HasValue;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
