using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Constants;

namespace StudentManagement.Application.Models;

public sealed class CreateUserForm
{
    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Họ và tên phải từ 2 đến 120 ký tự.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập email.")]
    [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [StringLength(128, MinimumLength = 6, ErrorMessage = "Mật khẩu phải có ít nhất 6 ký tự.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn vai trò.")]
    public string Role { get; set; } = UserRoles.Student;
}

public sealed class UsersIndexViewModel
{
    public IReadOnlyList<UserSummary> Users { get; init; } = [];
    public IReadOnlyList<string> AvailableRoles { get; init; } = [];
    public CreateUserForm Form { get; init; } = new();
    public int CurrentUserId { get; init; }
}
