using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Csv;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Infrastructure.Csv;

public sealed class CsvDatasetStrategyFactory(IEnumerable<ICsvDatasetStrategy> strategies) : ICsvDatasetStrategyFactory
{
    private readonly Dictionary<string, ICsvDatasetStrategy> _map =
        strategies.ToDictionary(s => s.DatasetKey, StringComparer.OrdinalIgnoreCase);

    public ICsvDatasetStrategy Resolve(string datasetKey) =>
        _map.TryGetValue((datasetKey ?? string.Empty).Trim(), out var strategy)
            ? strategy
            : throw new ArgumentException($"Loại dữ liệu CSV '{datasetKey}' không được hỗ trợ.");

    public IReadOnlyList<ICsvDatasetStrategy> GetAll() => [.. _map.Values.OrderBy(s => s.DatasetKey)];
}

public sealed class StudentCsvDatasetStrategy(
    ApplicationDbContext db,
    ICsvStreamEngine engine,
    ICsvRecordMapper<StudentCsvRecord> mapper,
    IPasswordHasher passwordHasher) : ICsvDatasetStrategy
{
    private const int BatchSize = 500;
    private const string DefaultImportedPassword = "CampusDemo@123";

    public string DatasetKey => "students";
    public string DisplayName => "Danh sách Sinh viên";
    public string Description => "Xuất / Nhập hàng loạt hồ sơ sinh viên kèm tài khoản Gmail đã xác thực (hỗ trợ tệp CSV lớn theo luồng streaming).";
    public bool SupportsImport => true;
    public string ExportFileName => $"campus-students-{DateTime.Now:yyyyMMdd-HHmm}.csv";
    public string[] TemplateHeaders => mapper.Headers;
    public string[] SampleRow => ["SV2701", "Nguyễn Hoàng Minh", "nguyenhoangminh2701@gmail.com", "0912342701", "2026-09-01", "Active"];

    public Task<long> ExportToStreamAsync(Stream output, CancellationToken cancellationToken = default) =>
        engine.WriteStreamAsync(output, StreamStudentsAsync(cancellationToken), mapper, cancellationToken);

    private async IAsyncEnumerable<StudentCsvRecord> StreamStudentsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = db.Students.AsNoTracking()
            .OrderBy(s => s.StudentCode)
            .Select(s => new StudentCsvRecord(
                s.StudentCode,
                s.FullName,
                s.Email,
                s.PhoneNumber,
                DateOnly.FromDateTime(s.EnrolledOn),
                s.Status));

        await foreach (var record in query.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            yield return record;
        }
    }

    public async Task<CsvImportReport> ImportFromStreamAsync(Stream input, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var report = new CsvImportReportBuilder(DatasetKey, DisplayName);
        var defaultPasswordHash = passwordHasher.Hash(DefaultImportedPassword);

        var existingStudentsByCode = await db.Students
            .ToDictionaryAsync(s => s.StudentCode.Trim().ToUpperInvariant(), cancellationToken);
        var existingUserEmails = (await db.Users.AsNoTracking()
            .Select(u => u.Email.Trim().ToLower())
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingLinkedGmails = (await db.Users.AsNoTracking()
            .Where(u => u.LinkedGmail != null)
            .Select(u => u.LinkedGmail!.Trim().ToLower())
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var pendingBatch = new List<(int RowNumber, StudentCsvRecord Record)>(BatchSize);

        await foreach (var parsed in engine.ReadStreamAsync(input, mapper, cancellationToken))
        {
            report.IncrementRead();
            if (!parsed.Succeeded || parsed.Value is null)
            {
                report.AddError(parsed.RowNumber, parsed.Error ?? "Dòng CSV không hợp lệ.");
                continue;
            }

            pendingBatch.Add((parsed.RowNumber, parsed.Value));
            if (pendingBatch.Count >= BatchSize)
            {
                await FlushBatchAsync(pendingBatch, existingStudentsByCode, existingUserEmails, existingLinkedGmails, defaultPasswordHash, report, cancellationToken);
                pendingBatch.Clear();
            }
        }

        if (pendingBatch.Count > 0)
        {
            await FlushBatchAsync(pendingBatch, existingStudentsByCode, existingUserEmails, existingLinkedGmails, defaultPasswordHash, report, cancellationToken);
        }

        sw.Stop();
        return report.WithElapsedMilliseconds(sw.ElapsedMilliseconds).Build();
    }

    private async Task FlushBatchAsync(
        List<(int RowNumber, StudentCsvRecord Record)> batch,
        Dictionary<string, Student> existingStudentsByCode,
        HashSet<string> existingUserEmails,
        HashSet<string> existingLinkedGmails,
        string defaultPasswordHash,
        CsvImportReportBuilder report,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var toCreate = new List<(StudentCsvRecord Record, UserAccount Account)>();

        foreach (var (rowNumber, rec) in batch)
        {
            var codeKey = rec.StudentCode.Trim().ToUpperInvariant();
            if (existingStudentsByCode.TryGetValue(codeKey, out var existing))
            {
                existing.FullName = rec.FullName;
                existing.PhoneNumber = rec.PhoneNumber;
                existing.Status = rec.Status;
                existing.EnrolledOn = rec.EnrolledOn.ToDateTime(TimeOnly.MinValue);
                report.IncrementUpdated();
                continue;
            }

            if (existingUserEmails.Contains(rec.Email) || existingLinkedGmails.Contains(rec.Email))
            {
                report.AddError(rowNumber, $"Gmail '{rec.Email}' đã tồn tại ở tài khoản khác (bỏ qua mã {rec.StudentCode}).");
                report.IncrementSkipped();
                continue;
            }

            var account = new UserAccount
            {
                Email = rec.Email,
                FullName = rec.FullName,
                PasswordHash = defaultPasswordHash,
                Role = UserRoles.Student,
                IsActive = true,
                MustChangePassword = true,
                LinkedGmail = rec.Email,
                GmailVerifiedAtUtc = now,
                CreatedAtUtc = now
            };
            db.Users.Add(account);
            existingUserEmails.Add(rec.Email);
            existingLinkedGmails.Add(rec.Email);
            toCreate.Add((rec, account));
        }

        await db.SaveChangesAsync(cancellationToken);

        foreach (var (rec, account) in toCreate)
        {
            var student = new Student
            {
                UserId = account.Id,
                StudentCode = rec.StudentCode,
                FullName = rec.FullName,
                Email = rec.Email,
                PhoneNumber = rec.PhoneNumber,
                EnrolledOn = rec.EnrolledOn.ToDateTime(TimeOnly.MinValue),
                Status = rec.Status
            };
            db.Students.Add(student);
            existingStudentsByCode[rec.StudentCode.Trim().ToUpperInvariant()] = student;
            report.IncrementInserted();
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class CourseCsvDatasetStrategy(
    ApplicationDbContext db,
    ICsvStreamEngine engine,
    ICsvRecordMapper<CourseCsvRecord> mapper) : ICsvDatasetStrategy
{
    private const int BatchSize = 500;

    public string DatasetKey => "courses";
    public string DisplayName => "Danh mục Môn học";
    public string Description => "Xuất / Nhập hàng loạt môn học kèm khoa phụ trách và học kỳ chuẩn (hỗ trợ tệp CSV lớn).";
    public bool SupportsImport => true;
    public string ExportFileName => $"campus-courses-{DateTime.Now:yyyyMMdd-HHmm}.csv";
    public string[] TemplateHeaders => mapper.Headers;
    public string[] SampleRow => ["SE399", "Thực hành Kiến trúc Microservices", "3", "Công nghệ phần mềm", "3", "Thiết kế và triển khai dịch vụ phân tán."];

    public Task<long> ExportToStreamAsync(Stream output, CancellationToken cancellationToken = default) =>
        engine.WriteStreamAsync(output, StreamCoursesAsync(cancellationToken), mapper, cancellationToken);

    private async IAsyncEnumerable<CourseCsvRecord> StreamCoursesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var programs = await db.Set<StudyProgram>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var links = (await db.Set<ProgramCourse>().AsNoTracking().ToListAsync(cancellationToken))
            .GroupBy(pc => pc.CourseId)
            .ToDictionary(g => g.Key, g => g.First());

        var query = db.Courses.AsNoTracking().OrderBy(c => c.CourseCode);
        await foreach (var c in query.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            links.TryGetValue(c.Id, out var link);
            var facName = link is not null && programs.TryGetValue(link.StudyProgramId, out var fn) ? fn : string.Empty;
            yield return new CourseCsvRecord(c.CourseCode, c.Name, c.Credits, facName, link?.SemesterNo ?? 1, c.Description);
        }
    }

    public async Task<CsvImportReport> ImportFromStreamAsync(Stream input, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var report = new CsvImportReportBuilder(DatasetKey, DisplayName);

        var existingCourses = await db.Courses.ToDictionaryAsync(c => c.CourseCode.Trim().ToUpperInvariant(), cancellationToken);
        var programs = await db.Set<StudyProgram>().ToDictionaryAsync(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase, cancellationToken);
        var programCourses = await db.Set<ProgramCourse>().ToListAsync(cancellationToken);
        var linkByCourseId = programCourses.GroupBy(pc => pc.CourseId).ToDictionary(g => g.Key, g => g.First());

        var countInBatch = 0;
        var pendingLinks = new List<(Course Course, string FacultyName, int SemesterNo)>();

        await foreach (var parsed in engine.ReadStreamAsync(input, mapper, cancellationToken))
        {
            report.IncrementRead();
            if (!parsed.Succeeded || parsed.Value is null)
            {
                report.AddError(parsed.RowNumber, parsed.Error ?? "Dòng CSV môn học không hợp lệ.");
                continue;
            }

            var rec = parsed.Value;
            Course course;
            if (existingCourses.TryGetValue(rec.CourseCode, out var found))
            {
                found.Name = rec.Name;
                found.Credits = rec.Credits;
                found.Description = rec.Description;
                course = found;
                report.IncrementUpdated();
            }
            else
            {
                course = new Course
                {
                    CourseCode = rec.CourseCode,
                    Name = rec.Name,
                    Credits = rec.Credits,
                    Description = rec.Description
                };
                db.Courses.Add(course);
                existingCourses[rec.CourseCode] = course;
                report.IncrementInserted();
            }

            if (!string.IsNullOrWhiteSpace(rec.FacultyName))
            {
                if (!programs.TryGetValue(rec.FacultyName, out var prog))
                {
                    prog = new StudyProgram { Name = rec.FacultyName };
                    db.Add(prog);
                    programs[rec.FacultyName] = prog;
                }
                pendingLinks.Add((course, rec.FacultyName, rec.SemesterNo));
            }

            countInBatch++;
            if (countInBatch >= BatchSize)
            {
                await SaveCourseBatchAsync(pendingLinks, programs, linkByCourseId, cancellationToken);
                pendingLinks.Clear();
                countInBatch = 0;
            }
        }

        if (countInBatch > 0 || pendingLinks.Count > 0)
        {
            await SaveCourseBatchAsync(pendingLinks, programs, linkByCourseId, cancellationToken);
        }

        sw.Stop();
        return report.WithElapsedMilliseconds(sw.ElapsedMilliseconds).Build();
    }

    private async Task SaveCourseBatchAsync(
        List<(Course Course, string FacultyName, int SemesterNo)> pendingLinks,
        Dictionary<string, StudyProgram> programs,
        Dictionary<int, ProgramCourse> linkByCourseId,
        CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        foreach (var (course, facName, semNo) in pendingLinks)
        {
            if (!programs.TryGetValue(facName, out var prog)) continue;
            if (linkByCourseId.TryGetValue(course.Id, out var existingLink))
            {
                existingLink.StudyProgramId = prog.Id;
                existingLink.SemesterNo = semNo;
            }
            else
            {
                var pc = new ProgramCourse { CourseId = course.Id, StudyProgramId = prog.Id, SemesterNo = semNo };
                db.Add(pc);
                linkByCourseId[course.Id] = pc;
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class GradeCsvDatasetStrategy(
    ApplicationDbContext db,
    ICsvStreamEngine engine,
    ICsvRecordMapper<GradeCsvRecord> mapper) : ICsvDatasetStrategy
{
    public string DatasetKey => "grades";
    public string DisplayName => "Bảng điểm toàn trường";
    public string Description => "Xuất toàn bộ bảng điểm thành phần theo học kỳ, lớp, môn học và sinh viên dạng CSV chuẩn Excel.";
    public bool SupportsImport => false;
    public string ExportFileName => $"campus-grades-{DateTime.Now:yyyyMMdd-HHmm}.csv";
    public string[] TemplateHeaders => mapper.Headers;
    public string[] SampleRow => ["HK1 2026–2027", "SE201-01", "SE201", "Kiến trúc và Phát triển phần mềm", "SV2501", "Bùi Phương Thảo", "Thực hành & Giữa kỳ", "40", "8.70", "Published"];

    public Task<long> ExportToStreamAsync(Stream output, CancellationToken cancellationToken = default) =>
        engine.WriteStreamAsync(output, StreamGradesAsync(cancellationToken), mapper, cancellationToken);

    private async IAsyncEnumerable<GradeCsvRecord> StreamGradesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query =
            from g in db.Set<Grade>().AsNoTracking()
            join a in db.Set<Assessment>().AsNoTracking() on g.AssessmentId equals a.Id
            join sec in db.Set<ClassSection>().AsNoTracking() on a.SectionId equals sec.Id
            join t in db.Set<AcademicTerm>().AsNoTracking() on sec.TermId equals t.Id
            join c in db.Courses.AsNoTracking() on sec.CourseId equals c.Id
            join st in db.Students.AsNoTracking() on g.StudentId equals st.Id
            orderby t.Start descending, sec.SectionCode, st.StudentCode, a.Id
            select new GradeCsvRecord(
                t.Name, sec.SectionCode, c.CourseCode, c.Name,
                st.StudentCode, st.FullName, a.Name, a.Weight, g.Score, g.State);

        await foreach (var row in query.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            yield return row;
        }
    }

    public Task<CsvImportReport> ImportFromStreamAsync(Stream input, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bảng điểm chỉ do Giảng viên trực tiếp chấm trong hệ thống, không nhập đè từ CSV.");
}
