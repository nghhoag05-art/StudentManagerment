using System.Globalization;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Infrastructure.Persistence;

internal static class CampusV3UniversitySeed
{
    private const string Marker = "CampusV3UniversitySeed.v8";
    private const string DefaultPassword = "CampusDemo@123";
    private const string SeedReason = "Dữ liệu đào tạo thực tế v8 (2 ngành · 6 lớp · 27-30 SV/lớp · không có lớp mẫu nhỏ)";
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    public static async Task SeedAsync(ApplicationDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        if (await db.Set<PortalSetting>().AnyAsync(x => x.Key == Marker, cancellationToken))
        {
            return;
        }

        // Clean up previous v1..v7 & DevelopmentDemoData.v1 fake DEMO-* records while strictly preserving:
        // - PortalSetting Gmail SMTP config, admin@gmail.com, legacy upgrade fixtures, and custom real profiles (e.g. SV1707).
        await CleanupPreviousSeedVersionsAsync(db, cancellationToken);

        var adminId = await db.Users
            .Where(u => u.Role == UserRoles.Admin && u.IsActive)
            .OrderBy(u => u.Id)
            .Select(u => (int?)u.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? 1;

        var now = DateTime.UtcNow;
        var vnNow = DateTimeOffset.UtcNow.ToOffset(VietnamUtcOffset);
        var todayVn = DateOnly.FromDateTime(vnNow.DateTime);
        var weekStart = AcademicCalendar.StartOfWeek(todayVn);

        // =========================================================================
        // 1. TWO STREAMLINED FACULTIES / MAJORS (StudyProgram)
        // =========================================================================
        var facultyNames = new[]
        {
            "Công nghệ phần mềm",
            "Logistics & Chuỗi cung ứng"
        };

        var existingPrograms = await db.Set<StudyProgram>().ToDictionaryAsync(p => p.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var programs = new Dictionary<string, StudyProgram>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in facultyNames)
        {
            if (existingPrograms.TryGetValue(name, out var found)) programs[name] = found;
            else { var p = new StudyProgram { Name = name }; db.Add(p); programs[name] = p; }
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 2. EIGHT INSTRUCTORS (4 per faculty; all verified Gmail login)
        // =========================================================================
        var instructorSpecs = new[]
        {
            // Công nghệ phần mềm (4 GV)
            (Code: "GV01", Gmail: "hoangducmanh.gv@gmail.com",     Name: "TS. Hoàng Đức Mạnh",       Dept: "Công nghệ phần mềm"),
            (Code: "GV02", Gmail: "lethingocanh.se@gmail.com",     Name: "ThS. Lê Thị Ngọc Ánh",     Dept: "Công nghệ phần mềm"),
            (Code: "GV03", Gmail: "phamminhduc.se@gmail.com",      Name: "ThS. Phạm Minh Đức",       Dept: "Công nghệ phần mềm"),
            (Code: "GV04", Gmail: "voquocviet.se@gmail.com",       Name: "TS. Võ Quốc Việt",         Dept: "Công nghệ phần mềm"),
            // Logistics & Chuỗi cung ứng (4 GV)
            (Code: "GV05", Gmail: "lanphuong.log@gmail.com",       Name: "ThS. Phạm Thị Lan Phương", Dept: "Logistics & Chuỗi cung ứng"),
            (Code: "GV06", Gmail: "nguyenquockhanh.log@gmail.com", Name: "TS. Nguyễn Quốc Khánh",    Dept: "Logistics & Chuỗi cung ứng"),
            (Code: "GV07", Gmail: "dinhthithutrang.log@gmail.com", Name: "ThS. Đinh Thị Thu Trang",  Dept: "Logistics & Chuỗi cung ứng"),
            (Code: "GV08", Gmail: "ngothanhtam.log@gmail.com",     Name: "TS. Ngô Thanh Tâm",        Dept: "Logistics & Chuỗi cung ứng")
        };

        // =========================================================================
        // 3. 180 STUDENTS: 6 COHORTS x 27-29 SV (min 23, max 35) + 12 OTHER STATUSES
        // =========================================================================
        var firstNames = new[]
        {
            "Nguyễn", "Trần", "Lê", "Phạm", "Hoàng", "Vũ", "Đỗ", "Bùi", "Đặng", "Ngô",
            "Lý", "Dương", "Trương", "Trịnh", "Mai", "Tạ", "Hà", "Đoàn", "Cao", "Lương"
        };
        var middleLastNames = new[]
        {
            "Minh Quân", "Thảo Vy", "Hoàng Nam", "Khánh Linh", "Đức Anh", "Gia Bảo", "Thái Bình", "Mỹ Hạnh", "Quang Vinh", "Thùy Dương",
            "Phương Thảo", "Nhật Minh", "Bảo Trâm", "Tuấn Kiệt", "Hải Yến", "Quốc Trung", "Thiên Ân", "Kim Ngân", "Hoàng Hiệp", "Ngọc Ánh",
            "Mỹ Duyên", "Minh Khôi", "Thảo Nguyên", "Quang Huy", "Phương Linh", "Đức Thịnh", "Khánh Vy", "Minh Hiếu", "Bảo Ngọc", "Quốc Bảo",
            "Vân Anh", "Minh Triết", "Ngọc Lan", "Tuấn Anh", "Thu Hà", "Minh Khánh", "Hoàng Phúc", "Thành Đạt", "Ngọc Mai", "Thu Hiền",
            "Thanh Tùng", "Quỳnh Anh", "Anh Dũng", "Ngọc Diệp", "Trung Kiên", "Hồng Nhung", "Văn Tiến", "Lan Anh", "Quốc Việt", "Gia Hân",
            "Bảo Châu", "Khánh Duy", "Minh Ngọc", "Hoàng Long", "Thảo Nhi", "Đức Minh", "Ngọc Trâm", "Gia Hưng", "Phương Anh", "Nhật Anh"
        };

        var studentSpecs = new List<(string Code, string Gmail, string Name, string Phone, int DaysAgo, string Status, string? CohortName)>();

        void AddCohortStudents(string cohortName, string prefix, int startNum, int count, int daysAgo, int seedOffset, HashSet<int>? skipNums = null)
        {
            var added = 0;
            var num = startNum;
            while (added < count)
            {
                if (skipNums?.Contains(num) == true) { num++; continue; }
                var code = $"{prefix}{num:D2}";
                var fullName = code switch
                {
                    "SV2401" => "Nguyễn Minh Quân",
                    "SV2403" => "Lê Hoàng Nam",
                    "SV2501" => "Bùi Phương Thảo",
                    "SV2601" => "Trương Mỹ Duyên",
                    "SV2602" => "Trịnh Minh Khôi",
                    _ => $"{firstNames[(seedOffset + added) % firstNames.Length]} {middleLastNames[(seedOffset * 7 + added * 3) % middleLastNames.Length]}"
                };
                var gmail = code switch
                {
                    "SV2401" => "nguyenminhquan2401@gmail.com",
                    "SV2501" => "buiphuongthao2501@gmail.com",
                    "SV2601" => "truongmyduyen2601@gmail.com",
                    _ => $"sv{code.ToLowerInvariant()}@gmail.com"
                };
                var phone = $"09{(10 + ((seedOffset + added) % 89)):D2}{((num * 173 + seedOffset * 19 + added) % 900000 + 100000):D6}";
                studentSpecs.Add((code, gmail, fullName, phone, daysAgo, StudentStatus.Active, cohortName));
                added++;
                num++;
            }
        }

        // Ngành 1: Công nghệ phần mềm — 3 lớp (Kỳ 1: 28 SV, Kỳ 2: 28+1=29 SV, Kỳ 3: 27 SV)
        AddCohortStudents("CNPM-K26A", "SV26", 1,  28, 45,  0);
        AddCohortStudents("CNPM-K25A", "SV25", 1,  28, 260, 29);
        AddCohortStudents("CNPM-K24A", "SV24", 1,  27, 520, 58, skipNums: [2, 5]); // Reserve SV2402 & SV2405 for HeldBack retake!

        // Ngành 2: Logistics & Chuỗi cung ứng — 3 lớp (Kỳ 1: 28+1=29 SV, Kỳ 2: 28 SV, Kỳ 3: 27 SV)
        AddCohortStudents("LOG-K26A",  "SV26", 31, 28, 45,  87);
        AddCohortStudents("LOG-K25A",  "SV25", 31, 28, 260, 116);
        AddCohortStudents("LOG-K24A",  "SV24", 31, 27, 520, 145);

        // 2 HeldBack students retaking failed courses in lower-semester cohorts
        studentSpecs.Add(("SV2402", "tranthaovy2402@gmail.com", "Trần Thảo Vy", "0912342402", 520, StudentStatus.Active, "CNPM-K25A"));
        studentSpecs.Add(("SV2405", "vuducanh2405@gmail.com",   "Vũ Đức Anh",   "0912342405", 520, StudentStatus.Active, "LOG-K26A"));

        // 12 Realistic students across the remaining 4 statuses (Graduated, Deferred, Suspended, Withdrawn)
        studentSpecs.Add(("SV2301", "buithikimchi2301@gmail.com",    "Bùi Thị Kim Chi",    "0911232301", 780, StudentStatus.Graduated, null));
        studentSpecs.Add(("SV2302", "duongngocmai2302@gmail.com",    "Dương Ngọc Mai",     "0911232302", 780, StudentStatus.Graduated, null));
        studentSpecs.Add(("SV2303", "lythanhdat2303@gmail.com",      "Lý Thành Đạt",       "0911232303", 780, StudentStatus.Graduated, null));
        studentSpecs.Add(("SV2304", "ngothithuhien2304@gmail.com",   "Ngô Thị Thu Hiền",   "0911232304", 780, StudentStatus.Graduated, null));
        studentSpecs.Add(("SV2591", "caoducthinh2591@gmail.com",     "Cao Đức Thịnh",      "0987652591", 260, StudentStatus.Deferred,  null));
        studentSpecs.Add(("SV2491", "hoangminhtam2491@gmail.com",    "Hoàng Minh Tâm",     "0912342491", 520, StudentStatus.Deferred,  null));
        studentSpecs.Add(("SV2593", "phamthuyduong2593@gmail.com",   "Phạm Thùy Dương",    "0987652593", 260, StudentStatus.Deferred,  null));
        studentSpecs.Add(("SV2592", "chuminhhieu2592@gmail.com",     "Chu Minh Hiếu",      "0987652592", 260, StudentStatus.Suspended, null));
        studentSpecs.Add(("SV2492", "vothanhphong2492@gmail.com",    "Võ Thanh Phong",     "0912342492", 520, StudentStatus.Suspended, null));
        studentSpecs.Add(("SV2693", "dinhquocanh2693@gmail.com",     "Đinh Quốc Anh",      "0934562693", 45,  StudentStatus.Suspended, null));
        studentSpecs.Add(("SV2691", "phungquocbao2691@gmail.com",    "Phùng Quốc Bảo",     "0934562691", 45,  StudentStatus.Withdrawn, null));
        studentSpecs.Add(("SV2692", "nguyenthaoquyen2692@gmail.com", "Nguyễn Thảo Quyên",  "0934562692", 45,  StudentStatus.Withdrawn, null));

        var hash = Infrastructure.Auth.PasswordHasher.HashPassword(DefaultPassword);
        var userMap = new Dictionary<string, UserAccount>(StringComparer.OrdinalIgnoreCase);

        foreach (var inst in instructorSpecs)
        {
            var existingUser = await db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == inst.Gmail, cancellationToken);
            if (existingUser is not null)
            {
                existingUser.FullName = inst.Name;
                existingUser.Role = UserRoles.Instructor;
                existingUser.LinkedGmail = inst.Gmail;
                existingUser.GmailVerifiedAtUtc ??= now;
                existingUser.IsActive = true;
                userMap[inst.Code] = existingUser;
            }
            else
            {
                var u = new UserAccount
                {
                    Email = inst.Gmail, FullName = inst.Name, PasswordHash = hash,
                    Role = UserRoles.Instructor, IsActive = true, MustChangePassword = false,
                    LinkedGmail = inst.Gmail, GmailVerifiedAtUtc = now, CreatedAtUtc = now.AddDays(-120)
                };
                db.Users.Add(u);
                userMap[inst.Code] = u;
            }
        }

        foreach (var st in studentSpecs)
        {
            var existingUser = await db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == st.Gmail, cancellationToken);
            if (existingUser is not null)
            {
                existingUser.FullName = st.Name;
                existingUser.Role = UserRoles.Student;
                existingUser.LinkedGmail = st.Gmail;
                existingUser.GmailVerifiedAtUtc ??= now;
                existingUser.IsActive = true;
                userMap[st.Code] = existingUser;
            }
            else
            {
                var u = new UserAccount
                {
                    Email = st.Gmail, FullName = st.Name, PasswordHash = hash,
                    Role = UserRoles.Student, IsActive = true, MustChangePassword = false,
                    LinkedGmail = st.Gmail, GmailVerifiedAtUtc = now, CreatedAtUtc = now.AddDays(-st.DaysAgo)
                };
                db.Users.Add(u);
                userMap[st.Code] = u;
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        var instructors = new Dictionary<string, Instructor>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in instructorSpecs)
        {
            var found = await db.Instructors.FirstOrDefaultAsync(i => i.Email.ToLower() == spec.Gmail, cancellationToken);
            if (found is null)
            {
                found = new Instructor
                {
                    UserId = userMap[spec.Code].Id, InstructorCode = spec.Code,
                    FullName = spec.Name, Email = spec.Gmail, Department = spec.Dept
                };
                db.Instructors.Add(found);
            }
            else
            {
                found.InstructorCode = spec.Code; found.FullName = spec.Name;
                found.Department = spec.Dept; found.UserId = userMap[spec.Code].Id;
            }
            instructors[spec.Code] = found;
        }

        var students = new Dictionary<string, Student>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in studentSpecs)
        {
            var found = await db.Students.FirstOrDefaultAsync(s => s.StudentCode == spec.Code, cancellationToken);
            if (found is null)
            {
                found = new Student
                {
                    UserId = userMap[spec.Code].Id, StudentCode = spec.Code,
                    FullName = spec.Name, Email = spec.Gmail, PhoneNumber = spec.Phone,
                    EnrolledOn = todayVn.AddDays(-spec.DaysAgo).ToDateTime(TimeOnly.MinValue),
                    Status = spec.Status
                };
                db.Students.Add(found);
            }
            else
            {
                found.Status = spec.Status;
                found.UserId = userMap[spec.Code].Id;
            }
            students[spec.Code] = found;
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 4. EIGHT STREAMLINED COURSES (4 per faculty; strictly 1 faculty per course!)
        // =========================================================================
        var courseSpecs = new[]
        {
            // Công nghệ phần mềm (4 môn)
            (Code: "SE101",  Name: "Nhập môn Kỹ thuật phần mềm",           Credits: 3, Fac: "Công nghệ phần mềm",         Sem: 1, Desc: "Quy trình phát triển phần mềm, Agile/Scrum và phân tích yêu cầu."),
            (Code: "SE201",  Name: "Kiến trúc và Phát triển phần mềm",     Credits: 3, Fac: "Công nghệ phần mềm",         Sem: 2, Desc: "Clean Architecture, thiết kế phân lớp và xây dựng hệ thống web."),
            (Code: "SE202",  Name: "Kiểm thử và Đảm bảo chất lượng PM",    Credits: 3, Fac: "Công nghệ phần mềm",         Sem: 2, Desc: "Unit test, integration test, tự động hóa kiểm thử và QA."),
            (Code: "SE301",  Name: "Điện toán đám mây và DevOps",          Credits: 3, Fac: "Công nghệ phần mềm",         Sem: 3, Desc: "Container Docker, CI/CD và triển khai hạ tầng đám mây."),
            // Logistics & Chuỗi cung ứng (4 môn)
            (Code: "LOG101", Name: "Nhập môn Logistics và Chuỗi cung ứng", Credits: 3, Fac: "Logistics & Chuỗi cung ứng", Sem: 1, Desc: "Tổng quan chuỗi cung ứng, tối ưu chi phí và mạng lưới phân phối."),
            (Code: "LOG201", Name: "Vận tải đa phương thức và Đội xe",     Credits: 3, Fac: "Logistics & Chuỗi cung ứng", Sem: 2, Desc: "Điều phối vận tải đường bộ, biển, hàng không và lập tuyến tối ưu."),
            (Code: "LOG202", Name: "Quản trị Kho vận thông minh (WMS)",    Credits: 3, Fac: "Logistics & Chuỗi cung ứng", Sem: 2, Desc: "Vận hành kho hiện đại, quản lý tồn kho và tự động hóa kho hàng."),
            (Code: "LOG301", Name: "Xuất nhập khẩu và Thủ tục Hải quan",   Credits: 3, Fac: "Logistics & Chuỗi cung ứng", Sem: 3, Desc: "Incoterms, chứng từ ngoại thương, thanh toán quốc tế và hải quan.")
        };

        var courses = await db.Courses.ToDictionaryAsync(c => c.CourseCode, StringComparer.OrdinalIgnoreCase, cancellationToken);
        foreach (var spec in courseSpecs)
        {
            if (!courses.TryGetValue(spec.Code, out var c))
            {
                c = new Course { CourseCode = spec.Code, Name = spec.Name, Credits = spec.Credits, Description = spec.Desc };
                db.Courses.Add(c);
                courses[spec.Code] = c;
            }
            else
            {
                c.Name = spec.Name; c.Credits = spec.Credits; c.Description = spec.Desc;
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // Link every course strictly to 1 faculty (real data only — no DEMO-* courses)
        db.RemoveRange(await db.Set<ProgramCourse>().ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);

        foreach (var spec in courseSpecs)
        {
            db.Add(new ProgramCourse { StudyProgramId = programs[spec.Fac].Id, CourseId = courses[spec.Code].Id, SemesterNo = spec.Sem });
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 5. SIX UNIVERSITY TERMS: 3 Historical (Closed) + 3 Active Open (HK1, HK2, HK3)
        // =========================================================================
        var termPast1 = new AcademicTerm { Name = "Học kỳ 1 · 2024–2025", Start = new DateOnly(2024, 9, 2),  End = new DateOnly(2025, 1, 15), Closed = true };
        var termPast2 = new AcademicTerm { Name = "Học kỳ 2 · 2024–2025", Start = new DateOnly(2025, 2, 10), End = new DateOnly(2025, 6, 20), Closed = true };
        var termPast3 = new AcademicTerm { Name = "Học kỳ 3 · 2025–2026", Start = new DateOnly(2025, 9, 1),  End = new DateOnly(2026, 6, 25), Closed = true };

        var activeStart = weekStart.AddDays(-28);
        var activeEnd = weekStart.AddDays(84);
        var termCur1 = new AcademicTerm { Name = "Học kỳ 1 · 2026–2027", Start = activeStart, End = activeEnd, Closed = false };
        var termCur2 = new AcademicTerm { Name = "Học kỳ 2 · 2026–2027", Start = activeStart, End = activeEnd, Closed = false };
        var termCur3 = new AcademicTerm { Name = "Học kỳ 3 · 2026–2027", Start = activeStart, End = activeEnd, Closed = false };

        db.AddRange(termPast1, termPast2, termPast3, termCur1, termCur2, termCur3);
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 6. ROOMS
        // =========================================================================
        var roomCodes = new[] { "B201", "C301", "C302", "LAB-IT01", "LAB-IT02", "LAB-LIVE01" };
        var existingRooms = await db.Set<Room>().ToDictionaryAsync(r => r.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var rooms = new Dictionary<string, Room>(StringComparer.OrdinalIgnoreCase);
        foreach (var rc in roomCodes)
        {
            if (existingRooms.TryGetValue(rc, out var found)) rooms[rc] = found;
            else { var r = new Room { Code = rc }; db.Add(r); rooms[rc] = r; }
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 7. SIX ADMINISTRATIVE CLASSES (COHORTS) — 3 per Faculty, HK1 / HK2 / HK3
        //    Every Cohort has 27-29 active students (Min 23, Max 35)!
        // =========================================================================
        var cohortSpecs = new[]
        {
            (Name: "CNPM-K26A", Fac: "Công nghệ phần mềm",         Intake: "K26 · CNPM", Term: termCur1, SemNo: 1),
            (Name: "CNPM-K25A", Fac: "Công nghệ phần mềm",         Intake: "K25 · CNPM", Term: termCur2, SemNo: 2),
            (Name: "CNPM-K24A", Fac: "Công nghệ phần mềm",         Intake: "K24 · CNPM", Term: termCur3, SemNo: 3),
            (Name: "LOG-K26A",  Fac: "Logistics & Chuỗi cung ứng", Intake: "K26 · LOG",  Term: termCur1, SemNo: 1),
            (Name: "LOG-K25A",  Fac: "Logistics & Chuỗi cung ứng", Intake: "K25 · LOG",  Term: termCur2, SemNo: 2),
            (Name: "LOG-K24A",  Fac: "Logistics & Chuỗi cung ứng", Intake: "K24 · LOG",  Term: termCur3, SemNo: 3)
        };

        var intakes = new Dictionary<string, Intake>(StringComparer.OrdinalIgnoreCase);
        foreach (var cs in cohortSpecs)
        {
            if (!intakes.ContainsKey(cs.Intake))
            {
                var intake = new Intake { StudyProgramId = programs[cs.Fac].Id, Name = cs.Intake };
                db.Add(intake);
                intakes[cs.Intake] = intake;
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        var cohorts = new Dictionary<string, Cohort>(StringComparer.OrdinalIgnoreCase);
        foreach (var cs in cohortSpecs)
        {
            var co = new Cohort { Name = cs.Name, ProgramId = programs[cs.Fac].Id, IntakeId = intakes[cs.Intake].Id };
            db.Add(co);
            cohorts[cs.Name] = co;
        }
        await db.SaveChangesAsync(cancellationToken);

        foreach (var cs in cohortSpecs)
        {
            db.Add(new CohortTerm { CohortId = cohorts[cs.Name].Id, TermId = cs.Term.Id, SemesterNo = cs.SemNo });
        }
        foreach (var spec in studentSpecs.Where(s => !string.IsNullOrWhiteSpace(s.CohortName)))
        {
            db.Add(new CohortMembership
            {
                StudentId = students[spec.Code].Id,
                CohortId = cohorts[spec.CohortName!].Id,
                JoinedAt = students[spec.Code].EnrolledOn,
                IsCurrent = true,
                Reason = $"Phân lớp chính quy {spec.CohortName}"
            });
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 8. HISTORICAL SECTIONS & GRADES (Progression, Alumni, Retake & Accelerated)
        // =========================================================================
        var pastSections = new[]
        {
            (Code: "SE101-P24",  Course: "SE101",  Term: termPast1, Gv: "GV02"),
            (Code: "SE201-P25",  Course: "SE201",  Term: termPast2, Gv: "GV01"),
            (Code: "LOG101-P25", Course: "LOG101", Term: termPast2, Gv: "GV05"),
            (Code: "LOG201-P25", Course: "LOG201", Term: termPast2, Gv: "GV06")
        };

        var pastSecMap = new Dictionary<string, ClassSection>();
        var pastAssessMap = new Dictionary<string, (Assessment Mid, Assessment Fin)>();
        foreach (var ps in pastSections)
        {
            var sec = new ClassSection
            {
                SectionCode = ps.Code, CourseId = courses[ps.Course].Id, TermId = ps.Term.Id,
                Capacity = 35, Locked = true, Status = ClassSectionStatus.Completed
            };
            db.Add(sec);
            pastSecMap[ps.Code] = sec;
        }
        await db.SaveChangesAsync(cancellationToken);

        foreach (var ps in pastSections)
        {
            var sec = pastSecMap[ps.Code];
            db.Add(new TeachingAssignment
            {
                ClassSectionId = sec.Id, InstructorId = instructors[ps.Gv].Id,
                StartedAt = ps.Term.Start.ToDateTime(TimeOnly.MinValue),
                EndedAt = ps.Term.End.ToDateTime(TimeOnly.MinValue),
                AssignedByUserId = adminId, Reason = SeedReason, Role = TeachingAssignmentRole.Primary
            });
            var a1 = new Assessment { SectionId = sec.Id, Name = "Giữa kỳ", Weight = 40 };
            var a2 = new Assessment { SectionId = sec.Id, Name = "Cuối kỳ", Weight = 60 };
            db.AddRange(a1, a2);
            pastAssessMap[ps.Code] = (a1, a2);
        }
        await db.SaveChangesAsync(cancellationToken);

        async Task AddPastGradeAsync(string secCode, string stCode, double mid, double fin, string note)
        {
            var sec = pastSecMap[secCode];
            var st = students[stCode];
            var enr = new SectionEnrollment
            {
                ClassSectionId = sec.Id, CourseId = sec.CourseId, TermId = sec.TermId,
                StudentId = st.Id, Status = SectionEnrollmentStatus.Completed,
                Created = now.AddDays(-200), EndedAt = now.AddDays(-120), Notes = note
            };
            db.Add(enr);
            await db.SaveChangesAsync(cancellationToken);
            var (aMid, aFin) = pastAssessMap[secCode];
            db.AddRange(
                new Grade { SectionEnrollmentId = enr.Id, StudentId = st.Id, AssessmentId = aMid.Id, Score = mid, State = "Published", Feedback = "Đã công bố" },
                new Grade { SectionEnrollmentId = enr.Id, StudentId = st.Id, AssessmentId = aFin.Id, Score = fin, State = "Published", Feedback = (mid * 0.4 + fin * 0.6) >= 5.0 ? "Đạt môn" : "Chưa đạt — phải học lại" });
        }

        // SV2401 passed past SE101 & SE201 -> EligibleForPromotion & CanAccelerate!
        await AddPastGradeAsync("SE101-P24", "SV2401", 8.5, 9.0, "Đạt xuất sắc");
        await AddPastGradeAsync("SE201-P25", "SV2401", 8.4, 8.8, "Đạt xuất sắc");
        // 4 Accelerated students (2 CNPM + 2 LOG) with strong prior grades -> studying 2 classes simultaneously (HK2 + HK3, 0 overlap)
        await AddPastGradeAsync("SE101-P24", "SV2503", 8.8, 9.0, "Đạt xuất sắc — đủ điều kiện học vượt");
        await AddPastGradeAsync("SE101-P24", "SV2504", 8.6, 8.8, "Đạt xuất sắc — đủ điều kiện học vượt");
        await AddPastGradeAsync("LOG101-P25", "SV2531", 8.7, 9.0, "Đạt xuất sắc — đủ điều kiện học vượt");
        await AddPastGradeAsync("LOG101-P25", "SV2532", 8.5, 8.8, "Đạt xuất sắc — đủ điều kiện học vượt");
        // Retaking students:
        // SV2402 passed SE101 (exempt!) but FAILED SE201 (3.8) -> HeldBack, retaking SE201-01 in CNPM-K25A!
        await AddPastGradeAsync("SE101-P24", "SV2402", 7.8, 8.0, "Đã đạt — miễn học lại");
        await AddPastGradeAsync("SE201-P25", "SV2402", 4.0, 3.6, "Chưa đạt — học lại cùng CNPM-K25A");
        // SV2406 (CNPM-K24A) passed SE101, failed SE201 -> studying 2 classes simultaneously (CNPM-K24A SE202-02 + CNPM-K25A SE201-01, 0 overlap)!
        await AddPastGradeAsync("SE101-P24", "SV2406", 7.6, 8.0, "Đã đạt — miễn học lại");
        await AddPastGradeAsync("SE201-P25", "SV2406", 4.0, 3.8, "Chưa đạt — học lại SE201 song song 2 kỳ");
        // SV2405 FAILED LOG101 (3.9) -> HeldBack, retaking LOG101-01 in LOG-K26A!
        await AddPastGradeAsync("LOG101-P25", "SV2405", 4.2, 3.7, "Chưa đạt — học lại cùng LOG-K26A");
        // SV2432 (LOG-K24A) passed LOG101, failed LOG201 -> studying 2 classes simultaneously (LOG-K24A LOG202-02 + LOG-K25A LOG201-02, 0 overlap)!
        await AddPastGradeAsync("LOG101-P25", "SV2432", 7.5, 8.1, "Đã đạt — miễn học lại");
        await AddPastGradeAsync("LOG201-P25", "SV2432", 3.8, 4.0, "Chưa đạt — học lại LOG201 song song 2 kỳ");
        // Graduated K23 alumni transcripts
        foreach (var alum in new[] { "SV2301", "SV2302", "SV2303", "SV2304" })
        {
            await AddPastGradeAsync("SE101-P24", alum, 8.4, 8.8, "Đã tốt nghiệp");
            await AddPastGradeAsync("SE201-P25", alum, 8.0, 8.6, "Đã tốt nghiệp");
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 9. TWELVE CLEAN OPEN SECTIONS (6 Cohorts x 2 subjects = 12 sections!)
        //    Capacity = 35, Active = 27-29 SV (>= 23 min!), 0 overlaps!
        // =========================================================================
        var openSectionSpecs = new[]
        {
            // --- HỌC KỲ 1 (4 lớp-môn) ---
            (Code: "SE101-01",  Course: "SE101",  Cohort: "CNPM-K26A", Term: termCur1, Gv: "GV02", Day: 1, From: "08:00", Until: "10:00", Room: "B201",     GradeMode: "none"),
            (Code: "SE201-02",  Course: "SE201",  Cohort: "CNPM-K26A", Term: termCur1, Gv: "GV04", Day: 3, From: "08:00", Until: "10:00", Room: "B201",     GradeMode: "midterm"),
            (Code: "LOG101-01", Course: "LOG101", Cohort: "LOG-K26A",  Term: termCur1, Gv: "GV05", Day: 1, From: "08:00", Until: "10:00", Room: "C301",     GradeMode: "midterm"),
            (Code: "LOG201-01", Course: "LOG201", Cohort: "LOG-K26A",  Term: termCur1, Gv: "GV06", Day: 3, From: "08:00", Until: "10:00", Room: "C301",     GradeMode: "none"),

            // --- HỌC KỲ 2 (4 lớp-môn) ---
            (Code: "SE201-01",  Course: "SE201",  Cohort: "CNPM-K25A", Term: termCur2, Gv: "GV01", Day: 1, From: "13:30", Until: "15:30", Room: "LAB-IT01", GradeMode: "published"),
            (Code: "SE202-01",  Course: "SE202",  Cohort: "CNPM-K25A", Term: termCur2, Gv: "GV03", Day: 3, From: "13:30", Until: "15:30", Room: "LAB-IT01", GradeMode: "midterm"),
            (Code: "LOG201-02", Course: "LOG201", Cohort: "LOG-K25A",  Term: termCur2, Gv: "GV06", Day: 2, From: "08:00", Until: "10:00", Room: "C302",     GradeMode: "published"),
            (Code: "LOG202-01", Course: "LOG202", Cohort: "LOG-K25A",  Term: termCur2, Gv: "GV07", Day: 4, From: "08:00", Until: "10:00", Room: "C302",     GradeMode: "none"),

            // --- HỌC KỲ 3 (4 lớp-môn) ---
            (Code: "SE202-02",  Course: "SE202",  Cohort: "CNPM-K24A", Term: termCur3, Gv: "GV03", Day: 2, From: "13:30", Until: "15:30", Room: "LAB-IT02", GradeMode: "published"),
            (Code: "SE301-01",  Course: "SE301",  Cohort: "CNPM-K24A", Term: termCur3, Gv: "GV04", Day: 4, From: "13:30", Until: "15:30", Room: "LAB-IT02", GradeMode: "none"),
            (Code: "LOG202-02", Course: "LOG202", Cohort: "LOG-K24A",  Term: termCur3, Gv: "GV07", Day: 2, From: "10:15", Until: "12:15", Room: "C301",     GradeMode: "midterm"),
            (Code: "LOG301-01", Course: "LOG301", Cohort: "LOG-K24A",  Term: termCur3, Gv: "GV08", Day: 4, From: "10:15", Until: "12:15", Room: "C301",     GradeMode: "published")
        };

        var curSections = new Dictionary<string, ClassSection>(StringComparer.OrdinalIgnoreCase);
        foreach (var sp in openSectionSpecs)
        {
            var sec = new ClassSection
            {
                SectionCode = sp.Code,
                CourseId = courses[sp.Course].Id,
                TermId = sp.Term.Id,
                CohortId = cohorts[sp.Cohort].Id,
                Capacity = 35,
                Locked = false,
                Status = ClassSectionStatus.Open
            };
            db.Add(sec);
            curSections[sp.Code] = sec;
        }
        await db.SaveChangesAsync(cancellationToken);

        var curSchedules = new Dictionary<string, Schedule>(StringComparer.OrdinalIgnoreCase);
        var curAssessments = new Dictionary<string, (Assessment Mid, Assessment Fin)>(StringComparer.OrdinalIgnoreCase);
        foreach (var sp in openSectionSpecs)
        {
            var sec = curSections[sp.Code];
            var co = cohorts[sp.Cohort];

            db.Add(new CohortTermSection { CohortId = co.Id, CourseId = sec.CourseId, TermId = sec.TermId, ClassSectionId = sec.Id });
            db.Add(new TeachingAssignment
            {
                ClassSectionId = sec.Id,
                InstructorId = instructors[sp.Gv].Id,
                StartedAt = sp.Term.Start.ToDateTime(TimeOnly.MinValue),
                AssignedByUserId = adminId,
                Reason = $"Phân công giảng dạy lớp {sp.Cohort}",
                Role = TeachingAssignmentRole.Primary
            });

            var sch = new Schedule
            {
                SectionId = sec.Id,
                Weekday = sp.Day,
                Start = sp.Term.Start,
                End = sp.Term.End,
                From = TimeOnly.Parse(sp.From, CultureInfo.InvariantCulture),
                Until = TimeOnly.Parse(sp.Until, CultureInfo.InvariantCulture),
                RoomId = rooms[sp.Room].Id,
                Room = sp.Room
            };
            db.Add(sch);
            curSchedules[sp.Code] = sch;

            var aMid = new Assessment { SectionId = sec.Id, Name = "Thực hành & Giữa kỳ", Weight = 40 };
            var aFin = new Assessment { SectionId = sec.Id, Name = "Đồ án / Thi cuối kỳ", Weight = 60 };
            db.AddRange(aMid, aFin);
            curAssessments[sp.Code] = (aMid, aFin);
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 10. ENROLL EACH COHORT'S STUDENTS INTO ITS OWN FACULTY SECTIONS
        //     96%+ study 1 class; ONLY 4 Học vượt + 2 Học lại 2 kỳ study 2 classes (0 schedule conflicts)!
        // =========================================================================
        var enrollmentsBySec = new Dictionary<string, List<SectionEnrollment>>(StringComparer.OrdinalIgnoreCase);
        foreach (var sp in openSectionSpecs)
        {
            var sec = curSections[sp.Code];
            var list = new List<SectionEnrollment>();
            var cohortStudentCodes = studentSpecs
                .Where(s => string.Equals(s.CohortName, sp.Cohort, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Code)
                .ToList();

            foreach (var stCode in cohortStudentCodes)
            {
                if (stCode == "SV2402" && sp.Code != "SE201-01") continue;
                if (stCode == "SV2405" && sp.Code != "LOG101-01") continue;
                // SV2406 (CNPM-K24A) owes Sem 2 SE201 -> cannot take Sem 3 SE301-01 yet (takes SE202-02 + retakes SE201-01 in CNPM-K25A)
                if (stCode == "SV2406" && sp.Code == "SE301-01") continue;
                // SV2432 (LOG-K24A) owes Sem 2 LOG201 -> cannot take Sem 3 LOG301-01 yet (takes LOG202-02 + retakes LOG201-02 in LOG-K25A)
                if (stCode == "SV2432" && sp.Code == "LOG301-01") continue;

                var note = stCode == "SV2402" ? "Học lại môn SE201 cùng lớp CNPM-K25A"
                    : stCode == "SV2405" ? "Học lại môn LOG101 cùng lớp LOG-K26A"
                    : $"Lớp chính quy {sp.Cohort}";

                var enr = new SectionEnrollment
                {
                    ClassSectionId = sec.Id,
                    CourseId = sec.CourseId,
                    TermId = sec.TermId,
                    StudentId = students[stCode].Id,
                    Status = SectionEnrollmentStatus.Active,
                    Created = now.AddDays(-20),
                    Notes = note
                };
                db.Add(enr);
                list.Add(enr);
            }
            enrollmentsBySec[sp.Code] = list;
        }

        // Cross-term 2-class enrollments (strictly non-overlapping schedules!):
        var crossClassEnrollments = new[]
        {
            // 4 Học vượt (HK2 + HK3 simultaneously, 0 overlap)
            (SecCode: "SE301-01",  StCode: "SV2503", Note: "Học vượt môn SE301 cùng lớp CNPM-K24A (học 2 kỳ không trùng lịch)"),
            (SecCode: "SE301-01",  StCode: "SV2504", Note: "Học vượt môn SE301 cùng lớp CNPM-K24A (học 2 kỳ không trùng lịch)"),
            (SecCode: "LOG301-01", StCode: "SV2531", Note: "Học vượt môn LOG301 cùng lớp LOG-K24A (học 2 kỳ không trùng lịch)"),
            (SecCode: "LOG301-01", StCode: "SV2532", Note: "Học vượt môn LOG301 cùng lớp LOG-K24A (học 2 kỳ không trùng lịch)"),
            // 2 Học lại 2 kỳ song song (HK3 + HK2 simultaneously, 0 overlap)
            (SecCode: "SE201-01",  StCode: "SV2406", Note: "Học lại môn SE201 cùng lớp CNPM-K25A (học 2 kỳ không trùng lịch)"),
            (SecCode: "LOG201-02", StCode: "SV2432", Note: "Học lại môn LOG201 cùng lớp LOG-K25A (học 2 kỳ không trùng lịch)")
        };
        foreach (var ce in crossClassEnrollments)
        {
            var sec = curSections[ce.SecCode];
            var enr = new SectionEnrollment
            {
                ClassSectionId = sec.Id,
                CourseId = sec.CourseId,
                TermId = sec.TermId,
                StudentId = students[ce.StCode].Id,
                Status = SectionEnrollmentStatus.Active,
                Created = now.AddDays(-19),
                Notes = ce.Note
            };
            db.Add(enr);
            enrollmentsBySec[ce.SecCode].Add(enr);
        }
        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 11. WEEKLY SESSIONS + REAL SCENARIOS (Substitute, Reschedule, Holiday, Emergency)
        // =========================================================================
        var sessionsBySec = new Dictionary<string, List<ClassSession>>(StringComparer.OrdinalIgnoreCase);
        foreach (var sp in openSectionSpecs)
        {
            var sec = curSections[sp.Code];
            var sch = curSchedules[sp.Code];
            var list = new List<ClassSession>();
            for (var wk = -2; wk <= 2; wk++)
            {
                var day = weekStart.AddDays(wk * 7 + (sp.Day - 1));
                var sess = new ClassSession
                {
                    SectionId = sec.Id,
                    ScheduleId = sch.Id,
                    Day = day,
                    From = sch.From,
                    Until = sch.Until,
                    RoomId = sch.RoomId,
                    Room = sch.Room,
                    Status = ClassSessionStatus.Scheduled,
                    ChangeType = ClassSessionChangeType.Normal
                };
                db.Add(sess);
                list.Add(sess);
            }
            sessionsBySec[sp.Code] = list;
        }

        // Dedicated LIVE today session for SE201-01 (GV01 live timed-attendance demo — 0 overlaps 24/7!)
        var liveStartHour = Math.Clamp(vnNow.Hour, 0, 22);
        var liveFrom = new TimeOnly(liveStartHour, 0);
        var liveUntil = liveStartHour >= 22 ? new TimeOnly(23, 59) : new TimeOnly(liveStartHour + 2, 0);
        foreach (var ov in sessionsBySec["SE201-01"]
            .Concat(sessionsBySec["SE202-01"])
            .Concat(sessionsBySec["SE202-02"])
            .Concat(sessionsBySec["SE301-01"])
            .Where(s => s.Day == todayVn && s.From < liveUntil && liveFrom < s.Until))
        {
            ov.Status = ClassSessionStatus.Cancelled;
            ov.ChangeType = ClassSessionChangeType.Rescheduled;
            ov.ChangeReason = "Chuyển sang buổi học trực tiếp hôm nay tại phòng LAB-LIVE01";
        }
        var se201Live = new ClassSession
        {
            SectionId = curSections["SE201-01"].Id,
            ScheduleId = curSchedules["SE201-01"].Id,
            Day = todayVn,
            From = liveFrom,
            Until = liveUntil,
            RoomId = rooms["LAB-LIVE01"].Id,
            Room = "LAB-LIVE01",
            Status = ClassSessionStatus.Scheduled,
            ChangeType = ClassSessionChangeType.Normal
        };
        db.Add(se201Live);
        sessionsBySec["SE201-01"].Add(se201Live);

        // Real-world scenarios: Substitute, Rescheduled, Holiday, Emergency
        var se202Future = sessionsBySec["SE202-01"].Last();
        se202Future.ChangeType = ClassSessionChangeType.Substitute;
        se202Future.SubstituteInstructorId = instructors["GV04"].Id;
        se202Future.ChangeReason = "ThS. Phạm Minh Đức đi công tác — TS. Võ Quốc Việt dạy thay";

        var log201Future = sessionsBySec["LOG201-02"].Last();
        log201Future.ChangeType = ClassSessionChangeType.Rescheduled;
        log201Future.Day = log201Future.Day.AddDays(3); // Friday 08:00-10:00 C302 (free!)
        log201Future.ChangeReason = "Giảng viên bận khảo sát cảng — dời sang Thứ 6 cùng khung giờ";

        var log301Future = sessionsBySec["LOG301-01"].Last();
        log301Future.Status = ClassSessionStatus.Cancelled;
        log301Future.ChangeType = ClassSessionChangeType.Holiday;
        log301Future.ChangeReason = "Nghỉ lễ theo lịch nhà trường";

        var se301Future = sessionsBySec["SE301-01"].Last();
        se301Future.Status = ClassSessionStatus.Cancelled;
        se301Future.ChangeType = ClassSessionChangeType.Emergency;
        se301Future.ChangeReason = "Bảo trì điện khẩn cấp tòa B — chuyển lịch học bù";

        await db.SaveChangesAsync(cancellationToken);

        // =========================================================================
        // 12. REALISTIC ATTENDANCE, MIXED GRADING, EXAMS, REQUESTS & AUDIT LOGS
        // =========================================================================
        foreach (var sp in openSectionSpecs.Where(x => x.GradeMode != "none"))
        {
            var enrs = enrollmentsBySec[sp.Code];
            var pastSess = sessionsBySec[sp.Code].Where(s => s.Day < todayVn && s.Status == ClassSessionStatus.Scheduled).ToList();
            var (aMid, aFin) = curAssessments[sp.Code];

            for (var i = 0; i < enrs.Count; i++)
            {
                var enr = enrs[i];
                foreach (var sess in pastSess)
                {
                    var st = (i + sess.Day.DayNumber) % 9 == 0 ? "Late" : (i + sess.Day.DayNumber) % 13 == 0 ? "Excused" : "Present";
                    db.Add(new SessionMark
                    {
                        SessionId = sess.Id,
                        StudentId = enr.StudentId,
                        SectionEnrollmentId = enr.Id,
                        Status = st,
                        Note = st == "Late" ? "Đi muộn 5 phút" : st == "Excused" ? "Có đơn xin phép" : "",
                        ActorId = userMap[sp.Gv].Id,
                        Updated = now.AddDays(-3)
                    });
                }

                var midScore = Math.Round(7.0 + (i % 6) * 0.45, 1);
                var finScore = Math.Round(7.2 + ((i + 2) % 6) * 0.45, 1);
                var isActiveRetaker =
                    (enr.StudentId == students["SV2402"].Id && sp.Code == "SE201-01")
                    || (enr.StudentId == students["SV2405"].Id && sp.Code == "LOG101-01")
                    || (enr.StudentId == students["SV2406"].Id && sp.Code == "SE201-01")
                    || (enr.StudentId == students["SV2432"].Id && sp.Code == "LOG201-02");
                if (sp.GradeMode == "published" && !isActiveRetaker)
                {
                    db.AddRange(
                        new Grade { SectionEnrollmentId = enr.Id, StudentId = enr.StudentId, AssessmentId = aMid.Id, Score = midScore, State = "Published", Feedback = "Giảng viên chấm bài thực hành đầy đủ." },
                        new Grade { SectionEnrollmentId = enr.Id, StudentId = enr.StudentId, AssessmentId = aFin.Id, Score = finScore, State = "Published", Feedback = "Giảng viên chấm & công bố kết quả." });
                }
                else if (sp.GradeMode == "midterm" || isActiveRetaker)
                {
                    db.Add(new Grade { SectionEnrollmentId = enr.Id, StudentId = enr.StudentId, AssessmentId = aMid.Id, Score = midScore, State = "Published", Feedback = "Đã công bố điểm giữa kỳ (chờ thi cuối kỳ)." });
                }
            }
        }

        // Exams
        var examDate = activeEnd.AddDays(-7);
        var examSpecs = new[]
        {
            ("SE101-01",  "B201",     "08:00", "10:00", "Thi cuối kỳ Nhập môn KTPM"),
            ("SE201-01",  "LAB-IT01", "13:30", "15:30", "Bảo vệ Kiến trúc phần mềm"),
            ("SE202-02",  "LAB-IT02", "08:00", "10:00", "Thi thực hành Kiểm thử & QA"),
            ("LOG101-01", "C301",     "13:30", "15:30", "Thi cuối kỳ Nhập môn Logistics"),
            ("LOG201-02", "C302",     "08:00", "10:00", "Thi Vận tải đa phương thức"),
            ("LOG301-01", "C301",     "10:15", "12:15", "Thi Xuất nhập khẩu & Hải quan")
        };
        foreach (var (code, rm, f, u, note) in examSpecs)
        {
            var sec = curSections[code];
            db.Add(new Exam
            {
                SectionId = sec.Id,
                Starts = examDate.ToDateTime(TimeOnly.Parse(f, CultureInfo.InvariantCulture)),
                Ends = examDate.ToDateTime(TimeOnly.Parse(u, CultureInfo.InvariantCulture)),
                Room = rm,
                Note = note
            });
        }

        // Requests (Teacher-owned + Admin-owned)
        var se201Past = sessionsBySec["SE201-01"].First(s => s.Day < todayVn);
        db.AddRange(
            new AcademicRequest
            {
                SectionId = curSections["SE201-01"].Id, UserId = userMap["SV2501"].Id, StudentId = students["SV2501"].Id,
                SessionId = se201Past.Id, Kind = "Attendance",
                Reason = "Buổi trước em đến trễ 5 phút do mưa lớn, nhờ thầy Hoàng Đức Mạnh xác nhận lại chuyên cần giúp em.",
                State = "Pending", Reply = ""
            },
            new AcademicRequest
            {
                SectionId = curSections["SE201-01"].Id, UserId = userMap["SV2502"].Id, StudentId = students["SV2502"].Id,
                Kind = "Other",
                Reason = "[Xin giấy xác nhận sinh viên] Em cần xác nhận đang theo học lớp CNPM-K25A để nộp hồ sơ thực tập.",
                State = "Pending", Reply = ""
            },
            new AcademicRequest
            {
                SectionId = curSections["LOG101-01"].Id, UserId = userMap["SV2631"].Id, StudentId = students["SV2631"].Id,
                Kind = "Grade",
                Reason = "Em muốn rà soát lại điểm bài thực hành chuỗi cung ứng giữa kỳ ạ.",
                State = "Pending", Reply = ""
            },
            new AcademicRequest
            {
                SectionId = curSections["LOG201-02"].Id, UserId = userMap["SV2531"].Id, StudentId = students["SV2531"].Id,
                Kind = "Feedback",
                Reason = "Bài giảng về điều phối đội xe rất thực tế, lớp LOG-K25A mong thầy chia sẻ thêm bộ case study.",
                State = "Pending", Reply = ""
            },
            new AcademicRequest
            {
                SectionId = curSections["SE301-01"].Id, UserId = userMap["SV2401"].Id, StudentId = students["SV2401"].Id,
                Kind = "Accelerated",
                Reason = "Em đã đạt tất cả môn các kỳ trước, xin đăng ký học vượt trong học kỳ hiện tại.",
                State = "Pending", Reply = ""
            });

        // Rich AcademicChange history (48 entries)
        foreach (var sp in openSectionSpecs)
        {
            var sec = curSections[sp.Code];
            db.AddRange(
                new AcademicChange
                {
                    SectionId = sec.Id, ActorId = adminId, Action = "section",
                    Detail = $"Mở lớp-môn {sp.Code} cho lớp chính quy {sp.Cohort} ({sp.Term.Name} · GV: {instructors[sp.Gv].FullName})",
                    Created = now.AddDays(-24)
                },
                new AcademicChange
                {
                    SectionId = sec.Id, ActorId = adminId, Action = "schedule",
                    Detail = $"Xếp lịch 24h: Thứ {sp.Day + 1} {sp.From}–{sp.Until} phòng {sp.Room}",
                    Created = now.AddDays(-22)
                },
                new AcademicChange
                {
                    SectionId = sec.Id, ActorId = userMap[sp.Gv].Id, Action = "assessment",
                    Detail = $"Thiết lập cấu trúc điểm {sp.Code}: Giữa kỳ 40% + Cuối kỳ 60%",
                    Created = now.AddDays(-18)
                },
                new AcademicChange
                {
                    SectionId = sec.Id, ActorId = adminId, Action = "enroll",
                    Detail = $"Hoàn tất xếp sĩ số lớp {sp.Cohort} ({enrollmentsBySec[sp.Code].Count}/35 SV · đạt chuẩn 23–35 SV/lớp)",
                    Created = now.AddDays(-16)
                });
        }

        db.Add(new PortalSetting { Key = Marker, Value = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) });
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Đã khởi tạo dữ liệu đào tạo thực tế v8: {Faculties} ngành, {Cohorts} lớp chính quy (27–30 SV/lớp · không có lớp mẫu nhỏ), {Sections} lớp-môn, {Students} sinh viên.",
            programs.Count, cohorts.Count, curSections.Count, students.Count);
    }

    private static async Task CleanupPreviousSeedVersionsAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var oldMarkers = new[]
        {
            "DevelopmentDemoData.v1",
            "CampusRichSeedData.v1",
            "CampusHierarchySeedData.v2",
            "CampusV3UniversitySeed.v3",
            "CampusV3UniversitySeed.v4",
            "CampusV3UniversitySeed.v5",
            "CampusV3UniversitySeed.v6",
            "CampusV3UniversitySeed.v7",
            "CampusStudentStatuses.v1"
        };
        var hasOldSeed = await db.Set<PortalSetting>().AnyAsync(x => Enumerable.Contains(oldMarkers, x.Key), cancellationToken)
            || await db.Set<ClassSection>().AnyAsync(s => s.SectionCode.StartsWith("DEMO-"), cancellationToken)
            || await db.Users.AnyAsync(u => u.Email.ToLower().EndsWith("@demo.campus.test"), cancellationToken);
        if (!hasOldSeed)
        {
            return;
        }

        // Remove ALL previous seeded sections AND all fake DEMO-* / underfilled test sections (preserve legacy LEG* fixtures if any)
        var oldSectionIds = await db.Set<ClassSection>().AsNoTracking()
            .Where(s => !s.SectionCode.StartsWith("LEG"))
            .Select(s => s.Id)
            .ToArrayAsync(cancellationToken);

        db.RemoveRange(await db.Set<CohortTermSection>().Where(x => Enumerable.Contains(oldSectionIds, x.ClassSectionId)).ToListAsync(cancellationToken));

        if (oldSectionIds.Length > 0)
        {
            var oldEnrollIds = await db.Set<SectionEnrollment>().AsNoTracking()
                .Where(e => Enumerable.Contains(oldSectionIds, e.ClassSectionId))
                .Select(e => e.Id)
                .ToArrayAsync(cancellationToken);

            db.RemoveRange(await db.Set<SessionMark>().Where(m => Enumerable.Contains(oldEnrollIds, m.SectionEnrollmentId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<Grade>().Where(g => Enumerable.Contains(oldEnrollIds, g.SectionEnrollmentId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<AcademicRequest>().Where(r => Enumerable.Contains(oldSectionIds, r.SectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<AcademicChange>().Where(c => Enumerable.Contains(oldSectionIds, c.SectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<Exam>().Where(e => Enumerable.Contains(oldSectionIds, e.SectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<ClassSession>().Where(s => Enumerable.Contains(oldSectionIds, s.SectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<Schedule>().Where(s => Enumerable.Contains(oldSectionIds, s.SectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<Assessment>().Where(a => Enumerable.Contains(oldSectionIds, a.SectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<TeachingAssignment>().Where(a => Enumerable.Contains(oldSectionIds, a.ClassSectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<SectionEnrollment>().Where(e => Enumerable.Contains(oldSectionIds, e.ClassSectionId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<ClassSection>().Where(s => Enumerable.Contains(oldSectionIds, s.Id)).ToListAsync(cancellationToken));
        }
        await db.SaveChangesAsync(cancellationToken);

        var remainingCohortIds = await db.Set<ClassSection>().AsNoTracking()
            .Where(s => s.CohortId != null)
            .Select(s => s.CohortId!.Value)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        db.RemoveRange(await db.Set<CohortTerm>().Where(x => !Enumerable.Contains(remainingCohortIds, x.CohortId)).ToListAsync(cancellationToken));
        db.RemoveRange(await db.Set<CohortMembership>().Where(x => !Enumerable.Contains(remainingCohortIds, x.CohortId)).ToListAsync(cancellationToken));
        db.RemoveRange(await db.Set<Cohort>().Where(x => !Enumerable.Contains(remainingCohortIds, x.Id)).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);

        var remainingCohortIntakeIds = await db.Set<Cohort>().AsNoTracking()
            .Where(c => c.IntakeId != null).Select(c => c.IntakeId!.Value).Distinct().ToArrayAsync(cancellationToken);
        db.RemoveRange(await db.Set<Intake>().Where(i => !Enumerable.Contains(remainingCohortIntakeIds, i.Id)).ToListAsync(cancellationToken));

        var remainingTermIds = await db.Set<ClassSection>().AsNoTracking().Select(s => s.TermId).Distinct().ToArrayAsync(cancellationToken);
        db.RemoveRange(await db.Set<AcademicTerm>().Where(t => !Enumerable.Contains(remainingTermIds, t.Id)).ToListAsync(cancellationToken));
        db.RemoveRange(await db.Set<Room>().Where(r => r.Code.StartsWith("DEMO-")).ToListAsync(cancellationToken));
        db.RemoveRange(await db.Set<ProgramCourse>().ToListAsync(cancellationToken));
        db.RemoveRange(await db.Courses.Where(c => !c.CourseCode.StartsWith("LEG")).ToListAsync(cancellationToken));

        var legacyCampusUserIds = await db.Users.AsNoTracking()
            .Where(u => u.Email.ToLower().EndsWith("@campus.edu.vn") || u.Email.ToLower().EndsWith("@demo.campus.test"))
            .Select(u => u.Id).ToListAsync(cancellationToken);
        var seededStudentUserIds = await db.Students.AsNoTracking()
            .Where(s => (s.StudentCode.StartsWith("SV2") || s.StudentCode.StartsWith("DEMO-")) && s.UserId != null)
            .Select(s => s.UserId!.Value).ToListAsync(cancellationToken);
        var seededInstructorUserIds = await db.Instructors.AsNoTracking()
            .Where(i => i.InstructorCode != null && (i.InstructorCode.StartsWith("GV") || i.InstructorCode.StartsWith("DEMO-")) && i.UserId != null)
            .Select(i => i.UserId!.Value).ToListAsync(cancellationToken);

        var oldSeedUserIds = legacyCampusUserIds
            .Concat(seededStudentUserIds)
            .Concat(seededInstructorUserIds)
            .Distinct()
            .ToArray();

        if (oldSeedUserIds.Length > 0)
        {
            var oldStudentIds = await db.Students.AsNoTracking()
                .Where(s => s.UserId != null && Enumerable.Contains(oldSeedUserIds, s.UserId.Value))
                .Select(s => s.Id).ToArrayAsync(cancellationToken);
            var oldInstructorIds = await db.Instructors.AsNoTracking()
                .Where(i => i.UserId != null && Enumerable.Contains(oldSeedUserIds, i.UserId.Value))
                .Select(i => i.Id).ToArrayAsync(cancellationToken);

            db.RemoveRange(await db.Set<AcademicRequest>()
                .Where(r => Enumerable.Contains(oldSeedUserIds, r.UserId)
                    || (r.StudentId != null && Enumerable.Contains(oldStudentIds, r.StudentId.Value)))
                .ToListAsync(cancellationToken));
            if (oldStudentIds.Length > 0)
            {
                db.RemoveRange(await db.Set<SessionMark>().Where(m => Enumerable.Contains(oldStudentIds, m.StudentId)).ToListAsync(cancellationToken));
                db.RemoveRange(await db.Set<Grade>().Where(g => Enumerable.Contains(oldStudentIds, g.StudentId)).ToListAsync(cancellationToken));
                db.RemoveRange(await db.Set<SectionEnrollment>().Where(e => Enumerable.Contains(oldStudentIds, e.StudentId)).ToListAsync(cancellationToken));
            }
            if (oldInstructorIds.Length > 0)
            {
                var subSessions = await db.Set<ClassSession>().Where(s => s.SubstituteInstructorId != null && Enumerable.Contains(oldInstructorIds, s.SubstituteInstructorId.Value)).ToListAsync(cancellationToken);
                foreach (var ss in subSessions) ss.SubstituteInstructorId = null;
                db.RemoveRange(await db.Set<TeachingAssignment>().Where(a => Enumerable.Contains(oldInstructorIds, a.InstructorId)).ToListAsync(cancellationToken));
            }
            var oldMarksByActor = await db.Set<SessionMark>().Where(m => m.ActorId != null && Enumerable.Contains(oldSeedUserIds, m.ActorId.Value)).ToListAsync(cancellationToken);
            foreach (var m in oldMarksByActor) m.ActorId = null;
            db.RemoveRange(await db.Set<AcademicChange>().Where(c => Enumerable.Contains(oldSeedUserIds, c.ActorId)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Set<AuditLog>().Where(a => a.ActorUserId != null && Enumerable.Contains(oldSeedUserIds, a.ActorUserId.Value)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.EmailVerificationCodes.Where(c => Enumerable.Contains(oldSeedUserIds, c.UserId)).ToListAsync(cancellationToken));
            var oldDeliveries = await db.EmailDeliveryLogs.Where(d => d.UserId != null && Enumerable.Contains(oldSeedUserIds, d.UserId.Value)).ToListAsync(cancellationToken);
            foreach (var d in oldDeliveries) d.UserId = null;

            db.RemoveRange(await db.Students.Where(s => s.UserId != null && Enumerable.Contains(oldSeedUserIds, s.UserId.Value)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Instructors.Where(i => i.UserId != null && Enumerable.Contains(oldSeedUserIds, i.UserId.Value)).ToListAsync(cancellationToken));
            db.RemoveRange(await db.Users.Where(u => Enumerable.Contains(oldSeedUserIds, u.Id)).ToListAsync(cancellationToken));
        }

        await db.SaveChangesAsync(cancellationToken);

        var referencedProgIds = await db.Set<Intake>().Select(i => i.StudyProgramId)
            .Union(db.Set<Cohort>().Where(c => c.ProgramId != null).Select(c => c.ProgramId!.Value))
            .ToArrayAsync(cancellationToken);
        db.RemoveRange(await db.Set<StudyProgram>().Where(p => !Enumerable.Contains(referencedProgIds, p.Id)).ToListAsync(cancellationToken));

        db.RemoveRange(await db.Set<PortalSetting>().Where(x => Enumerable.Contains(oldMarkers, x.Key)).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
    }
}
