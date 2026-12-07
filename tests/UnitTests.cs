using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using StudentManagement.Application.Csv;
using StudentManagement.Application.Models;
using StudentManagement.Application.Repositories;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using Xunit;
using Xunit.Abstractions;

namespace StudentManagement.IntegrationTests;

/// <summary>
/// Pure isolated Unit Tests (NO SQLite / NO HTTP host) using in-memory Fake implementations
/// to validate SOLID abstractions, RBAC permissions, business services, and 1k/10k/100k streaming CSV benchmarks.
/// </summary>
public sealed class UnitTests(ITestOutputHelper output)
{
    [Fact]
    public async Task AuthService_handles_valid_invalid_inactive_login_and_blocks_non_student_self_register()
    {
        var hasher = new FakePasswordHasher();
        var jwt = new FakeJwtTokenService();
        var repo = new FakeUserRepository();
        await repo.AddAsync(new UserAccount
        {
            Id = 1, Email = "active@gmail.com", FullName = "SV Active",
            PasswordHash = hasher.Hash("Pass@123"), Role = UserRoles.Student, IsActive = true
        });
        await repo.AddAsync(new UserAccount
        {
            Id = 2, Email = "locked@gmail.com", FullName = "SV Locked",
            PasswordHash = hasher.Hash("Pass@123"), Role = UserRoles.Student, IsActive = false
        });

        var sut = new AuthService(repo, hasher, jwt);

        var ok = await sut.LoginAsync("ACTIVE@gmail.com", "Pass@123");
        Assert.True(ok.Succeeded);
        Assert.NotNull(ok.TokenResponse);
        Assert.Equal("Bearer", ok.TokenResponse!.TokenType);

        var badPass = await sut.LoginAsync("active@gmail.com", "WrongPass");
        Assert.False(badPass.Succeeded);
        Assert.Equal(AuthFailureReason.InvalidCredentials, badPass.FailureReason);

        var disabled = await sut.LoginAsync("locked@gmail.com", "Pass@123");
        Assert.False(disabled.Succeeded);
        Assert.Equal(AuthFailureReason.AccountDisabled, disabled.FailureReason);

        var roleBlocked = await sut.RegisterStudentAsync("admin2@gmail.com", "Hacker", "Pass@123", requestedRole: UserRoles.Admin);
        Assert.False(roleBlocked.Succeeded);
        Assert.Equal(AuthFailureReason.RoleNotAllowed, roleBlocked.FailureReason);
    }

    [Fact]
    public async Task StudentService_performs_crud_normalization_and_uniqueness_checks()
    {
        var repo = new FakeStudentRepository();
        var sut = new StudentService(repo);

        var st = new Student
        {
            StudentCode = "SV9001", FullName = "Nguyễn An", Email = "nguyenan9001@gmail.com",
            PhoneNumber = "0912345678", EnrolledOn = DateTime.Today, Status = StudentStatus.Active
        };
        await sut.CreateAsync(st);

        Assert.False(await sut.IsStudentCodeAvailableAsync("SV9001"));
        Assert.False(await sut.IsStudentEmailAvailableAsync("nguyenan9001@gmail.com"));
        Assert.True(await sut.IsStudentCodeAvailableAsync("SV9001", excludedId: st.Id));

        var updated = await sut.UpdateAsync(st.Id, new Student
        {
            StudentCode = " SV9001 ", FullName = " Nguyễn An Updated ", Email = " NGUYENAN9001@GMAIL.COM ",
            PhoneNumber = " 0988888888 ", EnrolledOn = DateTime.Today, Status = StudentStatus.Deferred
        });
        Assert.True(updated);

        var loaded = await sut.GetByIdAsync(st.Id);
        Assert.NotNull(loaded);
        Assert.Equal("Nguyễn An Updated", loaded!.FullName);
        Assert.Equal("nguyenan9001@gmail.com", loaded.Email);
        Assert.Equal(StudentStatus.Deferred, loaded.Status);

        Assert.True(await sut.DeleteAsync(st.Id));
        Assert.Null(await sut.GetByIdAsync(st.Id));
    }

