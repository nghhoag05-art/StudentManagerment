using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Application.Services;

public sealed class GmailNotificationService(
    ApplicationDbContext db,
    IGmailEmailSender emailSender,
    IGmailAccountService gmailAccountService,
    ILogger<GmailNotificationService> logger) : IGmailNotificationService
{
    private const string KeyWelcome = "Notify.WelcomeAndVerify";
    private const string KeyEnrollment = "Notify.Enrollment";
    private const string KeyAttendance = "Notify.Attendance";
    private const string KeyGrade = "Notify.GradePublished";
    private const string KeyScheduleExam = "Notify.ScheduleAndExam";
    private const string KeyRequest = "Notify.AcademicRequest";
    private const string KeySecurity = "Notify.SecurityAlerts";

    private static readonly string[] AllKeys =
    [
        KeyWelcome, KeyEnrollment, KeyAttendance, KeyGrade, KeyScheduleExam, KeyRequest, KeySecurity
    ];

    public async Task<NotificationPreferences> GetPreferencesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Set<PortalSetting>().AsNoTracking()
            .Where(x => Enumerable.Contains(AllKeys, x.Key))
            .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);

        bool Read(string key) => !rows.TryGetValue(key, out var val) || !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase);

        return new NotificationPreferences
        {
            WelcomeAndVerify = Read(KeyWelcome),
            Enrollment = Read(KeyEnrollment),
            Attendance = Read(KeyAttendance),
            GradePublished = Read(KeyGrade),
            ScheduleAndExam = Read(KeyScheduleExam),
            AcademicRequest = Read(KeyRequest),
            SecurityAlerts = Read(KeySecurity)
        };
    }

    public async Task SavePreferencesAsync(NotificationPreferences preferences, CancellationToken cancellationToken = default)
    {
        var existing = await db.Set<PortalSetting>()
            .Where(x => Enumerable.Contains(AllKeys, x.Key))
            .ToDictionaryAsync(x => x.Key, cancellationToken);

        void Put(string key, bool value)
        {
            var raw = value ? "true" : "false";
            if (existing.TryGetValue(key, out var row))
                row.Value = raw;
            else
                db.Set<PortalSetting>().Add(new PortalSetting { Key = key, Value = raw });
        }

        Put(KeyWelcome, preferences.WelcomeAndVerify);
        Put(KeyEnrollment, preferences.Enrollment);
        Put(KeyAttendance, preferences.Attendance);
        Put(KeyGrade, preferences.GradePublished);
        Put(KeyScheduleExam, preferences.ScheduleAndExam);
        Put(KeyRequest, preferences.AcademicRequest);
        Put(KeySecurity, preferences.SecurityAlerts);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> NotifyAccountCreatedAsync(
        int userId,
        string? profileCode,
        string roleLabel,
        string? confirmEndpointUrl,
        CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.WelcomeAndVerify, cancellationToken))
            return false;

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        var targetGmail = user is null ? null : GmailAccountService.ResolveRecoverableGmail(user);
        if (user is null || string.IsNullOrWhiteSpace(targetGmail))
            return false;

        var verifyLink = string.IsNullOrWhiteSpace(confirmEndpointUrl)
            ? null
            : gmailAccountService.CreateVerificationLink(user.Id, targetGmail, confirmEndpointUrl, TimeSpan.FromHours(24));

        var codeLine = string.IsNullOrWhiteSpace(profileCode) ? "" : $"\n- Mã hồ sơ: {profileCode}";
        var codeRow = string.IsNullOrWhiteSpace(profileCode) ? "" : $"<div><strong>Mã hồ sơ:</strong> {Encode(profileCode)}</div>";
        var subject = $"[Campus] Chào mừng {user.FullName} — Xác thực Gmail tài khoản {roleLabel}";
        var plain = $"""
            Xin chào {user.FullName},

            Tài khoản {roleLabel} trên Cổng học vụ Campus của bạn đã được khởi tạo:
            - Email đăng nhập: {user.Email}{codeLine}
            - Gmail liên kết: {targetGmail}

            {(verifyLink is not null ? $"Bấm vào liên kết sau để xác thực Gmail của bạn (hiệu lực 24 giờ):\n{verifyLink}\n\n" : "")}Khi đăng nhập lần đầu, hệ thống sẽ yêu cầu bạn đổi mật khẩu ban đầu để bảo mật tài khoản.
            """;
        var details = $"""
            <div><strong>Vai trò:</strong> {Encode(roleLabel)}</div>
            {codeRow}
            <div><strong>Email đăng nhập:</strong> {Encode(user.Email)}</div>
            <div><strong>Gmail nhận thông báo:</strong> {Encode(targetGmail)}</div>
            """;
        var html = GmailAccountService.BuildEmailHtml(
            "Chào mừng đến với Cổng học vụ Campus",
            user.FullName,
            $"Hồ sơ và tài khoản <strong>{Encode(roleLabel)}</strong> của bạn vừa được phòng đào tạo khởi tạo thành công.",
            null,
            "Liên kết xác nhận Gmail có hiệu lực 24 giờ. Sau khi xác thực, bạn sẽ nhận thông báo lịch học, điểm danh, kết quả học tập và có thể tự khôi phục mật khẩu.",
            detailsHtml: details,
            ctaLabel: verifyLink is not null ? "Xác thực Gmail ngay" : null,
            ctaUrl: verifyLink);

        return await SafeSendAsync(user.Id, targetGmail, "Welcome", subject, plain, html, cancellationToken);
    }

    public async Task NotifyEnrollmentAsync(int sectionId, int studentId, string? note, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.Enrollment, cancellationToken))
            return;

        var student = await db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == studentId, cancellationToken);
        if (student?.UserId is null) return;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == student.UserId.Value, cancellationToken);
        var gmail = user is null ? null : GmailAccountService.ResolveRecoverableGmail(user);
        if (user is null || string.IsNullOrWhiteSpace(gmail)) return;

        var info = await LoadSectionContextAsync(sectionId, cancellationToken);
        if (info is null) return;

        var subject = $"[Campus] Thông báo xếp lớp học phần {info.SectionCode} — {info.CourseName}";
        var noteLine = string.IsNullOrWhiteSpace(note) ? "" : $"\n- Ghi chú: {note}";
        var plain = $"Xin chào {user.FullName},\n\nBạn đã được ghi danh vào lớp học phần:\n- Lớp: {info.SectionCode}\n- Môn học: {info.CourseCode} — {info.CourseName}\n- Học kỳ: {info.TermName}\n- Giảng viên: {info.InstructorName}{noteLine}\n\nVui lòng đăng nhập Cổng học vụ Campus để xem thời khóa biểu tuần.";
        var details = $"""
            <div><strong>Lớp học phần:</strong> {Encode(info.SectionCode)}</div>
            <div><strong>Môn học:</strong> {Encode(info.CourseCode)} — {Encode(info.CourseName)}</div>
            <div><strong>Học kỳ:</strong> {Encode(info.TermName)}</div>
            <div><strong>Giảng viên:</strong> {Encode(info.InstructorName)}</div>
            {(string.IsNullOrWhiteSpace(note) ? "" : $"<div><strong>Ghi chú:</strong> {Encode(note)}</div>")}
            """;
        var html = GmailAccountService.BuildEmailHtml(
            "Thông báo ghi danh lớp học phần",
            user.FullName,
            $"Phòng đào tạo vừa xếp bạn vào lớp học phần <strong>{Encode(info.SectionCode)}</strong>.",
            null,
            "Đăng nhập vào Cổng học vụ Campus để theo dõi thời khóa biểu tuần, điểm danh và tài liệu học phần.",
            detailsHtml: details);

        await SafeSendAsync(user.Id, gmail, "Enrollment", subject, plain, html, cancellationToken);
    }

    public async Task NotifyAttendanceAsync(
        int sectionId, int sessionId, int studentId, string status, string? note, bool isEdit, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.Attendance, cancellationToken))
            return;

        // Avoid spamming for routine Present unless it's a correction
        if (status == AttendanceStatus.Present && !isEdit)
            return;

        var student = await db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == studentId, cancellationToken);
        if (student?.UserId is null) return;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == student.UserId.Value, cancellationToken);
        var gmail = user is null ? null : GmailAccountService.ResolveRecoverableGmail(user);
        if (user is null || string.IsNullOrWhiteSpace(gmail)) return;

        var info = await LoadSectionContextAsync(sectionId, cancellationToken);
        var session = await db.Set<ClassSession>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        if (info is null || session is null) return;

        var statusLabel = status switch
        {
            "Present" => "Có mặt",
            "Late" => "Đi muộn",
            "Absent" => "Vắng mặt",
            "Excused" => "Vắng có phép",
            _ => status
        };
        var actionText = isEdit ? "điều chỉnh điểm danh" : "ghi nhận điểm danh";
        var subject = $"[Campus] Thông báo điểm danh ({statusLabel}) — Lớp {info.SectionCode} ngày {session.Day:dd/MM/yyyy}";
        var plain = $"Xin chào {user.FullName},\n\nGiảng viên vừa {actionText} cho bạn:\n- Lớp: {info.SectionCode} ({info.CourseName})\n- Buổi học: {session.Day:dd/MM/yyyy} ({session.From:HH:mm}–{session.Until:HH:mm}, phòng {session.Room})\n- Trạng thái: {statusLabel}\n{(string.IsNullOrWhiteSpace(note) ? "" : $"- Ghi chú: {note}\n")}\nNếu có sai sót, bạn có thể gửi yêu cầu kiểm tra điểm danh trên Cổng học vụ Campus.";
        var details = $"""
            <div><strong>Lớp học phần:</strong> {Encode(info.SectionCode)} — {Encode(info.CourseName)}</div>
            <div><strong>Buổi học:</strong> {session.Day:dd/MM/yyyy} · {session.From:HH:mm}–{session.Until:HH:mm} · Phòng {Encode(session.Room)}</div>
            <div><strong>Trạng thái:</strong> {Encode(statusLabel)}</div>
            {(string.IsNullOrWhiteSpace(note) ? "" : $"<div><strong>Ghi chú:</strong> {Encode(note)}</div>")}
            """;
        var html = GmailAccountService.BuildEmailHtml(
            isEdit ? "Cập nhật điểm danh buổi học" : "Thông báo chuyên cần buổi học",
            user.FullName,
            $"Hệ thống vừa {actionText} cho buổi học của bạn tại lớp <strong>{Encode(info.SectionCode)}</strong>.",
            statusLabel.ToUpperInvariant(),
            "Nếu thông tin điểm danh chưa chính xác, vui lòng gửi yêu cầu điều chỉnh điểm danh trực tiếp trên Cổng học vụ Campus trong thời hạn quy định.",
            detailsHtml: details);

        await SafeSendAsync(user.Id, gmail, "Attendance", subject, plain, html, cancellationToken);
    }

    public async Task NotifyGradesPublishedAsync(int sectionId, int studentId, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.GradePublished, cancellationToken))
            return;

        var student = await db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == studentId, cancellationToken);
        if (student?.UserId is null) return;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == student.UserId.Value, cancellationToken);
        var gmail = user is null ? null : GmailAccountService.ResolveRecoverableGmail(user);
        if (user is null || string.IsNullOrWhiteSpace(gmail)) return;

        var info = await LoadSectionContextAsync(sectionId, cancellationToken);
        if (info is null) return;

        var enrollment = await db.Set<SectionEnrollment>().AsNoTracking()
            .FirstOrDefaultAsync(e => e.ClassSectionId == sectionId && e.StudentId == studentId && e.Status == SectionEnrollmentStatus.Active, cancellationToken);
        if (enrollment is null) return;

        var assessments = await db.Set<Assessment>().AsNoTracking()
            .Where(a => a.SectionId == sectionId)
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var assessmentIds = assessments.Select(a => a.Id).ToArray();
        var grades = await db.Set<Grade>().AsNoTracking()
            .Where(g => g.SectionEnrollmentId == enrollment.Id && Enumerable.Contains(assessmentIds, g.AssessmentId) && g.State == "Published")
            .ToListAsync(cancellationToken);
        if (grades.Count == 0) return;

        var finalScore = grades.Sum(g =>
        {
            var w = assessments.First(a => a.Id == g.AssessmentId).Weight;
            return g.Score * w / 100.0;
        });

        var plainBuilder = new StringBuilder();
        plainBuilder.AppendLine($"Xin chào {user.FullName},");
        plainBuilder.AppendLine();
        plainBuilder.AppendLine($"Kết quả học phần {info.SectionCode} — {info.CourseName} ({info.TermName}) đã được công bố:");
        var htmlBuilder = new StringBuilder();
        htmlBuilder.Append($"<div><strong>Lớp:</strong> {Encode(info.SectionCode)} — {Encode(info.CourseName)} ({Encode(info.TermName)})</div>");
        htmlBuilder.Append("<hr style='border:0;border-top:1px solid #d8e2df;margin:10px 0;' />");
        foreach (var a in assessments)
        {
            var g = grades.FirstOrDefault(x => x.AssessmentId == a.Id);
            if (g is null) continue;
            var fb = string.IsNullOrWhiteSpace(g.Feedback) ? "" : $" ({g.Feedback})";
            plainBuilder.AppendLine($"- {a.Name} ({a.Weight}%): {g.Score:0.##}{fb}");
            htmlBuilder.Append($"<div>• <strong>{Encode(a.Name)}</strong> ({a.Weight}%): <strong>{g.Score:0.##}</strong>{(string.IsNullOrWhiteSpace(g.Feedback) ? "" : $" — <span style='color:#50645d'>{Encode(g.Feedback)}</span>")}</div>");
        }
        plainBuilder.AppendLine($"\nĐiểm tổng kết: {finalScore:0.00} / 10");

        var subject = $"[Campus] Công bố kết quả học phần {info.SectionCode} — Điểm tổng kết {finalScore:0.00}";
        var html = GmailAccountService.BuildEmailHtml(
            "Công bố kết quả học phần",
            user.FullName,
            $"Phòng đào tạo vừa công bố điểm chính thức cho lớp học phần <strong>{Encode(info.SectionCode)}</strong>.",
            $"{finalScore:0.00} / 10",
            "Nếu có thắc mắc về điểm thành phần, bạn có thể gửi yêu cầu kiểm tra điểm trực tiếp trên Cổng học vụ Campus.",
            detailsHtml: htmlBuilder.ToString());

        await SafeSendAsync(user.Id, gmail, "GradePublished", subject, plainBuilder.ToString(), html, cancellationToken);
    }

    public async Task NotifyExamScheduledAsync(
        int sectionId, DateOnly day, TimeOnly from, TimeOnly until, string room, string? note, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.ScheduleAndExam, cancellationToken))
            return;

        var info = await LoadSectionContextAsync(sectionId, cancellationToken);
        if (info is null) return;

        var recipients = await GetSectionStudentRecipientsAsync(sectionId, verifiedOnly: false, cancellationToken);
        foreach (var (user, gmail) in recipients)
        {
            var subject = $"[Campus] Lịch thi mới lớp {info.SectionCode} — {day:dd/MM/yyyy}";
            var plain = $"Xin chào {user.FullName},\n\nLịch thi lớp {info.SectionCode} ({info.CourseName}) vừa được công bố:\n- Ngày thi: {day:dd/MM/yyyy}\n- Thời gian: {from:HH:mm} – {until:HH:mm}\n- Phòng thi: {room}\n{(string.IsNullOrWhiteSpace(note) ? "" : $"- Ghi chú: {note}\n")}\nVui lòng có mặt trước giờ thi ít nhất 15 phút và mang theo thẻ sinh viên.";
            var details = $"""
                <div><strong>Lớp học phần:</strong> {Encode(info.SectionCode)} — {Encode(info.CourseName)}</div>
                <div><strong>Ngày thi:</strong> {day:dd/MM/yyyy}</div>
                <div><strong>Giờ thi:</strong> {from:HH:mm} – {until:HH:mm}</div>
                <div><strong>Phòng thi:</strong> {Encode(room)}</div>
                {(string.IsNullOrWhiteSpace(note) ? "" : $"<div><strong>Ghi chú:</strong> {Encode(note)}</div>")}
                """;
            var html = GmailAccountService.BuildEmailHtml(
                "Thông báo lịch thi học phần",
                user.FullName,
                $"Phòng đào tạo vừa xếp lịch thi cho lớp <strong>{Encode(info.SectionCode)}</strong>.",
                $"{day:dd/MM} · {from:HH:mm}",
                "Vui lòng kiểm tra kỹ phòng thi, có mặt sớm 15 phút và mang theo giấy tờ tùy thân.",
                detailsHtml: details);

            await SafeSendAsync(user.Id, gmail, "ExamSchedule", subject, plain, html, cancellationToken);
        }
    }

    public async Task NotifySessionStatusChangedAsync(
        int sectionId, int sessionId, string newStatus, string reason, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.ScheduleAndExam, cancellationToken))
            return;

        var info = await LoadSectionContextAsync(sectionId, cancellationToken);
        var session = await db.Set<ClassSession>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        if (info is null || session is null) return;

        var cancelled = newStatus == ClassSessionStatus.Cancelled;
        var statusText = cancelled ? "HỦY BUỔI HỌC" : "KHÔI PHỤC LỊCH HỌC";

        var recipients = await GetSectionStudentRecipientsAsync(sectionId, verifiedOnly: false, cancellationToken);
        if (info.InstructorUser is not null && GmailAccountService.ResolveRecoverableGmail(info.InstructorUser) is { } teacherGmail)
        {
            recipients.Add((info.InstructorUser, teacherGmail));
        }

        foreach (var (user, gmail) in recipients.DistinctBy(x => x.User.Id))
        {
            var subject = $"[Campus] {(cancelled ? "Thông báo hủy buổi học" : "Khôi phục buổi học")} lớp {info.SectionCode} ngày {session.Day:dd/MM/yyyy}";
            var plain = $"Xin chào {user.FullName},\n\nPhòng đào tạo thông báo {statusText.ToLowerInvariant()} của lớp {info.SectionCode} ({info.CourseName}):\n- Buổi học: {session.Day:dd/MM/yyyy} ({session.From:HH:mm}–{session.Until:HH:mm}, phòng {session.Room})\n- Lý do: {reason}";
            var details = $"""
                <div><strong>Lớp học phần:</strong> {Encode(info.SectionCode)} — {Encode(info.CourseName)}</div>
                <div><strong>Buổi học:</strong> {session.Day:dd/MM/yyyy} · {session.From:HH:mm}–{session.Until:HH:mm} · Phòng {Encode(session.Room)}</div>
                <div><strong>Lý do:</strong> {Encode(reason)}</div>
                """;
            var html = GmailAccountService.BuildEmailHtml(
                cancelled ? "Thông báo hủy buổi học" : "Thông báo khôi phục lịch học",
                user.FullName,
                $"Lịch học của lớp <strong>{Encode(info.SectionCode)}</strong> vừa có thay đổi từ phòng đào tạo.",
                statusText,
                "Vui lòng cập nhật thời khóa biểu tuần trên Cổng học vụ Campus.",
                detailsHtml: details);

            await SafeSendAsync(user.Id, gmail, "SessionChange", subject, plain, html, cancellationToken);
        }
    }

    public async Task NotifyAcademicRequestCreatedAsync(
        int sectionId, int requesterUserId, string kind, string reason, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.AcademicRequest, cancellationToken))
            return;

        var info = await LoadSectionContextAsync(sectionId, cancellationToken);
        var requester = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == requesterUserId, cancellationToken);
        if (info is null || requester is null) return;

        var admins = await db.Users.AsNoTracking()
            .Where(u => u.Role == UserRoles.Admin && u.IsActive)
            .ToListAsync(cancellationToken);

        foreach (var admin in admins)
        {
            var gmail = GmailAccountService.ResolveRecoverableGmail(admin);
            if (string.IsNullOrWhiteSpace(gmail)) continue;

            var subject = $"[Campus] Yêu cầu học vụ mới ({KindLabel(kind)}) — Lớp {info.SectionCode}";
            var plain = $"Xin chào {admin.FullName},\n\n{requester.FullName} ({requester.Role}) vừa gửi yêu cầu học vụ mới:\n- Lớp: {info.SectionCode} ({info.CourseName})\n- Loại: {KindLabel(kind)}\n- Lý do: {reason}\n\nVui lòng đăng nhập Cổng học vụ Campus để xử lý.";
            var details = $"""
                <div><strong>Người gửi:</strong> {Encode(requester.FullName)} ({Encode(requester.Email)})</div>
                <div><strong>Lớp học phần:</strong> {Encode(info.SectionCode)} — {Encode(info.CourseName)}</div>
                <div><strong>Loại yêu cầu:</strong> {Encode(KindLabel(kind))}</div>
                <div><strong>Nội dung:</strong> {Encode(reason)}</div>
                """;
            var html = GmailAccountService.BuildEmailHtml(
                "Có yêu cầu học vụ mới cần xử lý",
                admin.FullName,
                $"Người dùng <strong>{Encode(requester.FullName)}</strong> vừa gửi một yêu cầu học vụ mới.",
                "CHỜ XỬ LÝ",
                "Truy cập mục Yêu cầu học vụ trên Cổng học vụ Campus để phản hồi, phê duyệt hoặc từ chối.",
                detailsHtml: details);

            await SafeSendAsync(admin.Id, gmail, "AcademicRequest", subject, plain, html, cancellationToken);
        }
    }

    public async Task NotifyAcademicRequestUpdatedAsync(
        int requestId, string action, string reply, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.AcademicRequest, cancellationToken))
            return;

        var req = await db.Set<AcademicRequest>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (req is null) return;

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == req.UserId, cancellationToken);
        var gmail = user is null ? null : GmailAccountService.ResolveRecoverableGmail(user);
        if (user is null || string.IsNullOrWhiteSpace(gmail)) return;

        var info = await LoadSectionContextAsync(req.SectionId, cancellationToken);
        var decision = action switch
        {
            "approve" => "ĐÃ PHÊ DUYỆT",
            "reject" => "ĐÃ TỪ CHỐI",
            _ => "CÓ PHẢN HỒI MỚI"
        };

        var sectionLabel = info is null ? $"#{req.SectionId}" : $"{info.SectionCode} — {info.CourseName}";
        var subject = $"[Campus] Cập nhật yêu cầu #{req.Id} ({decision})";
        var plain = $"Xin chào {user.FullName},\n\nYêu cầu học vụ #{req.Id} ({KindLabel(req.Kind)}) cho lớp {sectionLabel} vừa được cập nhật:\n- Kết quả: {decision}\n- Phản hồi: {reply}";
        var details = $"""
            <div><strong>Mã yêu cầu:</strong> #{req.Id} · {Encode(KindLabel(req.Kind))}</div>
            <div><strong>Lớp học phần:</strong> {Encode(sectionLabel)}</div>
            <div><strong>Yêu cầu ban đầu:</strong> {Encode(req.Reason)}</div>
            <div><strong>Phản hồi / Quyết định:</strong> {Encode(reply)}</div>
            """;
        var html = GmailAccountService.BuildEmailHtml(
            "Kết quả xử lý yêu cầu học vụ",
            user.FullName,
            $"Yêu cầu học vụ <strong>#{req.Id}</strong> của bạn vừa được phòng đào tạo / giảng viên cập nhật.",
            decision,
            "Đăng nhập Cổng học vụ Campus để xem chi tiết.",
            detailsHtml: details);

        await SafeSendAsync(user.Id, gmail, "AcademicRequest", subject, plain, html, cancellationToken);
    }

    public async Task NotifyPasswordChangedAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.SecurityAlerts, cancellationToken))
            return;

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        var gmail = user is null ? null : GmailAccountService.ResolveRecoverableGmail(user);
        if (user is null || string.IsNullOrWhiteSpace(gmail)) return;

        var localTime = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm");
        var subject = "[Campus] Cảnh báo bảo mật: Mật khẩu tài khoản vừa được thay đổi";
        var plain = $"Xin chào {user.FullName},\n\nMật khẩu cho tài khoản Campus ({user.Email}) vừa được thay đổi lúc {localTime} (GMT+7).\nNếu không phải bạn thực hiện, vui lòng khôi phục mật khẩu ngay hoặc báo cho quản trị viên.";
        var html = GmailAccountService.BuildEmailHtml(
            "Mật khẩu tài khoản vừa được thay đổi",
            user.FullName,
            $"Mật khẩu cho tài khoản <strong>{Encode(user.Email)}</strong> vừa được cập nhật lúc <strong>{localTime} (GMT+7)</strong>.",
            "ĐÃ ĐỔI MẬT KHẨU",
            "Nếu đây là thao tác của bạn, bạn có thể bỏ qua email này. Nếu không, hãy dùng chức năng Quên mật khẩu ngay lập tức.");

        await SafeSendAsync(user.Id, gmail, "SecurityAlert", subject, plain, html, cancellationToken);
    }

    public async Task NotifyAccountStatusChangedAsync(int userId, bool isActive, CancellationToken cancellationToken = default)
    {
        if (!await CanSendAutoAsync(p => p.SecurityAlerts, cancellationToken))
            return;

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        var gmail = user is null ? null : GmailAccountService.ResolveRecoverableGmail(user);
        if (user is null || string.IsNullOrWhiteSpace(gmail)) return;

        var statusText = isActive ? "ĐÃ MỞ KHÓA" : "ĐÃ TẠM KHÓA";
        var subject = $"[Campus] Thông báo tài khoản {user.Email} {statusText.ToLowerInvariant()}";
        var plain = $"Xin chào {user.FullName},\n\nTrạng thái tài khoản Campus ({user.Email}) vừa được quản trị viên cập nhật thành: {statusText}.";
        var html = GmailAccountService.BuildEmailHtml(
            isActive ? "Tài khoản Campus đã được mở khóa" : "Tài khoản Campus đã bị tạm khóa",
            user.FullName,
            $"Quản trị viên vừa cập nhật trạng thái tài khoản <strong>{Encode(user.Email)}</strong>.",
            statusText,
            "Nếu cần hỗ trợ thêm, vui lòng liên hệ phòng đào tạo.");

        await SafeSendAsync(user.Id, gmail, "SecurityAlert", subject, plain, html, cancellationToken);
    }

    public async Task<NotificationDispatchResult> SendCustomAnnouncementAsync(
        ClaimsPrincipal actor,
        SendNotificationForm form,
        string? confirmEndpointUrl,
        CancellationToken cancellationToken = default)
    {
        var isAdmin = actor.IsInRole(UserRoles.Admin);
        var isInstructor = actor.IsInRole(UserRoles.Instructor);
        if (!isAdmin && !isInstructor)
        {
            return new NotificationDispatchResult(false, 0, 0, 0, 0, "Bạn không có quyền gửi thông báo Gmail.", []);
        }

        var actorName = actor.Identity?.Name ?? "Phòng đào tạo Campus";
        var actorId = int.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId) ? parsedId : (int?)null;

        var targets = new List<(UserAccount? User, string Name, string Gmail)>();
        var skippedNoGmail = 0;

        switch (form.AudienceType)
        {
            case "custom":
            {
                var validation = GmailAddressValidator.Validate(form.CustomGmail);
                if (!validation.IsValid)
                {
                    return new NotificationDispatchResult(false, 0, 0, 0, 0, validation.Message, []);
                }
                var existingUser = await db.Users.AsNoTracking()
                    .FirstOrDefaultAsync(u => (u.LinkedGmail != null && u.LinkedGmail.Trim().ToLower() == validation.NormalizedGmail)
                                           || u.Email.Trim().ToLower() == validation.NormalizedGmail, cancellationToken);
                targets.Add((existingUser, existingUser?.FullName ?? "Người nhận", validation.NormalizedGmail));
                break;
            }
            case "user":
            {
                if (!form.UserId.HasValue)
                    return new NotificationDispatchResult(false, 0, 0, 0, 0, "Vui lòng chọn người nhận.", []);
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == form.UserId.Value, cancellationToken);
                if (user is null)
                    return new NotificationDispatchResult(false, 0, 0, 0, 0, "Không tìm thấy người dùng đã chọn.", []);
                var gmail = GmailAccountService.ResolveRecoverableGmail(user);
                if (string.IsNullOrWhiteSpace(gmail))
                    return new NotificationDispatchResult(false, 0, 0, 0, 1, $"Tài khoản {user.FullName} chưa liên kết địa chỉ Gmail.", []);
                targets.Add((user, user.FullName, gmail));
                break;
            }
            case "section":
            {
                if (!form.SectionId.HasValue)
                    return new NotificationDispatchResult(false, 0, 0, 0, 0, "Vui lòng chọn lớp học phần.", []);
                if (!isAdmin)
                {
                    var instructorId = await db.Instructors.AsNoTracking()
                        .Where(i => i.UserId == actorId)
                        .Select(i => (int?)i.Id)
                        .FirstOrDefaultAsync(cancellationToken);
                    var teachesSection = instructorId.HasValue && await db.Set<TeachingAssignment>().AsNoTracking()
                        .AnyAsync(a => a.ClassSectionId == form.SectionId.Value && a.InstructorId == instructorId.Value && a.EndedAt == null, cancellationToken);
                    if (!teachesSection)
                        return new NotificationDispatchResult(false, 0, 0, 0, 0, "Giảng viên chỉ được gửi thông báo cho lớp học phần mình phụ trách.", []);
                }

                var enrolledStudentIds = await db.Set<SectionEnrollment>().AsNoTracking()
                    .Where(e => e.ClassSectionId == form.SectionId.Value && e.Status == SectionEnrollmentStatus.Active)
                    .Select(e => e.StudentId)
                    .Distinct()
                    .ToArrayAsync(cancellationToken);
                var students = await db.Students.AsNoTracking()
                    .Where(s => Enumerable.Contains(enrolledStudentIds, s.Id))
                    .ToListAsync(cancellationToken);
                var userIds = students.Where(s => s.UserId.HasValue).Select(s => s.UserId!.Value).Distinct().ToArray();
                var users = await db.Users.AsNoTracking()
                    .Where(u => Enumerable.Contains(userIds, u.Id) && u.IsActive)
                    .ToDictionaryAsync(u => u.Id, cancellationToken);

                foreach (var st in students)
                {
                    if (!st.UserId.HasValue || !users.TryGetValue(st.UserId.Value, out var u))
                    {
                        skippedNoGmail++;
                        continue;
                    }
                    var gmail = GmailAccountService.ResolveRecoverableGmail(u);
                    if (string.IsNullOrWhiteSpace(gmail) || (form.VerifiedOnly && !u.IsGmailVerified))
                    {
                        skippedNoGmail++;
                        continue;
                    }
                    targets.Add((u, u.FullName, gmail));
                }
                break;
            }
            case "all_students":
            case "all_instructors":
            case "all_users":
            case "unverified_users":
            {
                if (!isAdmin)
                    return new NotificationDispatchResult(false, 0, 0, 0, 0, "Chỉ Admin mới được gửi thông báo toàn trường.", []);

                var query = db.Users.AsNoTracking().Where(u => u.IsActive);
                if (form.AudienceType == "all_students")
                    query = query.Where(u => u.Role == UserRoles.Student);
                else if (form.AudienceType == "all_instructors")
                    query = query.Where(u => u.Role == UserRoles.Instructor);
                else if (form.AudienceType == "unverified_users")
                    query = query.Where(u => u.LinkedGmail != null && u.GmailVerifiedAtUtc == null);

                var users = await query.OrderBy(u => u.FullName).ToListAsync(cancellationToken);
                foreach (var u in users)
                {
                    var gmail = GmailAccountService.ResolveRecoverableGmail(u);
                    if (string.IsNullOrWhiteSpace(gmail) || (form.VerifiedOnly && form.AudienceType != "unverified_users" && !u.IsGmailVerified))
                    {
                        skippedNoGmail++;
                        continue;
                    }
                    targets.Add((u, u.FullName, gmail));
                }
                break;
            }
            default:
                return new NotificationDispatchResult(false, 0, 0, 0, 0, "Nhóm người nhận không hợp lệ.", []);
        }

        if (targets.Count == 0)
        {
            return new NotificationDispatchResult(
                false, 0, 0, 0, skippedNoGmail,
                $"Không có người nhận nào có địa chỉ Gmail phù hợp (bỏ qua {skippedNoGmail} tài khoản chưa có hoặc chưa xác thực Gmail).",
                []);
        }

        var subject = form.Subject.Trim();
        if (!subject.StartsWith("[Campus]", StringComparison.OrdinalIgnoreCase))
        {
            subject = $"[Campus] {subject}";
        }
        var rawMessage = form.Message.Trim();
        var htmlMessage = Encode(rawMessage).Replace("\r\n", "<br/>").Replace("\n", "<br/>");

        var sent = 0;
        var failed = 0;
        var details = new List<string>();
        var attachVerify = form.IncludeVerificationLink || form.AudienceType == "unverified_users";

        foreach (var (user, name, gmail) in targets.DistinctBy(x => x.Gmail, StringComparer.OrdinalIgnoreCase))
        {
            string? verifyLink = null;
            if (attachVerify && user is not null && !user.IsGmailVerified && !string.IsNullOrWhiteSpace(confirmEndpointUrl))
            {
                verifyLink = gmailAccountService.CreateVerificationLink(user.Id, gmail, confirmEndpointUrl, TimeSpan.FromHours(24));
            }

            var plain = $"Xin chào {name},\n\n{rawMessage}\n\n" +
                        (verifyLink is not null ? $"Bấm liên kết sau để xác thực Gmail của bạn (hiệu lực 24 giờ):\n{verifyLink}\n\n" : "") +
                        $"— Gửi bởi {actorName} (Cổng học vụ Campus)";
            var html = GmailAccountService.BuildEmailHtml(
                form.Subject.Trim(),
                name,
                htmlMessage,
                null,
                $"Thông báo được gửi bởi {actorName} qua Cổng học vụ Campus.",
                ctaLabel: verifyLink is not null ? "Xác thực Gmail ngay (1 chạm)" : null,
                ctaUrl: verifyLink);

            var outcome = await emailSender.SendAsync(
                user?.Id ?? actorId,
                gmail,
                attachVerify && verifyLink is not null ? "VerifyReminder" : "Announcement",
                subject,
                plain,
                html,
                cancellationToken: cancellationToken);

            if (outcome.Succeeded)
            {
                sent++;
                details.Add($"✓ {name} ({gmail}) — {outcome.DeliveryMode}");
            }
            else
            {
                failed++;
                details.Add($"✕ {name} ({gmail}) — {outcome.Message}");
            }
        }

        var summary = $"Đã gửi thông báo Gmail: {sent}/{targets.Count} thành công" +
                      (failed > 0 ? $", {failed} lỗi" : "") +
                      (skippedNoGmail > 0 ? $", bỏ qua {skippedNoGmail} tài khoản chưa có Gmail phù hợp." : ".");

        return new NotificationDispatchResult(sent > 0 && failed == 0, targets.Count, sent, failed, skippedNoGmail, summary, details);
    }

    private async Task<bool> CanSendAutoAsync(Func<NotificationPreferences, bool> selector, CancellationToken cancellationToken)
    {
        var smtp = await emailSender.GetSettingsAsync(cancellationToken);
        if (!smtp.IsConfiguredForLiveDelivery)
            return false;
        var prefs = await GetPreferencesAsync(cancellationToken);
        return selector(prefs);
    }

    private async Task<bool> SafeSendAsync(
        int? userId,
        string recipientGmail,
        string purpose,
        string subject,
        string plainBody,
        string htmlBody,
        CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await emailSender.SendAsync(userId, recipientGmail, purpose, subject, plainBody, htmlBody, cancellationToken: cancellationToken);
            return outcome.Succeeded;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Gửi thông báo Gmail tự động thất bại ({Purpose} → {Gmail})", purpose, recipientGmail);
            return false;
        }
    }

    private async Task<List<(UserAccount User, string Gmail)>> GetSectionStudentRecipientsAsync(
        int sectionId, bool verifiedOnly, CancellationToken cancellationToken)
    {
        var studentIds = await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.ClassSectionId == sectionId && e.Status == SectionEnrollmentStatus.Active)
            .Select(e => e.StudentId)
            .Distinct()
            .ToArrayAsync(cancellationToken);
        if (studentIds.Length == 0) return [];

        var userIds = await db.Students.AsNoTracking()
            .Where(s => Enumerable.Contains(studentIds, s.Id) && s.UserId != null)
            .Select(s => s.UserId!.Value)
            .Distinct()
            .ToArrayAsync(cancellationToken);
        if (userIds.Length == 0) return [];

        var users = await db.Users.AsNoTracking()
            .Where(u => Enumerable.Contains(userIds, u.Id) && u.IsActive)
            .ToListAsync(cancellationToken);

        var result = new List<(UserAccount, string)>();
        foreach (var u in users)
        {
            var gmail = GmailAccountService.ResolveRecoverableGmail(u);
            if (!string.IsNullOrWhiteSpace(gmail) && (!verifiedOnly || u.IsGmailVerified))
                result.Add((u, gmail));
        }
        return result;
    }

    private async Task<SectionContext?> LoadSectionContextAsync(int sectionId, CancellationToken cancellationToken)
    {
        var sec = await db.Set<ClassSection>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == sectionId, cancellationToken);
        if (sec is null) return null;
        var course = await db.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == sec.CourseId, cancellationToken);
        var term = await db.Set<AcademicTerm>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == sec.TermId, cancellationToken);
        var assignment = await db.Set<TeachingAssignment>().AsNoTracking()
            .FirstOrDefaultAsync(a => a.ClassSectionId == sectionId && a.EndedAt == null && a.Role == TeachingAssignmentRole.Primary, cancellationToken);
        var instructor = assignment is null
            ? null
            : await db.Instructors.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assignment.InstructorId, cancellationToken);
        var instructorUser = instructor?.UserId is { } uid
            ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid, cancellationToken)
            : null;

        return new SectionContext(
            sec.SectionCode,
            course?.CourseCode ?? "",
            course?.Name ?? "",
            term?.Name ?? "",
            instructor?.FullName ?? "Chưa phân công",
            instructorUser);
    }

    private static string KindLabel(string kind) => kind switch
    {
        "Enrollment" => "Ghi danh ngoại lệ",
        "Attendance" => "Điều chỉnh điểm danh",
        "Grade" => "Kiểm tra điểm",
        "Schedule" => "Điều chỉnh / hủy buổi học",
        _ => kind
    };

    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private sealed record SectionContext(
        string SectionCode,
        string CourseCode,
        string CourseName,
        string TermName,
        string InstructorName,
        UserAccount? InstructorUser);
}
