using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Models;
using StudentManagement.Application.Services;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ApiController]
[Route("api/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthController(
    IAuthService authService,
    IGmailAccountService gmailService) : ControllerBase
{
    [HttpPost("register"), AllowAnonymous]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.Role) &&
            !string.Equals(request.Role.Trim(), Domain.Constants.UserRoles.Student, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Chỉ tài khoản sinh viên được tự đăng ký." });
        }

        var result = await gmailService.StartStudentRegistrationAsync(
            request.FullName,
            request.Email,
            request.Password,
            request.PhoneNumber,
            cancellationToken);

        if (!result.Succeeded)
        {
            return BadRequest(new { message = result.Message });
        }

        return Accepted(new
        {
            message = result.Message,
            pendingToken = result.PendingToken,
            maskedGmail = result.MaskedGmail,
            deliveryMode = result.DeliveryMode
        });
    }

    [HttpPost("register/verify"), AllowAnonymous]
    public async Task<IActionResult> VerifyRegistration(VerifyRegistrationApiRequest request, CancellationToken cancellationToken)
    {
        var result = await gmailService.CompleteStudentRegistrationAsync(
            request.PendingToken,
            request.Code,
            cancellationToken);

        if (!result.Succeeded)
        {
            return BadRequest(new { message = result.Message });
        }

        return Created("/api/auth/login", new
        {
            message = result.Message,
            studentCode = result.StudentCode,
            email = result.Email
        });
    }

    [HttpPost("login"), AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await authService.LoginAsync(request.Email, request.Password, cancellationToken);
        if (!result.Succeeded || result.TokenResponse is null)
        {
            return Unauthorized(new { message = result.ErrorMessage });
        }

        return Ok(result.TokenResponse);
    }

    [HttpGet("me"), ProtectedRoute]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var profile = await authService.GetProfileAsync(userId.Value, cancellationToken);
        return profile is null ? Unauthorized() : Ok(profile);
    }

    [HttpGet("validate-gmail"), AllowAnonymous]
    public IActionResult ValidateGmail([FromQuery] string? gmail)
    {
        var result = GmailAddressValidator.Validate(gmail);
        return Ok(result);
    }

    [HttpPost("check-gmail"), AllowAnonymous]
    public async Task<IActionResult> CheckGmail(CheckGmailApiRequest request, CancellationToken cancellationToken)
    {
        var result = await gmailService.CheckGmailAsync(
            request.Gmail,
            request.AccountEmail,
            request.CheckMailServer,
            cancellationToken);
        return Ok(result);
    }

    [HttpPost("forgot-password"), AllowAnonymous]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordApiRequest request, CancellationToken cancellationToken)
    {
        var result = await gmailService.RequestPasswordResetAsync(
            request.AccountOrGmail,
            request.ConfirmGmail,
            cancellationToken);
        return result.Succeeded ? Ok(result) : BadRequest(result);
    }

    [HttpPost("reset-password"), AllowAnonymous]
    public async Task<IActionResult> ResetPassword(ResetPasswordApiRequest request, CancellationToken cancellationToken)
    {
        var result = await gmailService.ResetPasswordWithCodeAsync(
            request.AccountOrGmail,
            request.Code,
            request.NewPassword,
            cancellationToken);
        return result.Succeeded ? Ok(result) : BadRequest(result);
    }

    [HttpPost("gmail/request-code"), ProtectedRoute]
    public async Task<IActionResult> RequestGmailCode(GmailLinkApiRequest request, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var result = await gmailService.RequestLinkCodeAsync(userId.Value, request.Gmail, cancellationToken);
        return result.Succeeded ? Ok(result) : BadRequest(result);
    }

    [HttpPost("gmail/verify"), ProtectedRoute]
    public async Task<IActionResult> VerifyGmail(GmailVerifyApiRequest request, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var result = await gmailService.VerifyLinkCodeAsync(userId.Value, request.Gmail, request.Code, cancellationToken);
        return result.Succeeded ? Ok(result) : BadRequest(result);
    }
}

public sealed class RegisterRequest
{
    [Required, EmailAddress, MaxLength(160)]
    public string Email { get; init; } = string.Empty;

    [Required, MinLength(2), MaxLength(120)]
    public string FullName { get; init; } = string.Empty;

    [Required, MinLength(6), MaxLength(128)]
    public string Password { get; init; } = string.Empty;

    [MaxLength(30)]
    public string? PhoneNumber { get; init; }

    public string? Role { get; init; }
}

public sealed class VerifyRegistrationApiRequest
{
    [Required]
    public string PendingToken { get; init; } = string.Empty;

    [Required, MaxLength(12)]
    public string Code { get; init; } = string.Empty;
}

public sealed class LoginRequest
{
    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; init; } = string.Empty;

    [Required, MaxLength(128)]
    public string Password { get; init; } = string.Empty;
}

public sealed class CheckGmailApiRequest
{
    [Required, MaxLength(256)]
    public string Gmail { get; init; } = string.Empty;

    [MaxLength(256)]
    public string? AccountEmail { get; init; }

    public bool CheckMailServer { get; init; } = true;
}

public sealed class ForgotPasswordApiRequest
{
    [Required, MaxLength(256)]
    public string AccountOrGmail { get; init; } = string.Empty;

    [MaxLength(256)]
    public string? ConfirmGmail { get; init; }
}

public sealed class ResetPasswordApiRequest
{
    [Required, MaxLength(256)]
    public string AccountOrGmail { get; init; } = string.Empty;

    [Required, MaxLength(12)]
    public string Code { get; init; } = string.Empty;

    [Required, MinLength(6), MaxLength(128)]
    public string NewPassword { get; init; } = string.Empty;
}

public sealed class GmailLinkApiRequest
{
    [Required, MaxLength(256)]
    public string Gmail { get; init; } = string.Empty;
}

public sealed class GmailVerifyApiRequest
{
    [Required, MaxLength(256)]
    public string Gmail { get; init; } = string.Empty;

    [Required, MaxLength(12)]
    public string Code { get; init; } = string.Empty;
}
