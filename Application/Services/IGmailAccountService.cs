using StudentManagement.Application.Models;

namespace StudentManagement.Application.Services;

public interface IGmailAccountService
{
    Task<GmailCheckResult> CheckGmailAsync(
        string gmailInput,
        string? accountEmail = null,
        bool checkMailServer = true,
        CancellationToken cancellationToken = default);

    string CreateVerificationLink(int userId, string normalizedGmail, string confirmEndpointUrl, TimeSpan? lifetime = null);

    Task<GmailOperationResult> ConfirmGmailByTokenAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> RequestLinkCodeAsync(
        int userId,
        string gmail,
        CancellationToken cancellationToken = default,
        string? confirmEndpointUrl = null);

    Task<GmailOperationResult> VerifyLinkCodeAsync(
        int userId,
        string gmail,
        string code,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> UnlinkGmailAsync(
        int userId,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> RequestPasswordResetAsync(
        string accountOrGmail,
        string? confirmGmail = null,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> ResetPasswordWithCodeAsync(
        string accountOrGmail,
        string code,
        string newPassword,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> AdminSendPasswordResetAsync(
        int targetUserId,
        int actingAdminId,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> SendVerificationInviteAsync(
        int targetUserId,
        int actingActorId,
        string? confirmEndpointUrl = null,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> SendLiveVerificationProbeAsync(
        string gmail,
        string? confirmEndpointUrl = null,
        CancellationToken cancellationToken = default);

    Task<GmailOperationResult> SendTestEmailAsync(
        string recipientGmail,
        int actingAdminId,
        CancellationToken cancellationToken = default);

    Task<RegistrationOtpStartResult> StartStudentRegistrationAsync(
        string fullName,
        string gmail,
        string password,
        string? phoneNumber = null,
        CancellationToken cancellationToken = default);

    Task<RegistrationCompleteResult> CompleteStudentRegistrationAsync(
        string pendingToken,
        string otpCode,
        CancellationToken cancellationToken = default);

    Task<RegistrationOtpStartResult> StartAdminProfileCreationAsync(
        AdminProfileCreateRequest request,
        int actingAdminId,
        CancellationToken cancellationToken = default);

    Task<RegistrationCompleteResult> CompleteAdminProfileCreationAsync(
        string pendingToken,
        string otpCode,
        string expectedRole,
        int actingAdminId,
        CancellationToken cancellationToken = default);
}
