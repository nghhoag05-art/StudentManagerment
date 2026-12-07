using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed class LoginForm
{
    [Required(ErrorMessage = "Vui lòng nhập email.")]
    [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [StringLength(128)]
    public string Password { get; set; } = string.Empty;
}

public sealed class RegisterForm
{
    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Họ và tên phải từ 2 đến 120 ký tự.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập địa chỉ Gmail (@gmail.com).")]
    [EmailAddress(ErrorMessage = "Địa chỉ Gmail không đúng định dạng.")]
    [StringLength(160)]
    public string Email { get; set; } = string.Empty;

    [StringLength(30, ErrorMessage = "Số điện thoại tối đa 30 ký tự.")]
    public string? PhoneNumber { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [StringLength(128, MinimumLength = 6, ErrorMessage = "Mật khẩu phải có ít nhất 6 ký tự.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu.")]
    [Compare(nameof(Password), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    public string? Role { get; set; }
}

public sealed class VerifyRegistrationForm
{
    [Required]
    public string PendingToken { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string MaskedGmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mã xác thực 6 chữ số đã gửi về Gmail.")]
    [StringLength(12, MinimumLength = 6, ErrorMessage = "Mã xác thực gồm đúng 6 chữ số.")]
    public string Code { get; set; } = string.Empty;
}

public sealed class ProfileViewModel
{
    public required UserSummary User { get; init; }
    public RoleSummary? RoleDefinition { get; init; }
    public Student? LinkedStudent { get; init; }
    public Instructor? LinkedInstructor { get; init; }
    public IReadOnlyList<EnrollmentSummary> EnrolledCourses { get; init; } = [];
    public IReadOnlyList<Course> AssignedCourses { get; init; } = [];
    public IReadOnlyList<EmailDeliveryLog> RecentGmailLogs { get; init; } = [];
    public bool IsGmailSmtpLive { get; init; }
    public bool IsDevelopment { get; init; }
}
