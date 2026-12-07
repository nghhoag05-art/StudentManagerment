using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Application.Services;

public sealed class GmailAccountService(
    ApplicationDbContext db,
    IPasswordHasher passwordHasher,
    IGmailEmailSender emailSender,
    IDataProtectionProvider dataProtectionProvider) : IGmailAccountService
{
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MagicLinkLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(30);
    private const int MaxVerificationAttempts = 5;

    private readonly ITimeLimitedDataProtector _verifyLinkProtector =
        dataProtectionProvider.CreateProtector("Campus.GmailVerifyLink.v1").ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector _registrationProtector =
        dataProtectionProvider.CreateProtector("Campus.StudentRegistrationOtp.v1").ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector _adminCreateProtector =
        dataProtectionProvider.CreateProtector("Campus.AdminProfileOtp.v1").ToTimeLimitedDataProtector();

    private sealed record PendingRegistrationPayload(
        string FullName,
        string NormalizedGmail,
        string CanonicalGmail,
        string? PhoneNumber,
        string PasswordHash,
        string OtpHash);

    private sealed record PendingAdminProfilePayload(
        string Role,
        string? ProfileCode,
        string FullName,
        string NormalizedGmail,
        string CanonicalGmail,
        string PasswordHash,
        string? PhoneNumber,
        DateTime EnrolledOn,
        string? Department,
        string OtpHash,
        int RequestedByAdminId);

    public async Task<RegistrationOtpStartResult> StartAdminProfileCreationAsync(
        AdminProfileCreateRequest request,
        int actingAdminId,
        CancellationToken cancellationToken = default)
    {
        var isStudent = string.Equals(request.Role, Domain.Constants.UserRoles.Student, StringComparison.Ordinal);
        var isInstructor = string.Equals(request.Role, Domain.Constants.UserRoles.Instructor, StringComparison.Ordinal);
        if (!isStudent && !isInstructor)
        {
            return new RegistrationOtpStartResult(false, "Vai trò đăng ký không hợp lệ.");
        }

        var roleLabel = isStudent ? "Sinh viên" : "Giảng viên";
        var fullName = (request.FullName ?? string.Empty).Trim();
        if (fullName.Length is < 2 or > 120)
        {
            return new RegistrationOtpStartResult(false, "Họ và tên phải từ 2 đến 120 ký tự.");
        }

        if (string.IsNullOrEmpty(request.InitialPassword) || request.InitialPassword.Length is < 6 or > 128)
        {
            return new RegistrationOtpStartResult(false, "Mật khẩu ban đầu phải từ 6 đến 128 ký tự.");
        }

        var validation = GmailAddressValidator.Validate(request.Gmail);
        if (!validation.IsValid)
        {
            return new RegistrationOtpStartResult(false, $"Vui lòng nhập địa chỉ Gmail hợp lệ (@gmail.com): {validation.Message}");
        }

        var existingUser = await FindUserByGmailAsync(validation.NormalizedGmail, validation.CanonicalGmail, cancellationToken);
        if (existingUser is not null)
        {
            return new RegistrationOtpStartResult(
                false,
                $"Địa chỉ Gmail này đang được dùng bởi tài khoản '{existingUser.FullName}' ({existingUser.Email} · Vai trò: {existingUser.Role}). Kiểm tra tại mục Hệ thống → Tài khoản.");
        }

        string? normalizedCode = null;
        string? trimmedDepartment = null;
        string? trimmedPhone = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        var enrolledOn = (request.EnrolledOn ?? DateTime.Today).Date;

        if (isStudent)
        {
            normalizedCode = (request.ProfileCode ?? string.Empty).Trim();
            if (normalizedCode.Length is < 2 or > 20)
            {
                return new RegistrationOtpStartResult(false, "Mã sinh viên phải từ 2 đến 20 ký tự.");
            }

            var codeLower = normalizedCode.ToLowerInvariant();
            if (await db.Students.AsNoTracking().AnyAsync(s => s.StudentCode.Trim().ToLower() == codeLower, cancellationToken))
            {
                return new RegistrationOtpStartResult(false, $"Mã sinh viên '{normalizedCode}' đã tồn tại trong hệ thống.");
            }

            if (await db.Students.AsNoTracking().AnyAsync(s => s.Email.Trim().ToLower() == validation.NormalizedGmail && s.UserId != null, cancellationToken))
            {
                return new RegistrationOtpStartResult(false, "Địa chỉ Gmail này đã thuộc về một hồ sơ sinh viên khác.");
            }
        }
        else
        {
            trimmedDepartment = (request.Department ?? string.Empty).Trim();
            if (trimmedDepartment.Length is < 2 or > 100)
            {
                return new RegistrationOtpStartResult(false, "Vui lòng chọn hoặc nhập Khoa / Ngành (từ 2 đến 100 ký tự).");
            }

            if (!string.IsNullOrWhiteSpace(request.ProfileCode))
            {
                normalizedCode = request.ProfileCode.Trim().ToUpperInvariant();
                if (normalizedCode.Length > 20)
                {
                    return new RegistrationOtpStartResult(false, "Mã giảng viên tối đa 20 ký tự.");
                }

                var codeLower = normalizedCode.ToLowerInvariant();
                if (await db.Instructors.AsNoTracking().AnyAsync(i => i.InstructorCode != null && i.InstructorCode.Trim().ToLower() == codeLower, cancellationToken))
                {
                    return new RegistrationOtpStartResult(false, $"Mã giảng viên '{normalizedCode}' đã tồn tại trong hệ thống.");
                }
            }

            if (await db.Instructors.AsNoTracking().AnyAsync(i => i.Email.Trim().ToLower() == validation.NormalizedGmail, cancellationToken))
            {
                return new RegistrationOtpStartResult(false, "Địa chỉ Gmail này đã tồn tại trong danh sách giảng viên.");
            }
        }

        var otp = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var otpHash = HashAdminCreateOtp(request.Role, validation.NormalizedGmail, otp);
        var payload = new PendingAdminProfilePayload(
            request.Role,
            normalizedCode,
            fullName,
            validation.NormalizedGmail,
            validation.CanonicalGmail,
            passwordHasher.Hash(request.InitialPassword),
            trimmedPhone,
            enrolledOn,
            trimmedDepartment,
            otpHash,
            actingAdminId);

        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        var pendingToken = _adminCreateProtector.Protect(json, OtpLifetime);

        var codeInfo = string.IsNullOrWhiteSpace(normalizedCode) ? string.Empty : $" (Mã: {normalizedCode})";
        var subject = $"[Campus] Mã OTP xác thực đăng ký tài khoản {roleLabel}";
        var plainBody =
            $"Xin chào {fullName},\n\n" +
            $"Phòng đào tạo Campus đang đăng ký tài khoản {roleLabel}{codeInfo} bằng địa chỉ Gmail {validation.NormalizedGmail}.\n" +
            $"Mã xác thực OTP 6 chữ số để hoàn tất đăng ký là: {otp}\n\n" +
            $"Mã có hiệu lực trong 10 phút. Tài khoản chỉ được lưu vào hệ thống sau khi nhập đúng mã OTP này.";
        var htmlBody = BuildEmailHtml(
            $"Xác thực Gmail tạo tài khoản {roleLabel}",
            fullName,
            $"Phòng đào tạo Campus đang đăng ký tài khoản <strong>{roleLabel}</strong>{System.Net.WebUtility.HtmlEncode(codeInfo)} với địa chỉ Gmail <strong>{System.Net.WebUtility.HtmlEncode(validation.NormalizedGmail)}</strong>. Hãy cung cấp hoặc nhập mã OTP 6 chữ số bên dưới để hoàn tất đăng ký:",
            otp,
            "Mã OTP có hiệu lực trong 10 phút. Tài khoản chỉ được tạo và kích hoạt sau khi xác thực thành công mã OTP này.");

        var sendResult = await emailSender.SendAsync(
            userId: null,
            validation.NormalizedGmail,
            EmailVerificationPurpose.LinkGmail,
            subject,
            plainBody,
            htmlBody,
            otpForDevPreview: otp,
            cancellationToken);

        if (!sendResult.Succeeded)
        {
            return new RegistrationOtpStartResult(
                false,
                $"Không thể gửi mã OTP tới Gmail {validation.NormalizedGmail}: {sendResult.Message}. Vui lòng kiểm tra lại địa chỉ Gmail hoặc cấu hình SMTP.");
        }

        var masked = GmailAddressValidator.MaskEmail(validation.NormalizedGmail);
        var message = sendResult.DeliveryMode == EmailDeliveryMode.GmailSmtp
            ? $"Đã gửi mã OTP 6 chữ số tới hộp thư {validation.NormalizedGmail}. Hãy lấy mã OTP trong Gmail và nhập ngay bên dưới để hoàn tất đăng ký {roleLabel}."
            : $"Đã phát mã OTP cho {validation.NormalizedGmail}. Hãy nhập mã OTP 6 chữ số ngay bên dưới để hoàn tất đăng ký {roleLabel}.";

        return new RegistrationOtpStartResult(
            true,
            message,
            pendingToken,
            masked,
            sendResult.DeliveryMode,
            sendResult.DeliveryMode == EmailDeliveryMode.DevPreview ? otp : null);
    }

    public async Task<RegistrationCompleteResult> CompleteAdminProfileCreationAsync(
        string pendingToken,
        string otpCode,
        string expectedRole,
        int actingAdminId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pendingToken))
        {
            return new RegistrationCompleteResult(false, "Phiên xác thực OTP không hợp lệ hoặc đã hết hạn. Vui lòng nhập lại thông tin để gửi mã mới.");
        }

        var normalizedCode = CleanOtp(otpCode);
        if (normalizedCode.Length != 6)
        {
            return new RegistrationCompleteResult(false, "Mã xác thực OTP phải gồm đúng 6 chữ số.");
        }

        PendingAdminProfilePayload? payload;
        try
        {
            var json = _adminCreateProtector.Unprotect(pendingToken.Trim());
            payload = System.Text.Json.JsonSerializer.Deserialize<PendingAdminProfilePayload>(json);
        }
        catch (Exception)
        {
            return new RegistrationCompleteResult(false, "Mã OTP đã hết hạn (quá 10 phút) hoặc phiên xác thực không hợp lệ. Vui lòng gửi lại mã mới.");
        }

        if (payload is null || !string.Equals(payload.Role, expectedRole, StringComparison.Ordinal))
        {
            return new RegistrationCompleteResult(false, "Phiên xác thực không khớp với loại tài khoản đang tạo.");
        }

        var expectedBytes = Encoding.UTF8.GetBytes(payload.OtpHash);
        var actualBytes = Encoding.UTF8.GetBytes(HashAdminCreateOtp(payload.Role, payload.NormalizedGmail, normalizedCode));
        if (expectedBytes.Length != actualBytes.Length || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return new RegistrationCompleteResult(false, "Mã xác thực OTP không chính xác. Vui lòng kiểm tra lại hộp thư Gmail và nhập lại.");
        }

        var isStudent = string.Equals(payload.Role, Domain.Constants.UserRoles.Student, StringComparison.Ordinal);
        var roleLabel = isStudent ? "sinh viên" : "giảng viên";

        try
        {
            var created = await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                var duplicateUser = await FindUserByGmailAsync(payload.NormalizedGmail, payload.CanonicalGmail, ct);
                if (duplicateUser is not null)
                {
                    return (Succeeded: false, Code: (string?)null, Error: "Địa chỉ Gmail này vừa được đăng ký cho một tài khoản khác.");
                }

                if (isStudent)
                {
                    var codeLower = (payload.ProfileCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (await db.Students.AnyAsync(s => s.StudentCode.Trim().ToLower() == codeLower, ct))
                    {
                        return (Succeeded: false, Code: (string?)null, Error: $"Mã sinh viên '{payload.ProfileCode}' đã tồn tại.");
                    }
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(payload.ProfileCode))
                    {
                        var codeLower = payload.ProfileCode.Trim().ToLowerInvariant();
                        if (await db.Instructors.AnyAsync(i => i.InstructorCode != null && i.InstructorCode.Trim().ToLower() == codeLower, ct))
                        {
                            return (Succeeded: false, Code: (string?)null, Error: $"Mã giảng viên '{payload.ProfileCode}' đã tồn tại.");
                        }
                    }

                    if (await db.Instructors.AnyAsync(i => i.Email.Trim().ToLower() == payload.NormalizedGmail, ct))
                    {
                        return (Succeeded: false, Code: (string?)null, Error: "Email giảng viên đã tồn tại.");
                    }
                }

                var now = DateTime.UtcNow;
                var user = new UserAccount
                {
                    Email = payload.NormalizedGmail,
                    FullName = payload.FullName,
                    PasswordHash = payload.PasswordHash,
                    Role = payload.Role,
                    IsActive = true,
                    MustChangePassword = true,
                    LinkedGmail = payload.NormalizedGmail,
                    GmailVerifiedAtUtc = now,
                    CreatedAtUtc = now
                };
                db.Users.Add(user);
                await db.SaveChangesAsync(ct);

                string? createdCode = payload.ProfileCode;
                if (isStudent)
                {
                    var existingUnlinked = await db.Students
                        .FirstOrDefaultAsync(s => s.Email.Trim().ToLower() == payload.NormalizedGmail && s.UserId == null, ct);
                    if (existingUnlinked is not null)
                    {
                        existingUnlinked.UserId = user.Id;
                        existingUnlinked.FullName = payload.FullName;
                        existingUnlinked.PhoneNumber = payload.PhoneNumber;
                        createdCode = existingUnlinked.StudentCode;
                    }
                    else
                    {
                        db.Students.Add(new Student
                        {
                            UserId = user.Id,
                            StudentCode = payload.ProfileCode!,
                            FullName = payload.FullName,
                            Email = payload.NormalizedGmail,
                            PhoneNumber = payload.PhoneNumber,
                            EnrolledOn = payload.EnrolledOn,
                            Status = Domain.Constants.StudentStatus.Active
                        });
                    }
                }
                else
                {
                    db.Instructors.Add(new Instructor
                    {
                        UserId = user.Id,
                        InstructorCode = payload.ProfileCode,
                        FullName = payload.FullName,
                        Email = payload.NormalizedGmail,
                        Department = payload.Department!
                    });
                }

                db.Set<AuditLog>().Add(new AuditLog
                {
                    ActorUserId = actingAdminId,
                    Action = isStudent ? "AdminCreateVerifiedStudent" : "AdminCreateVerifiedInstructor",
                    EntityType = isStudent ? nameof(Student) : nameof(Instructor),
                    EntityId = user.Id,
                    Detail = $"Admin tạo tài khoản {roleLabel} {payload.FullName} ({createdCode ?? payload.NormalizedGmail}) sau khi xác thực OTP Gmail {payload.NormalizedGmail}",
                    CreatedAtUtc = now
                });

                await db.SaveChangesAsync(ct);
                return (Succeeded: true, Code: createdCode, Error: (string?)null);
            }, cancellationToken);

            if (!created.Succeeded)
            {
                return new RegistrationCompleteResult(false, created.Error ?? $"Không thể hoàn tất tạo hồ sơ {roleLabel}.");
            }

            var codeSuffix = string.IsNullOrWhiteSpace(created.Code) ? string.Empty : $" ({created.Code})";
            return new RegistrationCompleteResult(
                true,
                $"Xác thực OTP thành công! Đã tạo hồ sơ và kích hoạt tài khoản {roleLabel} {payload.FullName}{codeSuffix} với Gmail đã xác thực {payload.NormalizedGmail}.",
                created.Code,
                payload.NormalizedGmail);
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteWriteConflictException)
        {
            return new RegistrationCompleteResult(false, "Không thể tạo tài khoản do mã số hoặc Gmail đã tồn tại. Vui lòng thử lại.");
        }
    }

    private static string HashAdminCreateOtp(string role, string normalizedGmail, string otp)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"AdminCreate|{role}|{normalizedGmail.Trim().ToLowerInvariant()}|{otp}"));
        return Convert.ToHexString(bytes);
    }

    public async Task<RegistrationOtpStartResult> StartStudentRegistrationAsync(
        string fullName,
        string gmail,
        string password,
        string? phoneNumber = null,
        CancellationToken cancellationToken = default)
    {
        var trimmedName = (fullName ?? string.Empty).Trim();
        if (trimmedName.Length is < 2 or > 120)
        {
            return new RegistrationOtpStartResult(false, "Họ và tên phải từ 2 đến 120 ký tự.");
        }

        if (string.IsNullOrEmpty(password) || password.Length is < 6 or > 128)
        {
            return new RegistrationOtpStartResult(false, "Mật khẩu phải từ 6 đến 128 ký tự.");
        }

        var validation = GmailAddressValidator.Validate(gmail);
        if (!validation.IsValid)
        {
            return new RegistrationOtpStartResult(false, $"Đăng ký yêu cầu địa chỉ Gmail hợp lệ (@gmail.com): {validation.Message}");
        }

        var existingUser = await FindUserByGmailAsync(validation.NormalizedGmail, validation.CanonicalGmail, cancellationToken);
        if (existingUser is not null)
        {
            return new RegistrationOtpStartResult(
                false,
                $"Địa chỉ Gmail này đang được dùng bởi tài khoản '{existingUser.FullName}' ({existingUser.Email} · Vai trò: {existingUser.Role}). Kiểm tra tại mục Hệ thống → Tài khoản.");
        }

        var trimmedPhone = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim();
        var otp = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var otpHash = HashRegistrationOtp(validation.NormalizedGmail, otp);
        var payload = new PendingRegistrationPayload(
            trimmedName,
            validation.NormalizedGmail,
            validation.CanonicalGmail,
            trimmedPhone,
            passwordHasher.Hash(password),
            otpHash);

        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        var pendingToken = _registrationProtector.Protect(json, OtpLifetime);

        var subject = "[Campus] Mã xác thực Gmail hoàn tất đăng ký tài khoản Sinh viên";
        var plainBody =
            $"Xin chào {trimmedName},\n\n" +
            $"Bạn vừa yêu cầu đăng ký tài khoản Sinh viên trên Cổng học vụ Campus bằng địa chỉ Gmail {validation.NormalizedGmail}.\n" +
            $"Mã xác thực OTP 6 chữ số của bạn là: {otp}\n\n" +
            $"Mã có hiệu lực trong 10 phút. Tài khoản chỉ được tạo sau khi bạn nhập đúng mã xác thực này.\n" +
            $"Nếu bạn không thực hiện yêu cầu này, hãy bỏ qua email này.";
        var htmlBody = BuildEmailHtml(
            "Xác thực Gmail để hoàn tất đăng ký",
            trimmedName,
            $"Bạn đang đăng ký tài khoản Sinh viên tại Cổng học vụ Campus với Gmail <strong>{System.Net.WebUtility.HtmlEncode(validation.NormalizedGmail)}</strong>. Hãy nhập mã OTP 6 chữ số dưới đây để xác thực Gmail và kích hoạt tài khoản:",
            otp,
            "Mã OTP có hiệu lực trong 10 phút. Tài khoản chưa được tạo cho tới khi bạn hoàn tất bước xác thực này.");

        var sendResult = await emailSender.SendAsync(
            userId: null,
            validation.NormalizedGmail,
            EmailVerificationPurpose.LinkGmail,
            subject,
            plainBody,
            htmlBody,
            otpForDevPreview: otp,
            cancellationToken);

        if (!sendResult.Succeeded)
        {
            return new RegistrationOtpStartResult(
                false,
                $"Không thể gửi mã xác thực tới Gmail {validation.NormalizedGmail}: {sendResult.Message}. Vui lòng kiểm tra lại địa chỉ Gmail.");
        }

        var masked = GmailAddressValidator.MaskEmail(validation.NormalizedGmail);
        var message = sendResult.DeliveryMode == EmailDeliveryMode.GmailSmtp
            ? $"Đã gửi mã xác thực 6 chữ số tới hộp thư {masked}. Vui lòng mở Gmail và nhập mã OTP để hoàn tất đăng ký."
            : $"Đã tạo mã xác thực cho {masked}. Nhập mã OTP 6 chữ số để hoàn tất đăng ký.";

        return new RegistrationOtpStartResult(
            true,
            message,
            pendingToken,
            masked,
            sendResult.DeliveryMode,
            sendResult.DeliveryMode == EmailDeliveryMode.DevPreview ? otp : null);
    }

    private static string HashRegistrationOtp(string normalizedGmail, string otp)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"StudentRegistration|{normalizedGmail.Trim().ToLowerInvariant()}|{otp}"));
        return Convert.ToHexString(bytes);
    }

    public async Task<RegistrationCompleteResult> CompleteStudentRegistrationAsync(
        string pendingToken,
        string otpCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pendingToken))
        {
            return new RegistrationCompleteResult(false, "Phiên xác thực đăng ký không hợp lệ hoặc đã hết hạn. Vui lòng đăng ký lại.");
        }

        var normalizedCode = (otpCode ?? string.Empty).Trim().Replace(" ", string.Empty);
        if (normalizedCode.Length != 6 || !normalizedCode.All(char.IsDigit))
        {
            return new RegistrationCompleteResult(false, "Mã xác thực OTP phải gồm đúng 6 chữ số.");
        }

        PendingRegistrationPayload? payload;
        try
        {
            var json = _registrationProtector.Unprotect(pendingToken.Trim());
            payload = System.Text.Json.JsonSerializer.Deserialize<PendingRegistrationPayload>(json);
        }
        catch (Exception)
        {
            return new RegistrationCompleteResult(false, "Mã xác thực đã hết hạn (quá 10 phút) hoặc không hợp lệ. Vui lòng thực hiện đăng ký lại để nhận mã mới.");
        }

        if (payload is null)
        {
            return new RegistrationCompleteResult(false, "Dữ liệu đăng ký không hợp lệ. Vui lòng thử lại.");
        }

        var expectedBytes = Encoding.UTF8.GetBytes(payload.OtpHash);
        var actualBytes = Encoding.UTF8.GetBytes(HashRegistrationOtp(payload.NormalizedGmail, normalizedCode));
        if (expectedBytes.Length != actualBytes.Length || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return new RegistrationCompleteResult(false, "Mã xác thực OTP không chính xác. Vui lòng kiểm tra lại hộp thư Gmail của bạn.");
        }

        try
        {
            var created = await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
            {
                var duplicate = await db.Users.AsNoTracking()
                    .AnyAsync(u => u.Email.Trim().ToLower() == payload.NormalizedGmail
                        || (u.LinkedGmail != null && u.LinkedGmail.Trim().ToLower() == payload.NormalizedGmail), ct);
                if (duplicate)
                {
                    return (Succeeded: false, Code: (string?)null, Error: "Địa chỉ Gmail này vừa được đăng ký cho một tài khoản khác.");
                }

                var now = DateTime.UtcNow;
                var user = new UserAccount
                {
                    Email = payload.NormalizedGmail,
                    FullName = payload.FullName,
                    PasswordHash = payload.PasswordHash,
                    Role = Domain.Constants.UserRoles.Student,
                    IsActive = true,
                    MustChangePassword = false,
                    LinkedGmail = payload.NormalizedGmail,
                    GmailVerifiedAtUtc = now,
                    CreatedAtUtc = now
                };
                db.Users.Add(user);
                await db.SaveChangesAsync(ct);

                var existingStudent = await db.Students
                    .FirstOrDefaultAsync(s => s.Email.Trim().ToLower() == payload.NormalizedGmail, ct);
                string studentCode;
                if (existingStudent is not null && !existingStudent.UserId.HasValue)
                {
                    existingStudent.UserId = user.Id;
                    existingStudent.FullName = payload.FullName;
                    if (!string.IsNullOrWhiteSpace(payload.PhoneNumber))
                    {
                        existingStudent.PhoneNumber = payload.PhoneNumber;
                    }
                    studentCode = existingStudent.StudentCode;
                }
                else
                {
                    studentCode = $"SV{user.Id:D4}";
                    var suffix = 1;
                    while (await db.Students.AnyAsync(s => s.StudentCode == studentCode, ct))
                    {
                        studentCode = $"SV{user.Id:D4}{suffix++}";
                    }
                    db.Students.Add(new Student
                    {
                        UserId = user.Id,
                        StudentCode = studentCode,
                        FullName = payload.FullName,
                        Email = payload.NormalizedGmail,
                        PhoneNumber = payload.PhoneNumber,
                        EnrolledOn = DateTime.Today,
                        Status = Domain.Constants.StudentStatus.Active
                    });
                }

                db.Set<AuditLog>().Add(new AuditLog
                {
                    ActorUserId = user.Id,
                    Action = "RegisterVerifiedStudent",
                    EntityType = nameof(UserAccount),
                    EntityId = user.Id,
                    Detail = $"Hoàn tất đăng ký sinh viên {studentCode} sau khi xác thực Gmail {payload.NormalizedGmail}",
                    CreatedAtUtc = now
                });

                await db.SaveChangesAsync(ct);
                return (Succeeded: true, Code: (string?)studentCode, Error: (string?)null);
            }, cancellationToken);

            if (!created.Succeeded)
            {
                return new RegistrationCompleteResult(false, created.Error ?? "Không thể hoàn tất đăng ký.");
            }

            return new RegistrationCompleteResult(
                true,
                $"Xác thực Gmail thành công! Tài khoản sinh viên ({created.Code} — {payload.NormalizedGmail}) đã được kích hoạt. Bạn có thể đăng nhập ngay.",
                created.Code,
                payload.NormalizedGmail);
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteWriteConflictException)
        {
            return new RegistrationCompleteResult(false, "Không thể tạo tài khoản do địa chỉ Gmail đã tồn tại hoặc xung đột dữ liệu. Vui lòng thử lại.");
        }
    }

    public string CreateVerificationLink(int userId, string normalizedGmail, string confirmEndpointUrl, TimeSpan? lifetime = null)
    {
        var payload = $"{userId}|{normalizedGmail.Trim().ToLowerInvariant()}";
        var token = _verifyLinkProtector.Protect(payload, lifetime ?? MagicLinkLifetime);
        var separator = confirmEndpointUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return $"{confirmEndpointUrl}{separator}token={Uri.EscapeDataString(token)}";
    }

    public async Task<GmailOperationResult> ConfirmGmailByTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new GmailOperationResult(false, "Liên kết xác thực Gmail không hợp lệ hoặc bị thiếu mã token.");
        }

        string payload;
        try
        {
            payload = _verifyLinkProtector.Unprotect(token.Trim());
        }
        catch (CryptographicException)
        {
            return new GmailOperationResult(false, "Liên kết xác thực Gmail đã hết hạn (quá 30 phút) hoặc không hợp lệ. Vui lòng yêu cầu gửi lại email xác thực.");
        }

        var parts = payload.Split('|', 2);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var userId))
        {
            return new GmailOperationResult(false, "Dữ liệu liên kết xác thực không hợp lệ.");
        }

        var validation = GmailAddressValidator.Validate(parts[1]);
        if (!validation.IsValid)
        {
            return new GmailOperationResult(false, validation.Message);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return new GmailOperationResult(false, "Tài khoản không tồn tại hoặc đang bị khóa.");
        }

        var duplicateOwner = await FindOtherUserByCanonicalGmailAsync(userId, validation.CanonicalGmail, cancellationToken);
        if (duplicateOwner is not null)
        {
            return new GmailOperationResult(false, "Địa chỉ Gmail này đã được liên kết với một tài khoản khác.");
        }

        var now = DateTime.UtcNow;
        user.LinkedGmail = validation.NormalizedGmail;
        user.GmailVerifiedAtUtc = now;

        var pendingCodes = await db.EmailVerificationCodes
            .Where(c => c.UserId == userId && c.Purpose == EmailVerificationPurpose.LinkGmail && c.UsedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var item in pendingCodes)
        {
            item.UsedAtUtc = now;
        }

        db.Set<AuditLog>().Add(new AuditLog
        {
            ActorUserId = user.Id,
            Action = "VerifyGmailByLink",
            EntityType = nameof(UserAccount),
            EntityId = user.Id,
            Detail = $"Xác thực Gmail {validation.NormalizedGmail} qua liên kết 1 chạm trong email",
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(cancellationToken);
        return new GmailOperationResult(
            true,
            $"Xác thực thành công! Gmail {validation.NormalizedGmail} đã được liên kết chính thức với tài khoản {user.FullName} ({user.Email}).",
            GmailAddressValidator.MaskEmail(validation.NormalizedGmail));
    }

    public async Task<GmailCheckResult> CheckGmailAsync(
        string gmailInput,
        string? accountEmail = null,
        bool checkMailServer = true,
        CancellationToken cancellationToken = default)
    {
        var rawInput = (gmailInput ?? string.Empty).Trim();
        var validation = GmailAddressValidator.Validate(rawInput);

        bool? serverReachable = null;
        string? serverMessage = null;
        if (checkMailServer && validation.IsValid)
        {
            var serverStatus = await GmailAddressValidator.CheckGoogleMailServerAsync(cancellationToken);
            serverReachable = serverStatus.Reachable;
            serverMessage = serverStatus.Message;
        }

        UserAccount? matchedByGmail = null;
        if (validation.IsValid)
        {
            matchedByGmail = await FindUserByGmailAsync(validation.NormalizedGmail, validation.CanonicalGmail, cancellationToken);
        }

        UserAccount? matchedByAccount = null;
        var normalizedAccountEmail = string.IsNullOrWhiteSpace(accountEmail) ? null : accountEmail.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(normalizedAccountEmail))
        {
            matchedByAccount = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email.Trim().ToLower() == normalizedAccountEmail, cancellationToken);
        }

        bool? pairMatches = null;
        UserAccount? effectiveUser = matchedByGmail;
        if (normalizedAccountEmail is not null)
        {
            effectiveUser = matchedByAccount;
            if (matchedByAccount is not null && validation.IsValid)
            {
                var accountGmail = ResolveRecoverableGmail(matchedByAccount);
                var accountCanonical = GmailAddressValidator.CanonicalizeOrNull(accountGmail);
                pairMatches = accountCanonical is not null &&
                    string.Equals(accountCanonical, validation.CanonicalGmail, StringComparison.Ordinal);
            }
            else
            {
                pairMatches = false;
            }
        }

        var recoverableGmail = effectiveUser is null ? null : ResolveRecoverableGmail(effectiveUser);
        var canRecover = effectiveUser is not null && effectiveUser.IsActive && !string.IsNullOrWhiteSpace(recoverableGmail);

        string summary;
        if (!validation.IsValid)
        {
            summary = validation.Message;
        }
        else if (normalizedAccountEmail is not null)
        {
            if (matchedByAccount is null)
            {
                summary = $"Không tìm thấy tài khoản nào với email '{normalizedAccountEmail}' trong hệ thống.";
            }
            else if (pairMatches == true)
            {
                summary = matchedByAccount.IsGmailVerified
                    ? "Chính xác! Địa chỉ Gmail khớp hoàn toàn với tài khoản và đã được xác thực thực tế."
                    : "Địa chỉ Gmail khớp với tài khoản nhưng chưa xác thực. Bạn có thể bấm gửi email xác thực thực tế ngay bên dưới.";
            }
            else if (string.IsNullOrWhiteSpace(recoverableGmail))
            {
                summary = "Tài khoản tồn tại nhưng chưa liên kết địa chỉ Gmail nào. Vui lòng đăng nhập vào Hồ sơ cá nhân để liên kết Gmail.";
            }
            else
            {
                summary = $"Gmail bạn nhập KHÔNG khớp với Gmail đang liên kết của tài khoản này (Gmail hiện tại: {GmailAddressValidator.MaskEmail(recoverableGmail)}).";
            }
        }
        else if (matchedByGmail is null)
        {
            summary = "Định dạng Gmail hợp lệ chuẩn Google, nhưng địa chỉ này chưa gắn với tài khoản Campus nào. Bạn có thể gửi thư xác nhận thực tế để kiểm tra hộp thư.";
        }
        else if (!matchedByGmail.IsActive)
        {
            summary = "Địa chỉ Gmail có liên kết với một tài khoản nhưng tài khoản hiện đang bị khóa.";
        }
        else if (matchedByGmail.IsGmailVerified)
        {
            summary = "Thông tin Gmail chính xác! Địa chỉ này đã liên kết và xác thực với tài khoản Campus, sẵn sàng nhận thông báo & khôi phục mật khẩu.";
        }
        else
        {
            summary = "Địa chỉ Gmail có gắn với tài khoản Campus nhưng chưa xác thực. Hãy gửi email xác nhận thực tế để kích hoạt xác thực 1 chạm.";
        }

        return new GmailCheckResult
        {
            Input = rawInput,
            AccountEmailInput = normalizedAccountEmail,
            IsFormatValid = validation.IsValid,
            FormatMessage = validation.Message,
            NormalizedGmail = validation.IsValid ? validation.NormalizedGmail : null,
            MailServerReachable = serverReachable,
            MailServerMessage = serverMessage,
            AccountFound = effectiveUser is not null,
            MatchedRole = effectiveUser?.Role,
            MaskedAccountEmail = effectiveUser is null ? null : GmailAddressValidator.MaskEmail(effectiveUser.Email),
            MaskedLinkedGmail = recoverableGmail is null ? null : GmailAddressValidator.MaskEmail(recoverableGmail),
            IsAccountActive = effectiveUser?.IsActive ?? false,
            IsGmailLinked = !string.IsNullOrWhiteSpace(recoverableGmail),
            IsGmailVerified = effectiveUser?.IsGmailVerified ?? false,
            GmailVerifiedAtUtc = effectiveUser?.GmailVerifiedAtUtc,
            CanRecoverPassword = canRecover,
            PairMatchesAccount = pairMatches,
            SummaryMessage = summary
        };
    }

    public async Task<GmailOperationResult> RequestLinkCodeAsync(
        int userId,
        string gmail,
        CancellationToken cancellationToken = default,
        string? confirmEndpointUrl = null)
    {
        var validation = GmailAddressValidator.Validate(gmail);
        if (!validation.IsValid)
        {
            return new GmailOperationResult(false, validation.Message);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return new GmailOperationResult(false, "Không tìm thấy tài khoản hợp lệ.");
        }

        var duplicateOwner = await FindOtherUserByCanonicalGmailAsync(userId, validation.CanonicalGmail, cancellationToken);
        if (duplicateOwner is not null)
        {
            return new GmailOperationResult(false, "Địa chỉ Gmail này đã được liên kết với một tài khoản khác trong hệ thống.");
        }

        var cooldownError = await CheckResendCooldownAsync(userId, EmailVerificationPurpose.LinkGmail, cancellationToken);
        if (cooldownError is not null)
        {
            return new GmailOperationResult(false, cooldownError);
        }

        var previousCanonical = GmailAddressValidator.CanonicalizeOrNull(user.LinkedGmail);
        user.LinkedGmail = validation.NormalizedGmail;
        if (!string.Equals(previousCanonical, validation.CanonicalGmail, StringComparison.Ordinal))
        {
            user.GmailVerifiedAtUtc = null;
        }

        var (otp, expiresAtUtc) = await CreateOtpAsync(userId, validation.NormalizedGmail, EmailVerificationPurpose.LinkGmail, cancellationToken);
        var confirmLink = string.IsNullOrWhiteSpace(confirmEndpointUrl)
            ? null
            : CreateVerificationLink(user.Id, validation.NormalizedGmail, confirmEndpointUrl);

        var subject = "[Campus] Xác thực tài khoản Gmail của bạn";
        var plainBody = confirmLink is not null
            ? $"""
              Xin chào {user.FullName},

              Bạn vừa yêu cầu liên kết và xác thực địa chỉ Gmail ({validation.NormalizedGmail}) cho tài khoản Campus ({user.Email}).
              Cách 1 (nhanh nhất) — Bấm vào liên kết xác thực (hiệu lực 30 phút):
              {confirmLink}

              Cách 2 — Nhập mã xác thực OTP 6 chữ số (hiệu lực 10 phút): {otp}

              Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email này.
              """
            : $"""
              Xin chào {user.FullName},

              Bạn vừa yêu cầu liên kết và xác thực địa chỉ Gmail ({validation.NormalizedGmail}) cho tài khoản Campus ({user.Email}).
              Mã xác thực OTP 6 chữ số của bạn là: {otp}

              Mã có hiệu lực trong 10 phút. Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email này.
              """;

        var htmlBody = BuildEmailHtml(
            "Xác thực liên kết Gmail",
            user.FullName,
            $"Bạn vừa yêu cầu liên kết địa chỉ Gmail <strong>{System.Net.WebUtility.HtmlEncode(validation.NormalizedGmail)}</strong> với tài khoản Campus (<strong>{System.Net.WebUtility.HtmlEncode(user.Email)}</strong>).",
            otp,
            "Bạn có thể bấm trực tiếp nút Xác nhận Gmail ở trên (hiệu lực 30 phút) hoặc nhập mã 6 chữ số tại trang Hồ sơ cá nhân (hiệu lực 10 phút).",
            ctaLabel: confirmLink is not null ? "Xác nhận Gmail ngay" : null,
            ctaUrl: confirmLink);

        var sendOutcome = await emailSender.SendAsync(
            user.Id,
            validation.NormalizedGmail,
            EmailVerificationPurpose.LinkGmail,
            subject,
            plainBody,
            htmlBody,
            otp,
            cancellationToken);

        if (!sendOutcome.Succeeded)
        {
            return new GmailOperationResult(false, sendOutcome.Message, GmailAddressValidator.MaskEmail(validation.NormalizedGmail), sendOutcome.DeliveryMode);
        }

        var message = sendOutcome.DeliveryMode == EmailDeliveryMode.GmailSmtp
            ? $"Đã gửi email xác thực (gồm nút xác nhận 1 chạm và mã OTP 6 chữ số) tới {validation.NormalizedGmail}. Vui lòng mở hộp thư Gmail để xác nhận."
            : $"Đã tạo mã xác thực cho {validation.NormalizedGmail} (chế độ thử nghiệm Development — mã hiển thị ở khung xem trước bên dưới).";

        return new GmailOperationResult(
            true,
            message,
            GmailAddressValidator.MaskEmail(validation.NormalizedGmail),
            sendOutcome.DeliveryMode,
            sendOutcome.DevPreviewCode,
            expiresAtUtc);
    }

    public async Task<GmailOperationResult> SendVerificationInviteAsync(
        int targetUserId,
        int actingActorId,
        string? confirmEndpointUrl = null,
        CancellationToken cancellationToken = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, cancellationToken);
        if (user is null)
        {
            return new GmailOperationResult(false, "Không tìm thấy người dùng.");
        }

        var targetGmail = ResolveRecoverableGmail(user);
        if (string.IsNullOrWhiteSpace(targetGmail))
        {
            return new GmailOperationResult(false, $"Tài khoản {user.Email} chưa có địa chỉ Gmail hợp lệ (@gmail.com) để gửi xác thực.");
        }

        user.LinkedGmail = targetGmail;
        var (otp, expiresAtUtc) = await CreateOtpAsync(user.Id, targetGmail, EmailVerificationPurpose.LinkGmail, cancellationToken);
        var confirmLink = string.IsNullOrWhiteSpace(confirmEndpointUrl)
            ? null
            : CreateVerificationLink(user.Id, targetGmail, confirmEndpointUrl, TimeSpan.FromHours(24));

        var subject = "[Campus] Vui lòng xác thực địa chỉ Gmail tài khoản của bạn";
        var plainBody = confirmLink is not null
            ? $"Xin chào {user.FullName},\n\nPhòng đào tạo Campus gửi yêu cầu xác thực Gmail ({targetGmail}) cho tài khoản {user.Email}.\nBấm liên kết sau để xác thực ngay (hiệu lực 24 giờ): {confirmLink}\nHoặc nhập mã OTP 6 chữ số trong trang Hồ sơ: {otp}"
            : $"Xin chào {user.FullName},\n\nMã xác thực Gmail ({targetGmail}) cho tài khoản {user.Email} là: {otp}";

        var htmlBody = BuildEmailHtml(
            "Xác thực Gmail tài khoản Campus",
            user.FullName,
            $"Phòng đào tạo Campus mời bạn xác nhận địa chỉ Gmail <strong>{System.Net.WebUtility.HtmlEncode(targetGmail)}</strong> cho tài khoản <strong>{System.Net.WebUtility.HtmlEncode(user.Email)}</strong> để nhận thông báo lịch học, điểm danh, điểm thi và tự khôi phục mật khẩu.",
            otp,
            "Liên kết xác nhận có hiệu lực 24 giờ; mã OTP có hiệu lực 10 phút.",
            ctaLabel: confirmLink is not null ? "Xác nhận Gmail ngay" : null,
            ctaUrl: confirmLink);

        var outcome = await emailSender.SendAsync(
            user.Id,
            targetGmail,
            EmailVerificationPurpose.LinkGmail,
            subject,
            plainBody,
            htmlBody,
            otp,
            cancellationToken);

        db.Set<AuditLog>().Add(new AuditLog
        {
            ActorUserId = actingActorId,
            Action = "SendGmailVerifyInvite",
            EntityType = nameof(UserAccount),
            EntityId = user.Id,
            Detail = $"Gửi email xác thực Gmail tới {targetGmail} ({outcome.DeliveryMode})",
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);

        return new GmailOperationResult(
            outcome.Succeeded,
            outcome.Succeeded
                ? $"Đã gửi email kèm nút xác thực 1 chạm tới {targetGmail}."
                : outcome.Message,
            GmailAddressValidator.MaskEmail(targetGmail),
            outcome.DeliveryMode,
            outcome.DevPreviewCode,
            expiresAtUtc);
    }

    public async Task<GmailOperationResult> SendLiveVerificationProbeAsync(
        string gmail,
        string? confirmEndpointUrl = null,
        CancellationToken cancellationToken = default)
    {
        var validation = GmailAddressValidator.Validate(gmail);
        if (!validation.IsValid)
        {
            return new GmailOperationResult(false, validation.Message);
        }

        var matched = await FindUserByGmailAsync(validation.NormalizedGmail, validation.CanonicalGmail, cancellationToken);
        if (matched is not null && matched.IsActive && !matched.IsGmailVerified)
        {
            var cooldownError = await CheckResendCooldownAsync(matched.Id, EmailVerificationPurpose.LinkGmail, cancellationToken);
            if (cooldownError is not null)
            {
                return new GmailOperationResult(false, cooldownError);
            }

            var (otp, expiresAtUtc) = await CreateOtpAsync(matched.Id, validation.NormalizedGmail, EmailVerificationPurpose.LinkGmail, cancellationToken);
            var confirmLink = string.IsNullOrWhiteSpace(confirmEndpointUrl)
                ? null
                : CreateVerificationLink(matched.Id, validation.NormalizedGmail, confirmEndpointUrl);

            var subject = "[Campus] Xác nhận địa chỉ Gmail đang hoạt động";
            var plainBody = confirmLink is not null
                ? $"Xin chào {matched.FullName},\n\nBạn vừa kiểm tra và xác nhận địa chỉ Gmail {validation.NormalizedGmail} trên Cổng học vụ Campus.\nBấm liên kết này để xác thực ngay cho tài khoản {matched.Email}: {confirmLink}\nMã OTP 6 chữ số: {otp}"
                : $"Xin chào {matched.FullName},\n\nMã xác thực Gmail {validation.NormalizedGmail} là: {otp}";
            var htmlBody = BuildEmailHtml(
                "Xác nhận Gmail đang hoạt động",
                matched.FullName,
                $"Địa chỉ Gmail <strong>{System.Net.WebUtility.HtmlEncode(validation.NormalizedGmail)}</strong> khớp với tài khoản Campus <strong>{System.Net.WebUtility.HtmlEncode(matched.Email)}</strong>. Bấm nút bên dưới để hoàn tất xác thực thực tế.",
                otp,
                "Sau khi xác thực, bạn sẽ nhận đầy đủ thông báo học vụ và có thể tự đặt lại mật khẩu bất cứ lúc nào.",
                ctaLabel: confirmLink is not null ? "Xác nhận Gmail ngay" : null,
                ctaUrl: confirmLink);

            var sendOutcome = await emailSender.SendAsync(
                matched.Id,
                validation.NormalizedGmail,
                EmailVerificationPurpose.LinkGmail,
                subject,
                plainBody,
                htmlBody,
                otp,
                cancellationToken);

            return new GmailOperationResult(
                sendOutcome.Succeeded,
                sendOutcome.Succeeded
                    ? $"Đã gửi email xác nhận thực tế kèm nút xác thực 1 chạm tới {validation.NormalizedGmail}. Hãy mở hộp thư Gmail và bấm xác nhận!"
                    : sendOutcome.Message,
                GmailAddressValidator.MaskEmail(validation.NormalizedGmail),
                sendOutcome.DeliveryMode,
                sendOutcome.DevPreviewCode,
                expiresAtUtc);
        }

        var nowLocal = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm:ss");
        var probeSubject = "[Campus] Xác nhận hộp thư Gmail nhận thông báo thành công";
        var probePlain = $"Xin chào,\n\nĐây là email kiểm tra thực tế từ Cổng học vụ Campus lúc {nowLocal} (GMT+7).\nHộp thư {validation.NormalizedGmail} đã nhận thư thành công và có thể dùng để liên kết tài khoản Campus.";
        var probeHtml = BuildEmailHtml(
            "Hộp thư Gmail hoạt động chính xác",
            matched?.FullName ?? "Bạn",
            $"Email kiểm tra thực tế từ <strong>Cổng học vụ Campus</strong> lúc {nowLocal} (GMT+7). Nếu bạn nhìn thấy thư này trong hộp thư <strong>{System.Net.WebUtility.HtmlEncode(validation.NormalizedGmail)}</strong>, địa chỉ Gmail này hoàn toàn chính xác và nhận thông báo bình thường.",
            "VERIFIED",
            "Bạn có thể liên kết địa chỉ Gmail này trong mục Hồ sơ cá nhân để nhận thông báo điểm danh, lịch thi, bảng điểm và khôi phục mật khẩu.");

        var outcome = await emailSender.SendAsync(
            matched?.Id,
            validation.NormalizedGmail,
            "GmailProbe",
            probeSubject,
            probePlain,
            probeHtml,
            "VERIFIED",
            cancellationToken);

        return new GmailOperationResult(
            outcome.Succeeded,
            outcome.Succeeded
                ? $"Đã gửi email kiểm tra thực tế tới {validation.NormalizedGmail}. Hãy kiểm tra hộp thư đến Gmail của bạn (nếu địa chỉ không tồn tại, Gmail sẽ trả thư báo lỗi về hộp thư gửi đi)."
                : outcome.Message,
            GmailAddressValidator.MaskEmail(validation.NormalizedGmail),
            outcome.DeliveryMode,
            outcome.DevPreviewCode);
    }

    public async Task<GmailOperationResult> VerifyLinkCodeAsync(
        int userId,
        string gmail,
        string code,
        CancellationToken cancellationToken = default)
    {
        var validation = GmailAddressValidator.Validate(gmail);
        if (!validation.IsValid)
        {
            return new GmailOperationResult(false, validation.Message);
        }

        var cleanCode = CleanOtp(code);
        if (cleanCode.Length != 6)
        {
            return new GmailOperationResult(false, "Mã xác thực phải gồm đúng 6 chữ số.");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return new GmailOperationResult(false, "Không tìm thấy tài khoản hợp lệ.");
        }

        var duplicateOwner = await FindOtherUserByCanonicalGmailAsync(userId, validation.CanonicalGmail, cancellationToken);
        if (duplicateOwner is not null)
        {
            return new GmailOperationResult(false, "Địa chỉ Gmail này đã được tài khoản khác sử dụng.");
        }

        var verification = await VerifyActiveOtpAsync(userId, EmailVerificationPurpose.LinkGmail, validation.CanonicalGmail, cleanCode, cancellationToken);
        if (!verification.Succeeded)
        {
            return new GmailOperationResult(false, verification.Message);
        }

        var now = DateTime.UtcNow;
        user.LinkedGmail = validation.NormalizedGmail;
        user.GmailVerifiedAtUtc = now;

        db.Set<AuditLog>().Add(new AuditLog
        {
            ActorUserId = user.Id,
            Action = "VerifyGmail",
            EntityType = nameof(UserAccount),
            EntityId = user.Id,
            Detail = $"Xác thực liên kết Gmail {validation.NormalizedGmail}",
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(cancellationToken);
        return new GmailOperationResult(true, $"Đã xác thực và liên kết thành công tài khoản Gmail {validation.NormalizedGmail}!");
    }

    public async Task<GmailOperationResult> UnlinkGmailAsync(int userId, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return new GmailOperationResult(false, "Không tìm thấy tài khoản.");
        }

        var previous = user.LinkedGmail;
        user.LinkedGmail = null;
        user.GmailVerifiedAtUtc = null;

        var pendingCodes = await db.EmailVerificationCodes
            .Where(c => c.UserId == userId && c.Purpose == EmailVerificationPurpose.LinkGmail && c.UsedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var item in pendingCodes)
        {
            item.UsedAtUtc = DateTime.UtcNow;
        }

        if (!string.IsNullOrWhiteSpace(previous))
        {
            db.Set<AuditLog>().Add(new AuditLog
            {
                ActorUserId = user.Id,
                Action = "UnlinkGmail",
                EntityType = nameof(UserAccount),
                EntityId = user.Id,
                Detail = $"Gỡ liên kết Gmail {previous}",
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return new GmailOperationResult(true, "Đã gỡ liên kết Gmail khỏi tài khoản.");
    }

    public async Task<GmailOperationResult> RequestPasswordResetAsync(
        string accountOrGmail,
        string? confirmGmail = null,
        CancellationToken cancellationToken = default)
    {
        var raw = (accountOrGmail ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new GmailOperationResult(false, "Vui lòng nhập email tài khoản hoặc địa chỉ Gmail đã liên kết.");
        }

        var user = await FindUserByAccountOrGmailAsync(raw, cancellationToken);
        if (user is null)
        {
            return new GmailOperationResult(false,
                "Không tìm thấy tài khoản Campus nào khớp với email/Gmail bạn vừa nhập. Hãy kiểm tra lại chính tả hoặc dùng công cụ Kiểm tra Gmail.");
        }

        if (!user.IsActive)
        {
            return new GmailOperationResult(false, "Tài khoản này hiện đang bị khóa. Vui lòng liên hệ quản trị viên.");
        }

        var targetGmail = ResolveRecoverableGmail(user);
        if (string.IsNullOrWhiteSpace(targetGmail))
        {
            return new GmailOperationResult(false,
                "Tài khoản này chưa liên kết với địa chỉ Gmail hợp lệ (@gmail.com) nên chưa thể tự nhận mã khôi phục. Vui lòng liên hệ phòng đào tạo/Admin để được hỗ trợ.");
        }

        if (!string.IsNullOrWhiteSpace(confirmGmail))
        {
            var confirmValidation = GmailAddressValidator.Validate(confirmGmail);
            if (!confirmValidation.IsValid)
            {
                return new GmailOperationResult(false, $"Gmail xác nhận không hợp lệ: {confirmValidation.Message}");
            }

            var targetCanonical = GmailAddressValidator.CanonicalizeOrNull(targetGmail);
            if (!string.Equals(targetCanonical, confirmValidation.CanonicalGmail, StringComparison.Ordinal))
            {
                return new GmailOperationResult(false,
                    $"Địa chỉ Gmail xác nhận không khớp với Gmail đã liên kết của tài khoản ({GmailAddressValidator.MaskEmail(targetGmail)}).");
            }
        }

        var cooldownError = await CheckResendCooldownAsync(user.Id, EmailVerificationPurpose.PasswordReset, cancellationToken);
        if (cooldownError is not null)
        {
            return new GmailOperationResult(false, cooldownError, GmailAddressValidator.MaskEmail(targetGmail));
        }

        return await DispatchPasswordResetCodeAsync(user, targetGmail, actorUserId: null, cancellationToken);
    }

    public async Task<GmailOperationResult> AdminSendPasswordResetAsync(
        int targetUserId,
        int actingAdminId,
        CancellationToken cancellationToken = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, cancellationToken);
        if (user is null)
        {
            return new GmailOperationResult(false, "Không tìm thấy người dùng.");
        }

        if (!user.IsActive)
        {
            return new GmailOperationResult(false, "Tài khoản đang bị khóa, hãy mở khóa trước khi gửi mã khôi phục.");
        }

        var targetGmail = ResolveRecoverableGmail(user);
        if (string.IsNullOrWhiteSpace(targetGmail))
        {
            return new GmailOperationResult(false,
                $"Tài khoản {user.Email} chưa liên kết Gmail hợp lệ (@gmail.com) để nhận mã khôi phục.");
        }

        return await DispatchPasswordResetCodeAsync(user, targetGmail, actorUserId: actingAdminId, cancellationToken);
    }

    public async Task<GmailOperationResult> ResetPasswordWithCodeAsync(
        string accountOrGmail,
        string code,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var raw = (accountOrGmail ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new GmailOperationResult(false, "Vui lòng nhập email tài khoản hoặc Gmail.");
        }

        var cleanCode = CleanOtp(code);
        if (cleanCode.Length != 6)
        {
            return new GmailOperationResult(false, "Mã khôi phục mật khẩu phải gồm đúng 6 chữ số.");
        }

        if (string.IsNullOrEmpty(newPassword) || newPassword.Length is < 6 or > 128)
        {
            return new GmailOperationResult(false, "Mật khẩu mới phải từ 6 đến 128 ký tự.");
        }

        var user = await FindUserByAccountOrGmailAsync(raw, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return new GmailOperationResult(false, "Tài khoản không tồn tại hoặc đang bị khóa.");
        }

        var targetGmail = ResolveRecoverableGmail(user);
        var targetCanonical = GmailAddressValidator.CanonicalizeOrNull(targetGmail);
        var verification = await VerifyActiveOtpAsync(user.Id, EmailVerificationPurpose.PasswordReset, targetCanonical, cleanCode, cancellationToken);
        if (!verification.Succeeded)
        {
            return new GmailOperationResult(false, verification.Message);
        }

        var now = DateTime.UtcNow;
        user.PasswordHash = passwordHasher.Hash(newPassword);
        user.MustChangePassword = false;
        user.TokenVersion = Guid.NewGuid().ToString("N");

        if (!string.IsNullOrWhiteSpace(targetGmail))
        {
            user.LinkedGmail = targetGmail;
            user.GmailVerifiedAtUtc ??= now;
        }

        db.Set<AuditLog>().Add(new AuditLog
        {
            ActorUserId = user.Id,
            Action = "PasswordResetViaGmail",
            EntityType = nameof(UserAccount),
            EntityId = user.Id,
            Detail = $"Đặt lại mật khẩu thành công qua mã OTP gửi tới {targetGmail}",
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(cancellationToken);

        // Send security alert email if SMTP is live
        if (!string.IsNullOrWhiteSpace(targetGmail))
        {
            var smtp = await emailSender.GetSettingsAsync(cancellationToken);
            if (smtp.IsConfiguredForLiveDelivery)
            {
                var localTime = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm");
                await emailSender.SendAsync(
                    user.Id,
                    targetGmail,
                    "SecurityAlert",
                    "[Campus] Thông báo bảo mật: Mật khẩu của bạn vừa được đặt lại",
                    $"Xin chào {user.FullName},\n\nMật khẩu cho tài khoản Campus ({user.Email}) vừa được đặt lại thành công lúc {localTime} (GMT+7).\nTất cả các phiên đăng nhập cũ đã bị đăng xuất. Nếu không phải bạn thực hiện, vui lòng liên hệ quản trị viên ngay lập tức.",
                    BuildEmailHtml(
                        "Cảnh báo bảo mật tài khoản",
                        user.FullName,
                        $"Mật khẩu cho tài khoản <strong>{System.Net.WebUtility.HtmlEncode(user.Email)}</strong> vừa được đặt lại thành công lúc <strong>{localTime} (GMT+7)</strong>.",
                        "ĐÃ CẬP NHẬT",
                        "Tất cả phiên đăng nhập cũ đã tự động bị hủy. Nếu bạn không thực hiện thao tác này, hãy báo ngay cho phòng đào tạo."),
                    cancellationToken: cancellationToken);
            }
        }

        return new GmailOperationResult(true, "Đặt lại mật khẩu thành công! Bạn có thể đăng nhập bằng mật khẩu mới ngay bây giờ.");
    }

    public async Task<GmailOperationResult> SendTestEmailAsync(
        string recipientGmail,
        int actingAdminId,
        CancellationToken cancellationToken = default)
    {
        var validation = GmailAddressValidator.Validate(recipientGmail);
        if (!validation.IsValid)
        {
            return new GmailOperationResult(false, validation.Message);
        }

        var subject = "[Campus] Kiểm tra kết nối Gmail SMTP thành công";
        var nowLocal = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm:ss");
        var plainBody = $"Xin chào,\n\nĐây là email kiểm tra từ hệ thống Cổng học vụ Campus lúc {nowLocal} (GMT+7).\nNếu bạn nhận được thư này, kết nối Gmail SMTP đã hoạt động chính xác.";
        var htmlBody = BuildEmailHtml(
            "Kiểm tra kết nối Gmail SMTP",
            "Quản trị viên Campus",
            $"Đây là email kiểm tra gửi lúc <strong>{nowLocal} (GMT+7)</strong>. Nếu bạn nhận được thư này trong hộp thư Gmail, hệ thống đã sẵn sàng gửi mã xác thực, khôi phục mật khẩu và thông báo học vụ thực tế.",
            "OK-SMTP",
            "Bạn có thể quay lại hệ thống Campus để gửi thông báo học vụ và xác thực Gmail cho sinh viên, giảng viên.");

        var outcome = await emailSender.SendAsync(
            actingAdminId,
            validation.NormalizedGmail,
            "SmtpTest",
            subject,
            plainBody,
            htmlBody,
            otpForDevPreview: "OK-SMTP",
            cancellationToken);

        return new GmailOperationResult(
            outcome.Succeeded,
            outcome.Message,
            GmailAddressValidator.MaskEmail(validation.NormalizedGmail),
            outcome.DeliveryMode,
            outcome.DevPreviewCode);
    }

    private async Task<GmailOperationResult> DispatchPasswordResetCodeAsync(
        UserAccount user,
        string targetGmail,
        int? actorUserId,
        CancellationToken cancellationToken)
    {
        var (otp, expiresAtUtc) = await CreateOtpAsync(user.Id, targetGmail, EmailVerificationPurpose.PasswordReset, cancellationToken);

        var subject = "[Campus] Mã xác thực khôi phục mật khẩu";
        var plainBody = $"""
            Xin chào {user.FullName},

            Hệ thống nhận được yêu cầu đặt lại mật khẩu cho tài khoản Campus: {user.Email}.
            Mã xác thực OTP 6 chữ số của bạn là: {otp}

            Mã có hiệu lực trong 10 phút và chỉ sử dụng được một lần.
            Nếu bạn không yêu cầu khôi phục mật khẩu, vui lòng bỏ qua email này và không chia sẻ mã cho bất kỳ ai.
            """;
        var htmlBody = BuildEmailHtml(
            "Khôi phục mật khẩu Campus",
            user.FullName,
            $"Hệ thống nhận được yêu cầu đặt lại mật khẩu cho tài khoản <strong>{System.Net.WebUtility.HtmlEncode(user.Email)}</strong>.",
            otp,
            "Mã có hiệu lực trong 10 phút và chỉ dùng một lần. Không chia sẻ mã này với người khác.");

        var sendOutcome = await emailSender.SendAsync(
            user.Id,
            targetGmail,
            EmailVerificationPurpose.PasswordReset,
            subject,
            plainBody,
            htmlBody,
            otp,
            cancellationToken);

        if (actorUserId.HasValue)
        {
            db.Set<AuditLog>().Add(new AuditLog
            {
                ActorUserId = actorUserId.Value,
                Action = "AdminRequestPasswordReset",
                EntityType = nameof(UserAccount),
                EntityId = user.Id,
                Detail = $"Admin gửi mã khôi phục mật khẩu tới {targetGmail} ({sendOutcome.DeliveryMode})",
                CreatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        if (!sendOutcome.Succeeded)
        {
            return new GmailOperationResult(false, sendOutcome.Message, GmailAddressValidator.MaskEmail(targetGmail), sendOutcome.DeliveryMode);
        }

        var masked = GmailAddressValidator.MaskEmail(targetGmail);
        var message = sendOutcome.DeliveryMode == EmailDeliveryMode.GmailSmtp
            ? $"Đã gửi mã khôi phục 6 chữ số tới Gmail {masked}. Vui lòng mở Gmail lấy mã và đặt mật khẩu mới trong 10 phút."
            : $"Đã tạo mã khôi phục cho Gmail {masked} (chế độ thử nghiệm Development — xem mã ở khung bên dưới).";

        return new GmailOperationResult(true, message, masked, sendOutcome.DeliveryMode, sendOutcome.DevPreviewCode, expiresAtUtc);
    }

    private async Task<(string Otp, DateTime ExpiresAtUtc)> CreateOtpAsync(
        int userId,
        string targetGmail,
        string purpose,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var previousCodes = await db.EmailVerificationCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.UsedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var previous in previousCodes)
        {
            previous.UsedAtUtc = now;
        }

        var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
        var expiresAtUtc = now.Add(OtpLifetime);
        db.EmailVerificationCodes.Add(new EmailVerificationCode
        {
            UserId = userId,
            TargetGmail = targetGmail,
            Purpose = purpose,
            CodeHash = HashOtp(userId, purpose, targetGmail, otp),
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAtUtc,
            FailedAttempts = 0
        });
        await db.SaveChangesAsync(cancellationToken);
        return (otp, expiresAtUtc);
    }

    private async Task<(bool Succeeded, string Message)> VerifyActiveOtpAsync(
        int userId,
        string purpose,
        string? expectedCanonicalGmail,
        string cleanCode,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var latest = await db.EmailVerificationCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.UsedAtUtc == null)
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenByDescending(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (latest is null)
        {
            return (false, "Không có mã xác thực nào đang chờ. Vui lòng yêu cầu gửi mã mới.");
        }

        if (latest.ExpiresAtUtc < now)
        {
            latest.UsedAtUtc = now;
            await db.SaveChangesAsync(cancellationToken);
            return (false, "Mã xác thực đã hết hạn (quá 10 phút). Vui lòng yêu cầu gửi mã mới.");
        }

        if (latest.FailedAttempts >= MaxVerificationAttempts)
        {
            latest.UsedAtUtc = now;
            await db.SaveChangesAsync(cancellationToken);
            return (false, "Bạn đã nhập sai mã quá nhiều lần. Vui lòng yêu cầu gửi mã mới.");
        }

        if (expectedCanonicalGmail is not null)
        {
            var codeCanonical = GmailAddressValidator.CanonicalizeOrNull(latest.TargetGmail);
            if (!string.Equals(codeCanonical, expectedCanonicalGmail, StringComparison.Ordinal))
            {
                return (false, "Mã xác thực không áp dụng cho địa chỉ Gmail này. Hãy gửi lại mã cho đúng Gmail mới.");
            }
        }

        var expectedHash = HashOtp(userId, purpose, latest.TargetGmail, cleanCode);
        var match = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(latest.CodeHash),
            Encoding.UTF8.GetBytes(expectedHash));

        if (!match)
        {
            latest.FailedAttempts++;
            if (latest.FailedAttempts >= MaxVerificationAttempts)
            {
                latest.UsedAtUtc = now;
            }
            await db.SaveChangesAsync(cancellationToken);
            var remaining = Math.Max(0, MaxVerificationAttempts - latest.FailedAttempts);
            return (false, remaining > 0
                ? $"Mã xác thực không chính xác (còn {remaining} lần thử)."
                : "Bạn đã nhập sai quá số lần cho phép. Vui lòng yêu cầu gửi mã mới.");
        }

        latest.UsedAtUtc = now;
        return (true, "Hợp lệ");
    }

    private async Task<string?> CheckResendCooldownAsync(int userId, string purpose, CancellationToken cancellationToken)
    {
        var latest = await db.EmailVerificationCodes.AsNoTracking()
            .Where(c => c.UserId == userId && c.Purpose == purpose)
            .OrderByDescending(c => c.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        if (latest is null)
        {
            return null;
        }

        var elapsed = DateTime.UtcNow - latest.CreatedAtUtc;
        if (elapsed < ResendCooldown)
        {
            var waitSeconds = Math.Max(1, (int)Math.Ceiling((ResendCooldown - elapsed).TotalSeconds));
            return $"Vui lòng đợi {waitSeconds} giây trước khi yêu cầu gửi lại mã mới.";
        }

        return null;
    }

    private async Task<UserAccount?> FindUserByAccountOrGmailAsync(string normalizedInput, CancellationToken cancellationToken)
    {
        var exact = await db.Users.FirstOrDefaultAsync(
            u => u.Email.Trim().ToLower() == normalizedInput
                 || (u.LinkedGmail != null && u.LinkedGmail.Trim().ToLower() == normalizedInput),
            cancellationToken);
        if (exact is not null)
        {
            return exact;
        }

        var canonical = GmailAddressValidator.CanonicalizeOrNull(normalizedInput);
        if (canonical is null)
        {
            return null;
        }

        return await FindUserByGmailAsync(normalizedInput, canonical, cancellationToken);
    }

    private async Task<UserAccount?> FindUserByGmailAsync(
        string normalizedGmail,
        string canonicalGmail,
        CancellationToken cancellationToken)
    {
        var direct = await db.Users.FirstOrDefaultAsync(
            u => (u.LinkedGmail != null && u.LinkedGmail.Trim().ToLower() == normalizedGmail)
                 || u.Email.Trim().ToLower() == normalizedGmail,
            cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        var candidates = await db.Users
            .Where(u => (u.LinkedGmail != null && (u.LinkedGmail.ToLower().EndsWith("@gmail.com") || u.LinkedGmail.ToLower().EndsWith("@googlemail.com")))
                     || u.Email.ToLower().EndsWith("@gmail.com")
                     || u.Email.ToLower().EndsWith("@googlemail.com"))
            .ToListAsync(cancellationToken);

        return candidates.FirstOrDefault(u =>
            string.Equals(GmailAddressValidator.CanonicalizeOrNull(u.LinkedGmail), canonicalGmail, StringComparison.Ordinal)
            || string.Equals(GmailAddressValidator.CanonicalizeOrNull(u.Email), canonicalGmail, StringComparison.Ordinal));
    }

    private async Task<UserAccount?> FindOtherUserByCanonicalGmailAsync(
        int excludedUserId,
        string canonicalGmail,
        CancellationToken cancellationToken)
    {
        var candidates = await db.Users.AsNoTracking()
            .Where(u => u.Id != excludedUserId &&
                        ((u.LinkedGmail != null && (u.LinkedGmail.ToLower().EndsWith("@gmail.com") || u.LinkedGmail.ToLower().EndsWith("@googlemail.com")))
                         || u.Email.ToLower().EndsWith("@gmail.com")
                         || u.Email.ToLower().EndsWith("@googlemail.com")))
            .ToListAsync(cancellationToken);

        return candidates.FirstOrDefault(u =>
            string.Equals(GmailAddressValidator.CanonicalizeOrNull(u.LinkedGmail), canonicalGmail, StringComparison.Ordinal)
            || string.Equals(GmailAddressValidator.CanonicalizeOrNull(u.Email), canonicalGmail, StringComparison.Ordinal));
    }

    internal static string? ResolveRecoverableGmail(UserAccount user)
    {
        if (GmailAddressValidator.TryValidate(user.LinkedGmail, out var linked))
        {
            return linked.NormalizedGmail;
        }

        if (GmailAddressValidator.TryValidate(user.Email, out var loginGmail))
        {
            return loginGmail.NormalizedGmail;
        }

        return null;
    }

    private static string CleanOtp(string? code) =>
        new((code ?? string.Empty).Where(char.IsDigit).ToArray());

    private static string HashOtp(int userId, string purpose, string targetGmail, string otp)
    {
        var payload = $"{userId}|{purpose}|{targetGmail.Trim().ToLowerInvariant()}|{otp}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes);
    }

    internal static string BuildEmailHtml(
        string title,
        string fullName,
        string leadHtml,
        string? highlightBadge,
        string footer,
        string? detailsHtml = null,
        string? ctaLabel = null,
        string? ctaUrl = null)
    {
        var encodedTitle = System.Net.WebUtility.HtmlEncode(title);
        var encodedName = System.Net.WebUtility.HtmlEncode(fullName);
        var encodedFooter = System.Net.WebUtility.HtmlEncode(footer);
        var badgeBlock = string.IsNullOrWhiteSpace(highlightBadge)
            ? string.Empty
            : $"""
               <div style="text-align:center;padding:18px;background:#eaf0ee;border-radius:10px;margin:16px 0;">
                 <div style="font-size:12px;color:#50645d;margin-bottom:6px;letter-spacing:0.06em;">MÃ XÁC THỰC / TRẠNG THÁI</div>
                 <div style="font-family:Consolas,monospace;font-size:28px;font-weight:700;letter-spacing:0.18em;color:#102e26;">{System.Net.WebUtility.HtmlEncode(highlightBadge)}</div>
               </div>
               """;

        var ctaBlock = !string.IsNullOrWhiteSpace(ctaLabel) && !string.IsNullOrWhiteSpace(ctaUrl)
            ? $"""
               <div style="text-align:center;margin:22px 0;">
                 <a href="{System.Net.WebUtility.HtmlEncode(ctaUrl)}" style="display:inline-block;padding:12px 24px;background:#216d57;color:#ffffff;text-decoration:none;border-radius:8px;font-weight:600;font-size:15px;">{System.Net.WebUtility.HtmlEncode(ctaLabel)}</a>
               </div>
               """
            : string.Empty;

        var detailsBlock = string.IsNullOrWhiteSpace(detailsHtml)
            ? string.Empty
            : $"""<div style="background:#f8faf9;border:1px solid #d8e2df;border-radius:10px;padding:14px 16px;margin:16px 0;font-size:14px;line-height:1.6;color:#172520;">{detailsHtml}</div>""";

        return $"""
            <!DOCTYPE html>
            <html lang="vi">
            <body style="margin:0;padding:24px;background:#f4f7f6;font-family:'Segoe UI',system-ui,sans-serif;color:#172520;">
              <div style="max-width:560px;margin:0 auto;background:#ffffff;border:1px solid #d8e2df;border-radius:14px;overflow:hidden;">
                <div style="background:#102e26;color:#f4faf7;padding:20px 24px;">
                  <div style="font-size:12px;letter-spacing:0.08em;text-transform:uppercase;color:#8fddbf;">Cổng học vụ Campus</div>
                  <h1 style="margin:6px 0 0;font-size:20px;font-weight:600;">{encodedTitle}</h1>
                </div>
                <div style="padding:24px;">
                  <p style="margin:0 0 12px;">Xin chào <strong>{encodedName}</strong>,</p>
                  <p style="margin:0 0 14px;line-height:1.65;color:#3d5049;">{leadHtml}</p>
                  {detailsBlock}
                  {ctaBlock}
                  {badgeBlock}
                  <p style="margin:18px 0 0;font-size:13px;line-height:1.6;color:#50645d;">{encodedFooter}</p>
                </div>
                <div style="padding:12px 24px;background:#f4f7f6;border-top:1px solid #e2eae7;font-size:12px;color:#50645d;">
                  Email được gửi tự động từ hệ thống quản lý đào tạo Campus.
                </div>
              </div>
            </body>
            </html>
            """;
    }
}
