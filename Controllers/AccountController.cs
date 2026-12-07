using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountController(
    IAuthService authService,
    IRoleService roleService,
    AcademicProfileQueries profiles,
    IGmailAccountService gmailService,
    IGmailEmailSender emailSender,
    IHostEnvironment environment) : Controller
{
    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null, bool expired = false)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        if (expired && TempData["Error"] is null && TempData["Notice"] is null)
        {
            TempData["Error"] = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại rồi gửi lại thao tác.";
        }

        ViewBag.ReturnUrl = returnUrl;
        ViewBag.IsDevelopment = environment.IsDevelopment();
        return View(new LoginForm());
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginForm form, string? returnUrl, CancellationToken cancellationToken)
    {
        ViewBag.IsDevelopment = environment.IsDevelopment();
        if (!ModelState.IsValid)
        {
            ViewBag.ReturnUrl = returnUrl;
            return View(form);
        }

        var result = await authService.LoginAsync(form.Email, form.Password, cancellationToken);
        if (!result.Succeeded || result.TokenResponse is null)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Email hoặc mật khẩu không chính xác.");
            ViewBag.ReturnUrl = returnUrl;
            return View(form);
        }

        Response.Cookies.Append(
            AuthConstants.JwtCookieName,
            result.TokenResponse.AccessToken,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                Expires = result.TokenResponse.ExpiresAt,
                Path = "/"
            });

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction("Index", "Home");
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        return View(new RegisterForm());
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        if (!string.IsNullOrWhiteSpace(form.Role) &&
            !string.Equals(form.Role.Trim(), UserRoles.Student, StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError(string.Empty, "Chỉ tài khoản sinh viên được tự đăng ký.");
            return View(form);
        }

        var result = await gmailService.StartStudentRegistrationAsync(
            form.FullName,
            form.Email,
            form.Password,
            form.PhoneNumber,
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(nameof(RegisterForm.Email), result.Message);
            return View(form);
        }

        TempData["Notice"] = result.Message;
        var verifyModel = new VerifyRegistrationForm
        {
            PendingToken = result.PendingToken!,
            FullName = form.FullName.Trim(),
            Email = form.Email.Trim().ToLowerInvariant(),
            MaskedGmail = result.MaskedGmail ?? form.Email.Trim().ToLowerInvariant()
        };
        return View("VerifyRegistration", verifyModel);
    }

    [HttpGet, AllowAnonymous]
    public IActionResult VerifyRegistration() => RedirectToAction(nameof(Register));

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyRegistration(VerifyRegistrationForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var result = await gmailService.CompleteStudentRegistrationAsync(
            form.PendingToken,
            form.Code,
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(nameof(VerifyRegistrationForm.Code), result.Message);
            return View(form);
        }

        TempData["Notice"] = result.Message;
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> ForgotPassword(string? email = null, CancellationToken cancellationToken = default)
    {
        var smtpSettings = await emailSender.GetSettingsAsync(cancellationToken);
        ViewBag.IsGmailSmtpLive = smtpSettings.IsConfiguredForLiveDelivery;
        ViewBag.IsDevelopment = environment.IsDevelopment();
        return View(new ForgotPasswordForm { AccountOrGmail = email ?? string.Empty });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordForm form, CancellationToken cancellationToken)
    {
        var smtpSettings = await emailSender.GetSettingsAsync(cancellationToken);
        ViewBag.IsGmailSmtpLive = smtpSettings.IsConfiguredForLiveDelivery;
        ViewBag.IsDevelopment = environment.IsDevelopment();

        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var result = await gmailService.RequestPasswordResetAsync(form.AccountOrGmail, form.ConfirmGmail, cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message);
            return View(form);
        }

        TempData["Notice"] = result.Message;
        TempData["ResetAccount"] = form.AccountOrGmail.Trim().ToLowerInvariant();
        TempData["ResetMaskedGmail"] = result.MaskedTargetGmail;
        TempData["ResetDeliveryMode"] = result.DeliveryMode;
        if (!string.IsNullOrWhiteSpace(result.DevPreviewCode))
        {
            TempData["ResetDevCode"] = result.DevPreviewCode;
        }

        return RedirectToAction(nameof(ResetPassword));
    }

    [HttpGet, AllowAnonymous]
    public IActionResult ResetPassword(string? email = null)
    {
        var prefillAccount = !string.IsNullOrWhiteSpace(email)
            ? email.Trim()
            : TempData.Peek("ResetAccount") as string ?? string.Empty;

        ViewBag.MaskedGmail = TempData.Peek("ResetMaskedGmail") as string;
        ViewBag.DeliveryMode = TempData.Peek("ResetDeliveryMode") as string;
        ViewBag.DevPreviewCode = TempData.Peek("ResetDevCode") as string;
        ViewBag.IsDevelopment = environment.IsDevelopment();
        return View(new ResetPasswordForm { AccountOrGmail = prefillAccount });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordForm form, CancellationToken cancellationToken)
    {
        ViewBag.MaskedGmail = TempData.Peek("ResetMaskedGmail") as string;
        ViewBag.DeliveryMode = TempData.Peek("ResetDeliveryMode") as string;
        ViewBag.DevPreviewCode = TempData.Peek("ResetDevCode") as string;
        ViewBag.IsDevelopment = environment.IsDevelopment();

        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var result = await gmailService.ResetPasswordWithCodeAsync(
            form.AccountOrGmail,
            form.Code,
            form.NewPassword,
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message);
            return View(form);
        }

        TempData.Remove("ResetAccount");
        TempData.Remove("ResetMaskedGmail");
        TempData.Remove("ResetDeliveryMode");
        TempData.Remove("ResetDevCode");
        TempData["Notice"] = result.Message;
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> CheckGmail(string? gmail = null, string? accountEmail = null, CancellationToken cancellationToken = default)
    {
        var smtpSettings = await emailSender.GetSettingsAsync(cancellationToken);
        ViewBag.IsGmailSmtpLive = smtpSettings.IsConfiguredForLiveDelivery;
        return View(new CheckGmailForm
        {
            Gmail = gmail ?? string.Empty,
            AccountEmail = accountEmail
        });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckGmail(CheckGmailForm form, CancellationToken cancellationToken)
    {
        var smtpSettings = await emailSender.GetSettingsAsync(cancellationToken);
        ViewBag.IsGmailSmtpLive = smtpSettings.IsConfiguredForLiveDelivery;
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        ViewBag.CheckResult = await gmailService.CheckGmailAsync(
            form.Gmail,
            form.AccountEmail,
            form.CheckMailServer,
            cancellationToken);
        return View(form);
    }

    [HttpGet, AllowAnonymous]
    public IActionResult SendLiveGmailProbe() => RedirectToAction(nameof(CheckGmail));

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendLiveGmailProbe(string gmail, string? accountEmail = null, CancellationToken cancellationToken = default)
    {
        var confirmUrl = Url.Action(nameof(ConfirmGmail), "Account", null, Request.Scheme);
        var result = await gmailService.SendLiveVerificationProbeAsync(gmail, confirmUrl, cancellationToken);
        TempData[result.Succeeded ? "Notice" : "Error"] = result.Message;
        return RedirectToAction(nameof(CheckGmail), new { gmail, accountEmail });
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> ConfirmGmail(string? token = null, CancellationToken cancellationToken = default)
    {
        var result = await gmailService.ConfirmGmailByTokenAsync(token ?? string.Empty, cancellationToken);
        return View(result);
    }

    [HttpGet, ProtectedRoute]
    public async Task<IActionResult> Profile(CancellationToken cancellationToken)
    {
        var model = await BuildProfileViewModelAsync(cancellationToken);
        if (model is null)
        {
            return Challenge();
        }

        ViewBag.PendingGmail = TempData.Peek("PendingGmail") as string ?? model.User.LinkedGmail ?? string.Empty;
        ViewBag.LinkDevCode = TempData["LinkDevCode"] as string;
        return View(model);
    }

    [HttpGet, ProtectedRoute]
    public IActionResult RequestGmailLink() => Redirect($"{Url.Action(nameof(Profile))}#gmail");

    [HttpPost, ProtectedRoute, ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestGmailLink(string gmail, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Challenge();
        }

        var confirmUrl = Url.Action(nameof(ConfirmGmail), "Account", null, Request.Scheme);
        var result = await gmailService.RequestLinkCodeAsync(userId.Value, gmail, cancellationToken, confirmUrl);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Message;
        }
        else
        {
            TempData["Notice"] = result.Message;
            TempData["PendingGmail"] = gmail.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(result.DevPreviewCode))
            {
                TempData["LinkDevCode"] = result.DevPreviewCode;
            }
        }

        return Redirect($"{Url.Action(nameof(Profile))}#gmail");
    }

    [HttpGet, ProtectedRoute]
    public IActionResult VerifyGmailLink() => Redirect($"{Url.Action(nameof(Profile))}#gmail");

    [HttpPost, ProtectedRoute, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyGmailLink(string gmail, string code, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Challenge();
        }

        var result = await gmailService.VerifyLinkCodeAsync(userId.Value, gmail, code, cancellationToken);
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Message;
            TempData["PendingGmail"] = gmail.Trim().ToLowerInvariant();
        }
        else
        {
            TempData.Remove("PendingGmail");
            TempData.Remove("LinkDevCode");
            TempData["Notice"] = result.Message;
        }

        return Redirect($"{Url.Action(nameof(Profile))}#gmail");
    }

    [HttpGet, ProtectedRoute]
    public IActionResult UnlinkGmail() => Redirect($"{Url.Action(nameof(Profile))}#gmail");

    [HttpPost, ProtectedRoute, ValidateAntiForgeryToken]
    public async Task<IActionResult> UnlinkGmail(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Challenge();
        }

        var result = await gmailService.UnlinkGmailAsync(userId.Value, cancellationToken);
        TempData.Remove("PendingGmail");
        TempData.Remove("LinkDevCode");
        TempData[result.Succeeded ? "Notice" : "Error"] = result.Message;
        return Redirect($"{Url.Action(nameof(Profile))}#gmail");
    }

    [HttpPost, ProtectedRoute, ValidateAntiForgeryToken]
    public IActionResult Logout()
    {
        Response.Cookies.Delete(AuthConstants.JwtCookieName, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            Path = "/"
        });
        TempData["Notice"] = "Bạn đã đăng xuất.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, ProtectedRoute]
    public IActionResult Denied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    private async Task<ProfileViewModel?> BuildProfileViewModelAsync(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return null;
        }

        var user = await authService.GetProfileAsync(userId.Value, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var roleDefinition = await roleService.GetByNameAsync(user.Role, cancellationToken);
        var linkedStudent = user.Role == UserRoles.Student
            ? await profiles.GetStudentAsync(userId.Value, cancellationToken)
            : null;
        var linkedInstructor = user.Role == UserRoles.Instructor
            ? await profiles.GetInstructorAsync(userId.Value, cancellationToken)
            : null;
        var enrolledCourses = linkedStudent is not null
            ? await profiles.GetEnrollmentsAsync(linkedStudent.Id, cancellationToken)
            : [];
        var assignedCourses = linkedInstructor is not null
            ? await profiles.GetAssignedCoursesAsync(linkedInstructor.Id, cancellationToken)
            : [];
        var smtpSettings = await emailSender.GetSettingsAsync(cancellationToken);
        var recentLogs = await emailSender.GetRecentLogsAsync(userId.Value, 8, cancellationToken);

        return new ProfileViewModel
        {
            User = user,
            RoleDefinition = roleDefinition,
            LinkedStudent = linkedStudent,
            LinkedInstructor = linkedInstructor,
            EnrolledCourses = enrolledCourses,
            AssignedCourses = assignedCourses,
            RecentGmailLogs = recentLogs,
            IsGmailSmtpLive = smtpSettings.IsConfiguredForLiveDelivery,
            IsDevelopment = environment.IsDevelopment()
        };
    }
}
