using System.Globalization;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;

namespace StudentManagement.Application.Csv;

public sealed class StudentCsvMapper : ICsvRecordMapper<StudentCsvRecord>
{
    public string[] Headers => ["StudentCode", "FullName", "Email", "PhoneNumber", "EnrolledOn", "Status"];

    public string[] FormatRow(StudentCsvRecord item) =>
    [
        item.StudentCode,
        item.FullName,
        item.Email,
        item.PhoneNumber ?? string.Empty,
        item.EnrolledOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        item.Status
    ];

    public bool TryParseRow(string[] fields, int rowNumber, out StudentCsvRecord? item, out string? error)
    {
        item = null;
        if (fields.Length < 3)
        {
            error = "Thiếu cột bắt buộc (cần tối thiểu: StudentCode, FullName, Email).";
            return false;
        }

        var code = fields[0].Trim().TrimStart('\uFEFF');
        var name = fields[1].Trim();
        var email = fields[2].Trim().ToLowerInvariant();
        var phone = fields.Length > 3 && !string.IsNullOrWhiteSpace(fields[3]) ? fields[3].Trim() : null;
        var enrolledRaw = fields.Length > 4 ? fields[4].Trim() : string.Empty;
        var statusRaw = fields.Length > 5 && !string.IsNullOrWhiteSpace(fields[5]) ? fields[5].Trim() : StudentStatus.Active;

        if (code.Length is < 2 or > 20)
        {
            error = $"Mã sinh viên '{code}' không hợp lệ (2–20 ký tự).";
            return false;
        }

        if (name.Length is < 2 or > 120)
        {
            error = $"Họ tên '{name}' không hợp lệ (2–120 ký tự).";
            return false;
        }

        var gmailCheck = GmailAddressValidator.Validate(email);
        if (!gmailCheck.IsValid)
        {
            error = $"Email '{email}' phải là địa chỉ Gmail hợp lệ (@gmail.com): {gmailCheck.Message}";
            return false;
        }

        var enrolledOn = DateOnly.FromDateTime(DateTime.Today);
        if (!string.IsNullOrWhiteSpace(enrolledRaw) &&
            !DateOnly.TryParseExact(enrolledRaw, ["yyyy-MM-dd", "dd/MM/yyyy", "M/d/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out enrolledOn))
        {
            error = $"Ngày nhập học '{enrolledRaw}' không đúng định dạng (yyyy-MM-dd hoặc dd/MM/yyyy).";
            return false;
        }

        var status = StudentStatus.All.FirstOrDefault(s => s.Equals(statusRaw, StringComparison.OrdinalIgnoreCase)) ?? StudentStatus.Active;
        item = new StudentCsvRecord(code, name, gmailCheck.NormalizedGmail, phone, enrolledOn, status);
        error = null;
        return true;
    }
}

public sealed class CourseCsvMapper : ICsvRecordMapper<CourseCsvRecord>
{
    public string[] Headers => ["CourseCode", "Name", "Credits", "FacultyName", "SemesterNo", "Description"];

    public string[] FormatRow(CourseCsvRecord item) =>
    [
        item.CourseCode,
        item.Name,
        item.Credits.ToString(CultureInfo.InvariantCulture),
        item.FacultyName ?? string.Empty,
        item.SemesterNo.ToString(CultureInfo.InvariantCulture),
        item.Description ?? string.Empty
    ];

    public bool TryParseRow(string[] fields, int rowNumber, out CourseCsvRecord? item, out string? error)
    {
        item = null;
        if (fields.Length < 3)
        {
            error = "Thiếu cột bắt buộc (cần tối thiểu: CourseCode, Name, Credits).";
            return false;
        }

        var code = fields[0].Trim().TrimStart('\uFEFF').ToUpperInvariant();
        var name = fields[1].Trim();
        var creditsRaw = fields[2].Trim();
        var faculty = fields.Length > 3 && !string.IsNullOrWhiteSpace(fields[3]) ? fields[3].Trim() : null;
        var semRaw = fields.Length > 4 ? fields[4].Trim() : "1";
        var desc = fields.Length > 5 && !string.IsNullOrWhiteSpace(fields[5]) ? fields[5].Trim() : null;

        if (code.Length is < 2 or > 20)
        {
            error = $"Mã môn học '{code}' không hợp lệ (2–20 ký tự).";
            return false;
        }

        if (name.Length is < 2 or > 160)
        {
            error = $"Tên môn học '{name}' không hợp lệ (2–160 ký tự).";
            return false;
        }

        if (!int.TryParse(creditsRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var credits) || credits is < 1 or > 15)
        {
            error = $"Số tín chỉ '{creditsRaw}' không hợp lệ (1–15).";
            return false;
        }

        if (!int.TryParse(semRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var semesterNo) || semesterNo is < 1 or > 12)
        {
            semesterNo = 1;
        }

        item = new CourseCsvRecord(code, name, credits, faculty, semesterNo, desc);
        error = null;
        return true;
    }
}

public sealed class GradeCsvMapper : ICsvRecordMapper<GradeCsvRecord>
{
    public string[] Headers => ["TermName", "SectionCode", "CourseCode", "CourseName", "StudentCode", "StudentName", "AssessmentName", "Weight", "Score", "State"];

    public string[] FormatRow(GradeCsvRecord item) =>
    [
        item.TermName,
        item.SectionCode,
        item.CourseCode,
        item.CourseName,
        item.StudentCode,
        item.StudentName,
        item.AssessmentName,
        item.Weight.ToString(CultureInfo.InvariantCulture),
        item.Score.ToString("0.00", CultureInfo.InvariantCulture),
        item.State
    ];

    public bool TryParseRow(string[] fields, int rowNumber, out GradeCsvRecord? item, out string? error)
    {
        item = null;
        if (fields.Length < 10)
        {
            error = "Thiếu cột dữ liệu điểm (cần 10 cột chuẩn).";
            return false;
        }

        if (!int.TryParse(fields[7].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var weight) ||
            !double.TryParse(fields[8].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var score))
        {
            error = "Trọng số hoặc điểm số không đúng định dạng số.";
            return false;
        }

        item = new GradeCsvRecord(
            fields[0].Trim(), fields[1].Trim(), fields[2].Trim(), fields[3].Trim(),
            fields[4].Trim(), fields[5].Trim(), fields[6].Trim(), weight, score, fields[9].Trim());
        error = null;
        return true;
    }
}
