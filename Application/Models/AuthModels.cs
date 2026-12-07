using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed record UserSummary(
    int Id,
    string Email,
    string FullName,
    string Role,
    bool IsActive,
    DateTime CreatedAtUtc,
    string? LinkedGmail = null,
    DateTime? GmailVerifiedAtUtc = null)
{
    public bool IsGmailVerified => !string.IsNullOrWhiteSpace(LinkedGmail) && GmailVerifiedAtUtc.HasValue;

    public static UserSummary FromEntity(UserAccount user) =>
        new(user.Id, user.Email, user.FullName, user.Role, user.IsActive, user.CreatedAtUtc, user.LinkedGmail, user.GmailVerifiedAtUtc);
}

public sealed record AuthTokenResult(
    string AccessToken,
    string TokenType,
    DateTime ExpiresAt,
    UserSummary User);

public enum AuthFailureReason
{
    None,
    InvalidInput,
    EmailAlreadyExists,
    RoleNotAllowed,
    InvalidCredentials,
    AccountDisabled
}

public sealed record RegisterResult(
    bool Succeeded,
    AuthFailureReason FailureReason = AuthFailureReason.None,
    string? ErrorMessage = null,
    UserSummary? User = null);

public sealed record LoginResult(
    bool Succeeded,
    AuthFailureReason FailureReason = AuthFailureReason.None,
    string? ErrorMessage = null,
    UserAccount? Account = null,
    AuthTokenResult? TokenResponse = null);

public enum UserCommandFailureReason
{
    None,
    InvalidInput,
    NotFound,
    EmailAlreadyExists,
    ForbiddenOperation
}

public sealed record UserCommandResult(
    bool Succeeded,
    UserCommandFailureReason FailureReason = UserCommandFailureReason.None,
    string? ErrorMessage = null,
    UserSummary? User = null);