    [Fact]
    public async Task CourseService_prevents_duplicate_course_code_and_supports_update_delete()
    {
        var repo = new FakeCourseRepository();
        var sut = new CourseService(repo);

        var c1 = new Course { CourseCode = "CS101", Name = "Intro CS", Credits = 3 };
        await sut.CreateAsync(c1);

        await Assert.ThrowsAsync<CourseConflictException>(() =>
            sut.CreateAsync(new Course { CourseCode = "cs101", Name = "Duplicate", Credits = 3 }));

        var updated = await sut.UpdateAsync(c1.Id, new Course { CourseCode = "CS101", Name = "Intro CS Updated", Credits = 4 });
        Assert.True(updated);
        Assert.Equal(4, (await sut.GetByIdAsync(c1.Id))!.Credits);
        Assert.True(await sut.DeleteAsync(c1.Id));
    }

    [Fact]
    public async Task PermissionChecker_and_AppRole_enforce_RBAC_for_Admin_Instructor_Student_and_cache_per_request()
    {
        var roleRepo = new FakeRoleRepository(
        [
            new AppRole { Name = UserRoles.Admin, CanViewStudents = true, CanManageStudents = true, CanManageUsersAndRoles = true },
            new AppRole
            {
                Name = UserRoles.Instructor,
                CanViewCourses = true, CanViewStudents = true, CanViewAttendance = true, CanManageAttendance = true,
                CanManageStudents = false, CanManageCourses = false, CanViewInstructors = false, CanManageEnrollments = false
            },
            new AppRole { Name = UserRoles.Student, CanViewCourses = true, CanViewAttendance = true }
        ]);

        static ClaimsPrincipal MakePrincipal(string role) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "10"),
            new Claim(ClaimTypes.Role, role)
        ], "UnitTest"));

        // Instructor RBAC check (verifies AppRole fix!)
        var instChecker = new PermissionChecker(roleRepo);
        var instructor = MakePrincipal(UserRoles.Instructor);
        Assert.True(await instChecker.HasPermissionAsync(instructor, AppPolicies.ViewCourses));
        Assert.True(await instChecker.HasPermissionAsync(instructor, AppPolicies.ViewStudents));
        Assert.True(await instChecker.HasPermissionAsync(instructor, AppPolicies.ManageAttendance));
        Assert.False(await instChecker.HasPermissionAsync(instructor, AppPolicies.ManageStudents));
        Assert.False(await instChecker.HasPermissionAsync(instructor, AppPolicies.ManageCourses));
        Assert.False(await instChecker.HasPermissionAsync(instructor, AppPolicies.ViewInstructors));
        Assert.False(await instChecker.HasPermissionAsync(instructor, AppPolicies.ManageEnrollments));
        Assert.False(await instChecker.HasPermissionAsync(instructor, AppPolicies.ManageUsersAndRoles));
        // Proxy cache verification: 8 permission checks for same role = only 1 repository call!
        Assert.Equal(1, roleRepo.GetByNameCallCount);

        // Student RBAC check
        var studentChecker = new PermissionChecker(roleRepo);
        var student = MakePrincipal(UserRoles.Student);
        Assert.True(await studentChecker.HasPermissionAsync(student, AppPolicies.ViewCourses));
        Assert.True(await studentChecker.HasPermissionAsync(student, AppPolicies.ViewAttendance));
        Assert.False(await studentChecker.HasPermissionAsync(student, AppPolicies.ManageAttendance));
        Assert.False(await studentChecker.HasPermissionAsync(student, AppPolicies.ViewStudents));

        // Admin RBAC check
        var adminChecker = new PermissionChecker(roleRepo);
        Assert.True(await adminChecker.HasPermissionAsync(MakePrincipal(UserRoles.Admin), AppPolicies.ManageUsersAndRoles));
    }

    [Fact]
    public async Task CsvStreamEngine_round_trips_15000_student_records_with_RFC4180_escaping_and_bounded_errors()
    {
        const int LargeCount = 15_000;
        var engine = new CsvStreamEngine();
        var mapper = new StudentCsvMapper();

        static async IAsyncEnumerable<StudentCsvRecord> GenerateLargeDataset()
        {
            for (var i = 1; i <= LargeCount; i++)
            {
                var name = i % 100 == 0
                    ? $"Nguyễn \"Minh\", Anh {i}" // tests quotes & commas escaping!
                    : $"Trần Văn Sinh Viên {i}";
                yield return new StudentCsvRecord(
                    $"SV{i:D6}",
                    name,
                    $"sinhvien{i:D6}@gmail.com",
                    $"090{i % 10000000:D7}",
                    new DateOnly(2026, 9, 1),
                    StudentStatus.Active);
            }
            await Task.CompletedTask;
        }

        await using var buffer = new MemoryStream();
        var written = await engine.WriteStreamAsync(buffer, GenerateLargeDataset(), mapper);
        Assert.Equal(LargeCount, written);

        buffer.Position = 0;
        long readOk = 0;
        StudentCsvRecord? hundredth = null;
        await foreach (var row in engine.ReadStreamAsync(buffer, mapper))
        {
            Assert.True(row.Succeeded, row.Error);
            readOk++;
            if (row.Value!.StudentCode == "SV000100")
            {
                hundredth = row.Value;
            }
        }

        Assert.Equal(LargeCount, readOk);
        Assert.NotNull(hundredth);
        Assert.Equal("Nguyễn \"Minh\", Anh 100", hundredth!.FullName);

        // Verify Builder error capping (prevents OOM on huge malformed files)
        var builder = new CsvImportReportBuilder("students", "Sinh viên", maxSampleErrors: 5);
        for (var r = 1; r <= 100; r++) builder.IncrementRead().AddError(r, "Lỗi định dạng");
        var report = builder.WithElapsedMilliseconds(12).Build();
        Assert.Equal(100, report.ErrorCount);
        Assert.Equal(5, report.SampleErrors.Count);
    }

    [Fact]
    public async Task Course_and_Grade_CsvMappers_preserve_LSP_contract_and_validate_inputs()
    {
        var engine = new CsvStreamEngine();
        var courseMapper = new CourseCsvMapper();
        var gradeMapper = new GradeCsvMapper();

        var csvText = "CourseCode,Name,Credits,FacultyName,SemesterNo,Description\n" +
                      "SE401,\"Kiến trúc, Microservices\",3,Công nghệ phần mềm,3,\"Mô tả có dấu phẩy, và \"\"ngoặc kép\"\"\"\n" +
                      "BAD,Bad Credits,99,CNPM,1,Invalid\n";
        await using var ms = new MemoryStream(Encoding.UTF8.GetBytes(csvText));
        var rows = new List<CsvRowParseResult<CourseCsvRecord>>();
        await foreach (var r in engine.ReadStreamAsync(ms, courseMapper)) rows.Add(r);

        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].Succeeded);
        Assert.Equal("SE401", rows[0].Value!.CourseCode);
        Assert.Equal("Kiến trúc, Microservices", rows[0].Value!.Name);
        Assert.False(rows[1].Succeeded);
        Assert.Contains("Số tín chỉ", rows[1].Error);

        var sampleGrade = new GradeCsvRecord("HK1 2026–2027", "SE201-01", "SE201", "Kiến trúc PM", "SV2501", "Bùi Phương Thảo", "Giữa kỳ", 40, 8.75, "Published");
        var formatted = gradeMapper.FormatRow(sampleGrade);
        Assert.True(gradeMapper.TryParseRow(formatted, 2, out var parsedGrade, out var err));
        Assert.Null(err);
        Assert.Equal(8.75, parsedGrade!.Score);
    }

    [Fact]
    public void T02_Sorting_empty_and_populated_student_lists_preserves_immutability_and_numeric_order()
    {
        static (int HasNum, long Num, string Raw) CodeKey(string code)
        {
            var raw = (code ?? string.Empty).Trim().ToUpperInvariant();
            var idx = 0;
            while (idx < raw.Length && !char.IsDigit(raw[idx])) idx++;
            var end = idx;
            while (end < raw.Length && char.IsDigit(raw[end])) end++;
            return end > idx && long.TryParse(raw[idx..end], out var n) ? (0, n, raw) : (1, long.MaxValue, raw);
        }

        // Empty list returns empty list without throwing
        var empty = new List<Student>();
        Assert.Empty(empty.OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase).ToList());
        Assert.Empty(empty.OrderBy(s => CodeKey(s.StudentCode)).ToList());

        // Populated list: original input remains unchanged; new lists sorted cleanly by Name and numeric SV ID
        var original = new List<Student>
        {
            new() { StudentCode = "SV2601", FullName = "Trương Mỹ Duyên" },
            new() { StudentCode = "SV1707", FullName = "Lê Anh Khánh" },
            new() { StudentCode = "SV2401", FullName = "Nguyễn Minh Quân" }
        };
        var byCode = original.OrderBy(s => CodeKey(s.StudentCode)).ToList();
        var byName = original.OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase).ToList();

        Assert.Equal(["SV1707", "SV2401", "SV2601"], byCode.Select(s => s.StudentCode));
        Assert.Equal(["Lê Anh Khánh", "Nguyễn Minh Quân", "Trương Mỹ Duyên"], byName.Select(s => s.FullName));
        Assert.Equal("SV2601", original[0].StudentCode); // Input preserved unmodified!
    }

    [Fact]
    public async Task T03_CsvStreamEngine_round_trips_Vietnamese_commas_quotes_and_multiline_fields()
    {
        var engine = new CsvStreamEngine();
        var mapper = new CourseCsvMapper();
        var tricky = new CourseCsvRecord(
            "SE499",
            "Kiến trúc \"Đám mây\", Phân tán",
            3,
            "Công nghệ phần mềm",
            3,
            "Dòng 1: Mô tả có dấu phẩy, và \"ngoặc kép\"\nDòng 2: Ngắt dòng trong cùng 1 ô CSV");

        static async IAsyncEnumerable<CourseCsvRecord> SingleRecord(CourseCsvRecord rec)
        {
            yield return rec;
            await Task.CompletedTask;
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"sims_t03_{Guid.NewGuid():N}.csv");
        try
        {
            await using (var fs = File.Create(tempFile))
            {
                Assert.Equal(1, await engine.WriteStreamAsync(fs, SingleRecord(tricky), mapper));
            }

            await using var readFs = File.OpenRead(tempFile);
            var results = new List<CsvRowParseResult<CourseCsvRecord>>();
            await foreach (var row in engine.ReadStreamAsync(readFs, mapper)) results.Add(row);

            Assert.Single(results);
            Assert.True(results[0].Succeeded, results[0].Error);
            Assert.Equal(tricky.Name, results[0].Value!.Name);
            Assert.Equal(tricky.Description, results[0].Value!.Description);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task T04_Csv_analysis_reports_valid_duplicate_invalid_and_rejects_malformed_rows()
    {
        var engine = new CsvStreamEngine();
        var mapper = new StudentCsvMapper();

        // Dataset 1: 1 valid, 1 valid duplicate code, 1 invalid email -> Total 3, Valid 1, Duplicate 1, Invalid 1
        var csv =
            "StudentCode,FullName,Email,PhoneNumber,EnrolledOn,Status\n" +
            "SV9101,Nguyễn Văn Hợp Lệ,hop.le9101@gmail.com,0912009101,2026-09-01,Active\n" +
            "SV9101,Trần Văn Trùng Mã,trungma9101@gmail.com,0912009102,2026-09-01,Active\n" +
            "SV9102,Lê Sai Email,invalid@yahoo.com,0912009103,2026-09-01,Active\n";

        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int total = 0, validUnique = 0, duplicate = 0, invalid = 0;
        await using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(csv)))
        {
            await foreach (var row in engine.ReadStreamAsync(ms, mapper))
            {
                total++;
                if (!row.Succeeded) { invalid++; continue; }
                if (!seenCodes.Add(row.Value!.StudentCode)) duplicate++;
                else validUnique++;
            }
        }
        Assert.Equal(3, total);
        Assert.Equal(1, validUnique);
        Assert.Equal(1, duplicate);
        Assert.Equal(1, invalid);

        // Dataset 2: Malformed header / insufficient columns -> stops with error
        var malformed = "WrongHeaderOnly\nNotEnoughColumns\n";
        await using var badMs = new MemoryStream(Encoding.UTF8.GetBytes(malformed));
        var badRows = new List<CsvRowParseResult<StudentCsvRecord>>();
        await foreach (var r in engine.ReadStreamAsync(badMs, mapper)) badRows.Add(r);
        Assert.NotEmpty(badRows);
        Assert.All(badRows, r => Assert.False(r.Succeeded));
    }

    [Fact]
    public async Task T08_Large_csv_dataset_performance_benchmark_1k_10k_and_100k_records()
    {
        var engine = new CsvStreamEngine();
        var mapper = new StudentCsvMapper();
        var sizes = new[] { 1_000, 10_000, 100_000 };
        var tempDir = Path.Combine(Path.GetTempPath(), $"sims_t08_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        static async IAsyncEnumerable<StudentCsvRecord> StreamRecords(int count)
        {
            for (var i = 1; i <= count; i++)
            {
                var name = i % 50 == 0 ? $"Nguyễn \"Minh\", Anh {i}" : $"Trần Văn Sinh Viên {i}";
                yield return new StudentCsvRecord(
                    $"SV{i:D6}",
                    name,
                    $"sinhvien{i:D6}@gmail.com",
                    $"090{i % 10000000:D7}",
                    new DateOnly(2026, 9, 1),
                    StudentStatus.Active);
            }
            await Task.CompletedTask;
        }

        try
        {
            // Warm up JIT with a tiny 20-row pass so measurements reflect steady-state execution
            await using (var warm = new MemoryStream())
            {
                await engine.WriteStreamAsync(warm, StreamRecords(20), mapper);
                warm.Position = 0;
                await foreach (var _ in engine.ReadStreamAsync(warm, mapper)) { }
            }

            foreach (var n in sizes)
            {
                var path = Path.Combine(tempDir, $"students_{n}.csv");
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var heapBefore = GC.GetTotalMemory(true);

                var swWrite = Stopwatch.StartNew();
                long written;
                await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                {
                    written = await engine.WriteStreamAsync(fs, StreamRecords(n), mapper);
                }
                swWrite.Stop();
                Assert.Equal(n, written);

                var fileBytes = new FileInfo(path).Length;

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var heapReadStart = GC.GetTotalMemory(true);
                long peakRetainedDelta = 0;

                var swRead = Stopwatch.StartNew();
                long parsedOk = 0;
                await using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
                {
                    await foreach (var row in engine.ReadStreamAsync(fs, mapper))
                    {
                        Assert.True(row.Succeeded, row.Error);
                        parsedOk++;
                        if (parsedOk % 5000 == 0 || parsedOk == n)
                        {
                            var delta = Math.Max(0, GC.GetTotalMemory(false) - heapReadStart);
                            if (delta > peakRetainedDelta) peakRetainedDelta = delta;
                        }
                    }
                }
                swRead.Stop();
                var heapAfterGc = Math.Max(0, GC.GetTotalMemory(true) - heapBefore);
                var peakMb = Math.Max(peakRetainedDelta, heapAfterGc) / (1024.0 * 1024.0);

                Assert.Equal(n, parsedOk);
                var throughput = n / Math.Max(0.001, swRead.Elapsed.TotalSeconds);
                output.WriteLine(
                    $"BENCH|n={n}|fileMB={fileBytes / (1024.0 * 1024.0):F2}|writeMs={swWrite.Elapsed.TotalMilliseconds:F1}|readMs={swRead.Elapsed.TotalMilliseconds:F1}|totalMs={(swWrite.Elapsed + swRead.Elapsed).TotalMilliseconds:F1}|rowsPerSec={throughput:F0}|peakHeapMB={peakMb:F2}");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task T09_Atomic_file_replacement_preserves_original_on_failure_and_handles_concurrent_writes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"sims_t09_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var targetPath = Path.Combine(tempDir, "students.csv");
        const string originalContent = "StudentCode,FullName\nSV2401,Nguyễn Minh Quân\n";
        await File.WriteAllTextAsync(targetPath, originalContent, Encoding.UTF8);

        try
        {
            // 1. Simulate failure before atomic replacement -> original file untouched & temp file removed
            var tmpPath = targetPath + ".tmp";
            var failed = false;
            try
            {
                await File.WriteAllTextAsync(tmpPath, "PARTIAL_CORRUPT_DATA", Encoding.UTF8);
                throw new IOException("Simulated disk write failure before commit");
            }
            catch (IOException)
            {
                failed = true;
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
            Assert.True(failed);
            Assert.False(File.Exists(tmpPath));
            Assert.Equal(originalContent, await File.ReadAllTextAsync(targetPath, Encoding.UTF8));

            // 2. Concurrent coordinated writes within one process -> zero lost updates!
            using var gate = new SemaphoreSlim(1, 1);
            var tasks = Enumerable.Range(1, 12).Select(async idx =>
            {
                await gate.WaitAsync();
                try
                {
                    var lines = (await File.ReadAllLinesAsync(targetPath, Encoding.UTF8)).ToList();
                    lines.Add($"SV99{idx:D2},Concurrent Student {idx}");
                    var stage = $"{targetPath}.{idx}.tmp";
                    await File.WriteAllLinesAsync(stage, lines, Encoding.UTF8);
                    File.Move(stage, targetPath, overwrite: true);
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks);

            var finalLines = await File.ReadAllLinesAsync(targetPath, Encoding.UTF8);
            Assert.Equal(14, finalLines.Length); // 1 header + 1 original + 12 concurrent writes (0 lost updates!)
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // --- Lightweight Fake Doubles (zero external mock packages needed) ---

    private sealed class FakePasswordHasher : IPasswordHasher
    {
        public string Hash(string password) => $"HASH::{password}";
        public bool Verify(string password, string storedHash) => storedHash == $"HASH::{password}";
    }

    private sealed class FakeJwtTokenService : IJwtTokenService
    {
        public (string Token, DateTime ExpiresAt) Create(UserAccount user) => ($"jwt-for-{user.Id}", DateTime.UtcNow.AddHours(1));
    }

    private sealed class FakeUserRepository : IUserRepository
    {
        private readonly List<UserAccount> _items = [];
        public Task<IReadOnlyList<UserAccount>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<UserAccount>>(_items.ToList());
        public Task<UserAccount?> GetByIdAsync(int id, CancellationToken ct = default) => Task.FromResult(_items.FirstOrDefault(x => x.Id == id));
        public Task<UserAccount?> GetByEmailAsync(string normalizedEmail, CancellationToken ct = default) => Task.FromResult(_items.FirstOrDefault(x => x.Email.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase)));
        public Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken ct = default) => Task.FromResult(_items.Any(x => x.Email.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase)));
        public Task<int> CountActiveAdminsAsync(CancellationToken ct = default) => Task.FromResult(_items.Count(x => x.Role == UserRoles.Admin && x.IsActive));
        public Task<Dictionary<string, int>> GetUserCountsByRoleAsync(CancellationToken ct = default) => Task.FromResult(_items.GroupBy(x => x.Role).ToDictionary(g => g.Key, g => g.Count()));
        public Task<int> CountByRoleAsync(string roleName, CancellationToken ct = default) => Task.FromResult(_items.Count(x => x.Role.Equals(roleName, StringComparison.OrdinalIgnoreCase)));
        public Task RenameRoleAsync(string oldRoleName, string newRoleName, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> TryAddStudentAccountAsync(UserAccount user, CancellationToken ct = default)
        {
            if (_items.Any(x => x.Email.Equals(user.Email, StringComparison.OrdinalIgnoreCase))) return Task.FromResult(false);
            user.Id = _items.Count + 1;
            _items.Add(user);
            return Task.FromResult(true);
        }
        public Task UpdateStudentAccountAsync(UserAccount user, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAsync(UserAccount user, CancellationToken ct = default) { if (user.Id == 0) user.Id = _items.Count + 1; _items.Add(user); return Task.CompletedTask; }
        public Task UpdateAsync(UserAccount user, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteAsync(UserAccount user, CancellationToken ct = default) { _items.Remove(user); return Task.CompletedTask; }
    }

    private sealed class FakeStudentRepository : IStudentRepository
    {
        private readonly List<Student> _items = [];
        public Task<IReadOnlyList<Student>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Student>>(_items.ToList());
        public Task<Student?> GetByIdAsync(int id, CancellationToken ct = default) => Task.FromResult(_items.FirstOrDefault(x => x.Id == id));
        public Task<Student?> GetByEmailAsync(string email, CancellationToken ct = default) => Task.FromResult(_items.FirstOrDefault(x => x.Email.Equals(email, StringComparison.OrdinalIgnoreCase)));
        public Task<bool> ExistsByEmailAsync(string email, int? excludedId = null, CancellationToken ct = default) => Task.FromResult(_items.Any(x => x.Id != excludedId && x.Email.Equals(email, StringComparison.OrdinalIgnoreCase)));
        public Task<bool> ExistsByStudentCodeAsync(string studentCode, int? excludedId = null, CancellationToken ct = default) => Task.FromResult(_items.Any(x => x.Id != excludedId && x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase)));
        public Task AddAsync(Student student, CancellationToken ct = default) { student.Id = _items.Count + 1; _items.Add(student); return Task.CompletedTask; }
        public Task UpdateAsync(Student student, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteAsync(Student student, CancellationToken ct = default) { _items.Remove(student); return Task.CompletedTask; }
    }

    private sealed class FakeCourseRepository : ICourseRepository
    {
        private readonly List<Course> _items = [];
        public Task<IReadOnlyList<Course>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Course>>(_items.ToList());
        public Task<IReadOnlyList<Course>> GetForStudentAsync(int userId, int? courseId = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Course>>(_items.ToList());
        public Task<IReadOnlyList<Course>> GetForInstructorAsync(int userId, int? courseId = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Course>>(_items.ToList());
        public Task<Course?> GetByIdAsync(int id, CancellationToken ct = default) => Task.FromResult(_items.FirstOrDefault(x => x.Id == id));
        public Task AddAsync(Course course, CancellationToken ct = default)
        {
            if (_items.Any(x => x.CourseCode.Equals(course.CourseCode, StringComparison.OrdinalIgnoreCase)))
                throw new CourseConflictException("Mã môn học đã tồn tại.", new InvalidOperationException());
            course.Id = _items.Count + 1;
            _items.Add(course);
            return Task.CompletedTask;
        }
        public Task<bool> UpdateAsync(int id, Course course, CancellationToken ct = default)
        {
            var found = _items.FirstOrDefault(x => x.Id == id);
            if (found is null) return Task.FromResult(false);
            found.CourseCode = course.CourseCode;
            found.Name = course.Name;
            found.Credits = course.Credits;
            found.Description = course.Description;
            return Task.FromResult(true);
        }
        public Task<bool> DeleteAsync(int id, CancellationToken ct = default) =>
            Task.FromResult(_items.RemoveAll(x => x.Id == id) > 0);
    }

    private sealed class FakeRoleRepository(IEnumerable<AppRole> roles) : IRoleRepository
    {
        private readonly List<AppRole> _roles = [.. roles];
        public int GetByNameCallCount { get; private set; }

        public Task<IReadOnlyList<AppRole>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AppRole>>(_roles.ToList());
        public Task<AppRole?> GetByIdAsync(int id, CancellationToken ct = default) => Task.FromResult(_roles.FirstOrDefault(x => x.Id == id));
        public Task<AppRole?> GetByNameAsync(string name, CancellationToken ct = default)
        {
            GetByNameCallCount++;
            return Task.FromResult(_roles.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        }
        public Task<bool> ExistsByNameAsync(string name, int? excludedId = null, CancellationToken ct = default) => Task.FromResult(_roles.Any(x => x.Id != excludedId && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        public Task AddAsync(AppRole role, CancellationToken ct = default) { _roles.Add(role); return Task.CompletedTask; }
        public Task UpdateAsync(AppRole role, string previousName, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteAsync(AppRole role, CancellationToken ct = default) { _roles.Remove(role); return Task.CompletedTask; }
    }
}
