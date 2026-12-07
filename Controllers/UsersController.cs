using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ProtectedRoute]
[Authorize(Policy = AppPolicies.ManageUsersAndRoles)]
public sealed class UsersController(
    IUserService userService,
    IRoleService roleService,
    IGmailAccountService gmailService,
    IGmailNotificationService notifications) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        string? q = null,
        string? role = null,
        string? gmail = null,
        CancellationToken cancellationToken = default) =>
        View(await BuildViewModelAsync(new CreateUserForm(), q, role, gmail, cancellationToken));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateUserForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(nameof(Index), await BuildViewModelAsync(form, null, null, null, cancellationToken));
        }

        var result = await userService.CreateAsync(form.Email, form.FullName, form.Password, form.Role, cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(
                result.FailureReason == UserCommandFailureReason.EmailAlreadyExists ? nameof(CreateUserForm.Email) : string.Empty,
                result.ErrorMessage ?? "Không thể tạo tài khoản.");
            return View(nameof(Index), await BuildViewModelAsync(form, null, null, null, cancellationToken));
        }

        var confirmUrl = Url.Action("ConfirmGmail", "Account", null, Request.Scheme);
        var sentWelcome = await notifications.NotifyAccountCreatedAsync(result.User!.Id, null, result.User.Role, confirmUrl, cancellationToken);
        TempData["Notice"] = sentWelcome
            ? $"Đã tạo tài khoản {result.User.Email} ({result.User.Role}) và gửi email xác thực tới Gmail."
            : $"Đã tạo tài khoản {result.User.Email} với quyền {result.User.Role}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRole(int id, string role, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Challenge();
        }

        var result = await userService.UpdateRoleAsync(id, role, actingAdminId.Value, cancellationToken);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.ErrorMessage;
        }
        else
        {
            TempData["Notice"] = $"Đã cập nhật vai trò của {result.User!.Email} thành {result.User.Role}.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id, bool isActive, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Challenge();
        }

        var result = await userService.SetActiveStatusAsync(id, isActive, actingAdminId.Value, cancellationToken);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.ErrorMessage;
        }
        else
        {
            await notifications.NotifyAccountStatusChangedAsync(id, isActive, cancellationToken);
            TempData["Notice"] = isActive
                ? $"Đã mở khóa tài khoản {result.User!.Email}."
                : $"Đã khóa tài khoản {result.User!.Email}.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult SendGmailVerification() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendGmailVerification(int id, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Challenge();
        }

        var confirmUrl = Url.Action("ConfirmGmail", "Account", null, Request.Scheme);
        var result = await gmailService.SendVerificationInviteAsync(id, actingAdminId.Value, confirmUrl, cancellationToken);
        TempData[result.Succeeded ? "Notice" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult SendPasswordReset() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendPasswordReset(int id, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Challenge();
        }

        var result = await gmailService.AdminSendPasswordResetAsync(id, actingAdminId.Value, cancellationToken);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Message;
        }
        else
        {
            TempData["Notice"] = string.IsNullOrWhiteSpace(result.DevPreviewCode)
                ? result.Message
                : $"{result.Message} (Mã OTP Dev Preview: {result.DevPreviewCode})";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var actingAdminId = User.GetUserId();
        if (actingAdminId is null)
        {
            return Challenge();
        }

        var result = await userService.DeleteAsync(id, actingAdminId.Value, cancellationToken);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.ErrorMessage;
        }
        else
        {
            TempData["Notice"] = $"Đã xóa tài khoản {result.User!.Email}.";
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task<UsersIndexViewModel> BuildViewModelAsync(
        CreateUserForm form,
        string? q,
        string? roleFilter,
        string? gmailFilter,
        CancellationToken cancellationToken)
    {
        var allUsers = await userService.GetAllAsync(cancellationToken);
        var roles = await roleService.GetAllAsync(cancellationToken);

        ViewBag.Query = q ?? string.Empty;
        ViewBag.RoleFilter = roleFilter ?? string.Empty;
        ViewBag.GmailFilter = gmailFilter ?? string.Empty;
        ViewBag.TotalCount = allUsers.Count;
        ViewBag.ActiveCount = allUsers.Count(u => u.IsActive);
        ViewBag.LinkedGmailCount = allUsers.Count(u => !string.IsNullOrWhiteSpace(u.LinkedGmail));
        ViewBag.VerifiedGmailCount = allUsers.Count(u => u.IsGmailVerified);

        IEnumerable<UserSummary> filtered = allUsers;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var keyword = q.Trim();
            filtered = filtered.Where(u =>
                u.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || u.Email.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(u.LinkedGmail) && u.LinkedGmail.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(roleFilter))
        {
            filtered = filtered.Where(u => string.Equals(u.Role, roleFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(gmailFilter))
        {
            filtered = gmailFilter switch
            {
                "verified" => filtered.Where(u => u.IsGmailVerified),
                "unverified" => filtered.Where(u => !string.IsNullOrWhiteSpace(u.LinkedGmail) && !u.IsGmailVerified),
                "none" => filtered.Where(u => string.IsNullOrWhiteSpace(u.LinkedGmail)),
                _ => filtered
            };
        }

        return new UsersIndexViewModel
        {
            Users = filtered.ToList(),
            AvailableRoles = roles.Select(r => r.Name).ToList(),
            Form = form,
            CurrentUserId = User.GetUserId() ?? 0
        };
    }
}
