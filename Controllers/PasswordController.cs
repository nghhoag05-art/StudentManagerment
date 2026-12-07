using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Repositories;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ProtectedRoute]
public sealed class PasswordController(
    IUserRepository users,
    IPasswordHasher hasher,
    IGmailNotificationService notifications) : Controller
{
    [HttpGet]
    public IActionResult Change() => View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Change(string currentPassword, string newPassword, string? confirmPassword = null, CancellationToken cancellationToken = default)
    {
        if (confirmPassword is not null && !string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            ModelState.AddModelError(string.Empty, "Mật khẩu xác nhận không khớp với mật khẩu mới.");
            return View();
        }

        if (!await UpdateAsync(currentPassword, newPassword, cancellationToken))
        {
            ModelState.AddModelError(string.Empty, "Kiểm tra mật khẩu hiện tại và mật khẩu mới (6–128 ký tự, khác mật khẩu cũ).");
            return View();
        }

        Response.Cookies.Delete(AuthConstants.JwtCookieName, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            Path = "/"
        });
        TempData["Notice"] = "Đổi mật khẩu thành công. Vui lòng đăng nhập lại bằng mật khẩu mới.";
        return RedirectToAction("Login", "Account");
    }

    [HttpPost("/api/account/password")]
    public async Task<IActionResult> ChangeApi([FromBody] PasswordChange? input, CancellationToken cancellationToken = default) =>
        input != null && await UpdateAsync(input.CurrentPassword, input.NewPassword, cancellationToken) ? NoContent() : BadRequest();

    private async Task<bool> UpdateAsync(string? current, string? replacement, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return false;
        }

        var user = await users.GetByIdAsync(userId.Value, cancellationToken);
        if (user == null || current == null || replacement == null || replacement.Length is < 6 or > 128 || replacement == current || !hasher.Verify(current, user.PasswordHash))
        {
            return false;
        }

        user.PasswordHash = hasher.Hash(replacement);
        user.MustChangePassword = false;
        await users.UpdateAsync(user, cancellationToken);
        await notifications.NotifyPasswordChangedAsync(user.Id, cancellationToken);
        return true;
    }
}

public sealed record PasswordChange(string CurrentPassword, string NewPassword);
