using System.Globalization;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Infrastructure.Persistence;

internal static class CampusHierarchySeedData
{
    private const string Marker = "CampusHierarchySeedData.v2";
    private const string DefaultPassword = "CampusDemo@123";
    private const string SeedReason = "Dữ liệu cơ cấu khoa, ngành, môn học và lớp mở rộng";
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    public static async Task SeedAsync(ApplicationDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        if (await db.Set<PortalSetting>().AnyAsync(x => x.Key == Marker, cancellationToken))
        {
            return;
        }

        // 1. Seed 7 faculties / majors (StudyProgram) matching Instructor.Department names 1-to-1
        var programNames = new[]
        {
            "Công nghệ thông tin",
            "Công nghệ phần mềm",
            "Hệ thống thông tin",
            "Trí tuệ nhân tạo & Dữ liệu",
            "An toàn thông tin",
            "Quản trị kinh doanh",
            "Ngoại ngữ chuyên ngành"
        };

        var existingPrograms = await db.Set<StudyProgram>()
            .Where(p => Enumerable.Contains(programNames, p.Name))
            .ToDictionaryAsync(p => p.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var programs = new Dictionary<string, StudyProgram>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in programNames)
        {
            if (existingPrograms.TryGetValue(name, out var found))
            {
                programs[name] = found;
            }
            else
            {
                var created = new StudyProgram { Name = name };
                db.Add(created);
                programs[name] = created;
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // 2. Seed 7 additional instructors across all faculties
        var newInstructorSpecs = new[]
        {
            (Code: "GV-CNTT03", Email: "trung.nguyen@campus.edu.vn", Gmail: "nguyenthanhtrung.gv@gmail.com", Verified: true,  Name: "ThS. Nguyễn Thành Trung", Dept: "Công nghệ thông tin"),
            (Code: "GV-PM02",   Email: "mylinh.dinh@campus.edu.vn",  Gmail: "dinhthimylinh.gv@gmail.com",    Verified: true,  Name: "ThS. Đinh Thị Mỹ Linh",   Dept: "Công nghệ phần mềm"),
            (Code: "GV-HTTT02", Email: "hieu.le@campus.edu.vn",      Gmail: "leminhhieu.httt@gmail.com",     Verified: true,  Name: "TS. Lê Minh Hiếu",        Dept: "Hệ thống thông tin"),
            (Code: "GV-AI02",   Email: "haiyen.tran@campus.edu.vn",  Gmail: "tranhaiyen.ai@gmail.com",       Verified: true,  Name: "ThS. Trần Hải Yến",       Dept: "Trí tuệ nhân tạo & Dữ liệu"),
            (Code: "GV-SEC02",  Email: "hung.pham@campus.edu.vn",    Gmail: "phamquochung.sec@gmail.com",    Verified: false, Name: "TS. Phạm Quốc Hưng",      Dept: "An toàn thông tin"),
            (Code: "GV-KT02",   Email: "maihuong.do@campus.edu.vn",  Gmail: "dothimaihuong.kt@gmail.com",    Verified: true,  Name: "ThS. Đỗ Thị Mai Hương",   Dept: "Quản trị kinh doanh"),
            (Code: "GV-NN02",   Email: "phuonganh.vu@campus.edu.vn", Gmail: "vuphuonganh.eng@gmail.com",     Verified: true,  Name: "ThS. Vũ Phương Anh",      Dept: "Ngoại ngữ chuyên ngành")
        };

        // 3. Seed 10 additional students (SV2615..SV2624)
        var newStudentSpecs = new[]
        {
            (Code: "SV2615", Email: "khoi.tm2615@campus.edu.vn",   Gmail: "trinhminhkhoi2615@gmail.com", Verified: true,  Name: "Trịnh Minh Khôi",  Phone: "0912345615"),
            (Code: "SV2616", Email: "nguyen.mt2616@campus.edu.vn", Gmail: "maithaonguyen2616@gmail.com", Verified: true,  Name: "Mai Thảo Nguyên",  Phone: "0912345616"),
            (Code: "SV2617", Email: "vinh.tq2617@campus.edu.vn",   Gmail: "taquangvinh2617@gmail.com",   Verified: true,  Name: "Tạ Quang Vinh",    Phone: "0987654317"),
            (Code: "SV2618", Email: "linh.hp2618@campus.edu.vn",   Gmail: "haphuonglinh2618@gmail.com",  Verified: true,  Name: "Hà Phương Linh",   Phone: "0987654318"),
            (Code: "SV2619", Email: "thinh.cd2619@campus.edu.vn",  Gmail: "caoducthinh2619@gmail.com",   Verified: false, Name: "Cao Đức Thịnh",    Phone: "0934567819"),
            (Code: "SV2620", Email: "anh.dn2620@campus.edu.vn",    Gmail: "doanngocanh2620@gmail.com",   Verified: true,  Name: "Đoàn Ngọc Ánh",    Phone: "0934567820"),
            (Code: "SV2621", Email: "khanh.lg2621@campus.edu.vn",  Gmail: "lamgiakhanh2621@gmail.com",   Verified: true,  Name: "Lâm Gia Khánh",    Phone: "0978123421"),
            (Code: "SV2622", Email: "truc.ht2622@campus.edu.vn",   Gmail: "hothanhtruc2622@gmail.com",   Verified: true,  Name: "Hồ Thanh Trúc",    Phone: "0978123422"),
            (Code: "SV2623", Email: "bach.kx2623@campus.edu.vn",   Gmail: "kieuxuanbach2623@gmail.com",  Verified: false, Name: "Kiều Xuân Bách",   Phone: "0965432123"),
            (Code: "SV2624", Email: "ngoc.cb2624@campus.edu.vn",   Gmail: "chubaongoc2624@gmail.com",    Verified: true,  Name: "Chu Bảo Ngọc",     Phone: "0965432124")
        };

        // 4. Seed 11 additional courses across faculties
        var newCourseSpecs = new[]
        {
            (Code: "IT204",  Name: "Lập trình hướng đối tượng",                    Credits: 3, Program: "Công nghệ thông tin",       Sem: 2, Desc: "Đóng gói, kế thừa, đa hình, mẫu thiết kế OOP và thực hành C#/Java."),
            (Code: "IT305",  Name: "Điện toán đám mây và DevOps",                  Credits: 3, Program: "Công nghệ thông tin",       Sem: 4, Desc: "Container Docker, CI/CD, triển khai hạ tầng đám mây và giám sát."),
            (Code: "SE202",  Name: "Kiểm thử và Đảm bảo chất lượng phần mềm",     Credits: 3, Program: "Công nghệ phần mềm",        Sem: 4, Desc: "Kiểm thử đơn vị, tích hợp, tự động hóa UI và quản lý lỗi."),
            (Code: "SE305",  Name: "Lập trình di động đa nền tảng",                Credits: 3, Program: "Công nghệ phần mềm",        Sem: 5, Desc: "Xây dựng ứng dụng di động kết nối REST API và tối ưu hiệu năng."),
            (Code: "IS204",  Name: "Phân tích và Thiết kế hệ thống thông tin",     Credits: 3, Program: "Hệ thống thông tin",        Sem: 3, Desc: "UML, đặc tả yêu cầu nghiệp vụ, thiết kế luồng dữ liệu và giao diện."),
            (Code: "IS301",  Name: "Kho dữ liệu và Trí tuệ doanh nghiệp",          Credits: 3, Program: "Hệ thống thông tin",        Sem: 5, Desc: "Mô hình Star Schema, ETL và báo cáo phân tích quản trị BI."),
            (Code: "AI302",  Name: "Học máy ứng dụng",                             Credits: 3, Program: "Trí tuệ nhân tạo & Dữ liệu", Sem: 5, Desc: "Hồi quy, phân loại, cây quyết định, mạng nơ-ron và đánh giá mô hình."),
            (Code: "DS201",  Name: "Xác suất thống kê cho Khoa học dữ liệu",       Credits: 3, Program: "Trí tuệ nhân tạo & Dữ liệu", Sem: 2, Desc: "Phân phối xác suất, kiểm định giả thuyết và trực quan hóa dữ liệu."),
            (Code: "SEC303", Name: "Mật mã học ứng dụng",                          Credits: 3, Program: "An toàn thông tin",         Sem: 5, Desc: "Mã hóa đối xứng/bất đối xứng, chữ ký số, PKI và giao thức TLS."),
            (Code: "BUS206", Name: "Thương mại điện tử và Marketing số",           Credits: 3, Program: "Quản trị kinh doanh",       Sem: 4, Desc: "Vận hành sàn TMĐT, phân tích hành vi khách hàng và tối ưu chuyển đổi."),
            (Code: "ENG202", Name: "Giao tiếp và Thuyết trình chuyên môn",         Credits: 2, Program: "Ngoại ngữ chuyên ngành",    Sem: 2, Desc: "Kỹ năng trình bày giải pháp kỹ thuật, phản biện và viết email quốc tế.")
        };

        var now = DateTime.UtcNow;
        var weekStart = AcademicCalendar.StartOfWeek(AcademicCalendar.Today);
        var termStart = weekStart.AddDays(-14);
        var termEnd = weekStart.AddDays(48);
        var enrollmentTime = new DateTimeOffset(termStart.ToDateTime(TimeOnly.MinValue), VietnamUtcOffset).UtcDateTime;

        var adminId = await db.Users
            .Where(u => u.Role == UserRoles.Admin && u.IsActive)
            .OrderBy(u => u.Id)
            .Select(u => (int?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);

        // Add new instructor accounts + profiles if not already present
        var existingUserEmails = (await db.Users.AsNoTracking().Select(u => u.Email).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingUserGmails = (await db.Users.AsNoTracking().Where(u => u.LinkedGmail != null).Select(u => u.LinkedGmail!).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var addedUsers = new List<(string Kind, string Code, string Dept, string Phone, UserAccount User)>();
        foreach (var spec in newInstructorSpecs)
        {
            if (existingUserEmails.Contains(spec.Email) || existingUserGmails.Contains(spec.Gmail))
                continue;
            var user = DatabaseInitializer.NewUser(spec.Email, spec.Name, DefaultPassword, UserRoles.Instructor);
            user.LinkedGmail = spec.Gmail;
            user.GmailVerifiedAtUtc = spec.Verified ? now.AddDays(-5) : null;
            db.Users.Add(user);
            addedUsers.Add(("I", spec.Code, spec.Dept, "", user));
            existingUserEmails.Add(spec.Email);
            existingUserGmails.Add(spec.Gmail);
        }

        foreach (var spec in newStudentSpecs)
        {
            if (existingUserEmails.Contains(spec.Email) || existingUserGmails.Contains(spec.Gmail))
                continue;
            var user = DatabaseInitializer.NewUser(spec.Email, spec.Name, DefaultPassword, UserRoles.Student);
            user.LinkedGmail = spec.Gmail;
            user.GmailVerifiedAtUtc = spec.Verified ? now.AddDays(-4) : null;
            db.Users.Add(user);
            addedUsers.Add(("S", spec.Code, "", spec.Phone, user));
            existingUserEmails.Add(spec.Email);
            existingUserGmails.Add(spec.Gmail);
        }

        await db.SaveChangesAsync(cancellationToken);

        var existingInstructorCodes = (await db.Instructors.AsNoTracking()
            .Where(i => i.InstructorCode != null)
            .Select(i => i.InstructorCode!)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingStudentCodes = (await db.Students.AsNoTracking()
            .Select(s => s.StudentCode)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var studentIdx = 0;
        foreach (var item in addedUsers)
        {
            if (item.Kind == "I" && !existingInstructorCodes.Contains(item.Code))
            {
                db.Instructors.Add(new Instructor
                {
                    UserId = item.User.Id,
                    InstructorCode = item.Code,
                    FullName = item.User.FullName,
                    Email = item.User.Email,
                    Department = item.Dept
                });
            }
            else if (item.Kind == "S" && !existingStudentCodes.Contains(item.Code))
            {
                db.Students.Add(new Student
                {
                    UserId = item.User.Id,
                    StudentCode = item.Code,
                    FullName = item.User.FullName,
                    Email = item.User.Email,
                    PhoneNumber = item.Phone,
                    EnrolledOn = termStart.AddDays(-(40 + studentIdx++ * 2)).ToDateTime(TimeOnly.MinValue),
                    Status = StudentStatus.Active
                });
            }
        }

        // Add new courses if missing
        var allCourses = await db.Courses.ToDictionaryAsync(c => c.CourseCode, StringComparer.OrdinalIgnoreCase, cancellationToken);
        foreach (var spec in newCourseSpecs)
        {
            if (!allCourses.ContainsKey(spec.Code))
            {
                var course = new Course
                {
                    CourseCode = spec.Code,
                    Name = spec.Name,
                    Credits = spec.Credits,
                    Description = spec.Desc
                };
                db.Courses.Add(course);
                allCourses[spec.Code] = course;
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // 5. Link ALL courses (existing + new) to their respective StudyProgram (ProgramCourse)
        var courseProgramLinks = new (string CourseCode, string ProgramName, int Semester)[]
        {
            ("DEMO-NET101", "Công nghệ thông tin", 1),
            ("DEMO-WEB102", "Công nghệ thông tin", 2),
            ("IT204",  "Công nghệ thông tin", 2),
            ("IT305",  "Công nghệ thông tin", 4),
            ("SE201",  "Công nghệ phần mềm", 3),
            ("SE202",  "Công nghệ phần mềm", 4),
            ("SE305",  "Công nghệ phần mềm", 5),
            ("DB202",  "Hệ thống thông tin", 2),
            ("IS204",  "Hệ thống thông tin", 3),
            ("IS301",  "Hệ thống thông tin", 5),
            ("AI301",  "Trí tuệ nhân tạo & Dữ liệu", 4),
            ("AI302",  "Trí tuệ nhân tạo & Dữ liệu", 5),
            ("DS201",  "Trí tuệ nhân tạo & Dữ liệu", 2),
            ("SEC302", "An toàn thông tin", 4),
            ("SEC303", "An toàn thông tin", 5),
            ("BUS205", "Quản trị kinh doanh", 3),
            ("BUS206", "Quản trị kinh doanh", 4),
            ("ENG201", "Ngoại ngữ chuyên ngành", 1),
            ("ENG202", "Ngoại ngữ chuyên ngành", 2)
        };

        var existingProgramLinks = (await db.Set<ProgramCourse>().AsNoTracking()
            .Select(pc => new { pc.StudyProgramId, pc.CourseId })
            .ToListAsync(cancellationToken))
            .Select(x => (x.StudyProgramId, x.CourseId))
            .ToHashSet();

        foreach (var (courseCode, progName, sem) in courseProgramLinks)
        {
            if (allCourses.TryGetValue(courseCode, out var course) && programs.TryGetValue(progName, out var prog))
            {
                if (existingProgramLinks.Add((prog.Id, course.Id)))
                {
                    db.Add(new ProgramCourse
                    {
                        StudyProgramId = prog.Id,
                        CourseId = course.Id,
                        SemesterNo = sem
                    });
                }
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // 6. Ensure term HK1 2026–2027 & additional rooms exist
        var term = await db.Set<AcademicTerm>().FirstOrDefaultAsync(t => t.Name == "HK1 2026–2027", cancellationToken);
        if (term is null)
        {
            term = new AcademicTerm { Name = "HK1 2026–2027", Start = termStart, End = termEnd, Closed = false };
            db.Add(term);
            await db.SaveChangesAsync(cancellationToken);
        }

        var extraRoomCodes = new[] { "C303", "C304", "LAB-PM01", "LAB-SEC01" };
        var existingRooms = await db.Set<Room>()
            .Where(r => Enumerable.Contains(extraRoomCodes, r.Code))
            .ToDictionaryAsync(r => r.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var rooms = new Dictionary<string, Room>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in extraRoomCodes)
        {
            if (existingRooms.TryGetValue(code, out var found))
            {
                rooms[code] = found;
            }
            else
            {
                var room = new Room { Code = code };
                db.Add(room);
                rooms[code] = room;
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // 7. Create 14 new classes (ClassSection) + TeachingAssignment + conflict-free Schedules/Sessions + Enrollments
        var instructorByCode = await db.Instructors.AsNoTracking()
            .Where(i => i.InstructorCode != null)
            .ToDictionaryAsync(i => i.InstructorCode!, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var studentByCode = await db.Students.AsNoTracking()
            .ToDictionaryAsync(s => s.StudentCode, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var existingSectionCodes = (await db.Set<ClassSection>().AsNoTracking()
            .Where(s => s.TermId == term.Id)
            .Select(s => s.SectionCode)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var newClassDefs = new (string Code, string Course, string Instructor, int Cap, DayOfWeek Day, TimeOnly From, TimeOnly Until, string Room, string[] Students)[]
        {
            ("IT204-01",  "IT204",  "GV-CNTT03", 35, DayOfWeek.Monday,    new TimeOnly(10, 0),  new TimeOnly(12, 0),  "LAB-PM01",  ["SV2615", "SV2616", "SV2617", "SV2618", "SV2619"]),
            ("IT305-01",  "IT305",  "GV-CNTT03", 30, DayOfWeek.Wednesday, new TimeOnly(13, 30), new TimeOnly(15, 30), "LAB-PM01",  ["SV2615", "SV2617", "SV2620", "SV2621", "SV2601"]),
            ("SE201-02",  "SE201",  "GV-PM02",   35, DayOfWeek.Tuesday,   new TimeOnly(10, 0),  new TimeOnly(12, 0),  "LAB-PM01",  ["SV2615", "SV2616", "SV2620", "SV2622", "SV2624"]),
            ("SE202-01",  "SE202",  "GV-PM02",   35, DayOfWeek.Thursday,  new TimeOnly(10, 0),  new TimeOnly(12, 0),  "LAB-PM01",  ["SV2616", "SV2618", "SV2621", "SV2623", "SV2602"]),
            ("SE305-01",  "SE305",  "GV-CNTT01", 30, DayOfWeek.Wednesday, new TimeOnly(10, 15), new TimeOnly(12, 15), "LAB-PM01",  ["SV2617", "SV2619", "SV2622", "SV2624", "SV2603"]),
            ("DB202-02",  "DB202",  "GV-HTTT02", 35, DayOfWeek.Tuesday,   new TimeOnly(16, 0),  new TimeOnly(18, 0),  "C303",      ["SV2615", "SV2618", "SV2619", "SV2621", "SV2623"]),
            ("IS204-01",  "IS204",  "GV-HTTT02", 35, DayOfWeek.Thursday,  new TimeOnly(16, 0),  new TimeOnly(18, 0),  "C303",      ["SV2616", "SV2620", "SV2622", "SV2624", "SV2604"]),
            ("IS301-01",  "IS301",  "GV-CNTT02", 30, DayOfWeek.Friday,    new TimeOnly(10, 0),  new TimeOnly(12, 0),  "C303",      ["SV2617", "SV2621", "SV2623", "SV2605", "SV2606"]),
            ("AI301-02",  "AI301",  "GV-AI02",   30, DayOfWeek.Monday,    new TimeOnly(16, 0),  new TimeOnly(18, 0),  "C304",      ["SV2616", "SV2619", "SV2620", "SV2622", "SV2624"]),
            ("AI302-01",  "AI302",  "GV-AI02",   30, DayOfWeek.Wednesday, new TimeOnly(16, 0),  new TimeOnly(18, 0),  "C304",      ["SV2615", "SV2618", "SV2621", "SV2623", "SV2607"]),
            ("DS201-01",  "DS201",  "GV-AI01",   35, DayOfWeek.Friday,    new TimeOnly(16, 0),  new TimeOnly(18, 0),  "C304",      ["SV2617", "SV2619", "SV2620", "SV2624", "SV2609"]),
            ("SEC303-01", "SEC303", "GV-SEC02",  30, DayOfWeek.Thursday,  new TimeOnly(18, 30), new TimeOnly(20, 30), "LAB-SEC01", ["SV2615", "SV2618", "SV2622", "SV2606", "SV2610"]),
            ("BUS206-01", "BUS206", "GV-KT02",   40, DayOfWeek.Saturday,  new TimeOnly(10, 15), new TimeOnly(12, 15), "C303",      ["SV2616", "SV2619", "SV2621", "SV2623", "SV2611"]),
            ("ENG202-01", "ENG202", "GV-NN02",   40, DayOfWeek.Saturday,  new TimeOnly(13, 30), new TimeOnly(15, 30), "C304",      ["SV2617", "SV2620", "SV2622", "SV2624", "SV2612"])
        };

        var existingActiveEnrollKeys = (await db.Set<SectionEnrollment>().AsNoTracking()
            .Where(e => e.Status == SectionEnrollmentStatus.Active && e.TermId == term.Id)
            .Select(e => new { e.StudentId, e.CourseId })
            .ToListAsync(cancellationToken))
            .Select(x => (x.StudentId, x.CourseId))
            .ToHashSet();

        var createdSchedules = new List<Schedule>();
        foreach (var def in newClassDefs)
        {
            if (existingSectionCodes.Contains(def.Code)
                || !allCourses.TryGetValue(def.Course, out var course)
                || !instructorByCode.TryGetValue(def.Instructor, out var instructor)
                || !rooms.TryGetValue(def.Room, out var room))
            {
                continue;
            }

            var sec = new ClassSection
            {
                SectionCode = def.Code,
                CourseId = course.Id,
                TermId = term.Id,
                Capacity = def.Cap,
                Status = ClassSectionStatus.Open
            };
            db.Add(sec);
            await db.SaveChangesAsync(cancellationToken);

            db.Add(new TeachingAssignment
            {
                ClassSectionId = sec.Id,
                InstructorId = instructor.Id,
                StartedAt = enrollmentTime,
                AssignedByUserId = adminId,
                Reason = SeedReason,
                Role = TeachingAssignmentRole.Primary
            });

            var sch = new Schedule
            {
                SectionId = sec.Id,
                Weekday = (int)def.Day,
                Start = term.Start,
                End = term.End,
                From = def.From,
                Until = def.Until,
                Room = room.Code,
                RoomId = room.Id
            };
            db.Add(sch);
            createdSchedules.Add(sch);

            foreach (var sCode in def.Students)
            {
                if (!studentByCode.TryGetValue(sCode, out var st) || st.Status != StudentStatus.Active)
                    continue;
                if (!existingActiveEnrollKeys.Add((st.Id, course.Id)))
                    continue;

                db.Add(new SectionEnrollment
                {
                    StudentId = st.Id,
                    ClassSectionId = sec.Id,
                    CourseId = course.Id,
                    TermId = term.Id,
                    Created = enrollmentTime,
                    Notes = SeedReason,
                    Status = SectionEnrollmentStatus.Active
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        // Generate 6 weeks of sessions for the newly created schedules
        var scheduleBase = AcademicCalendar.StartOfWeek(term.Start);
        foreach (var sch in createdSchedules)
        {
            for (var w = 0; w < 6; w++)
            {
                var day = scheduleBase.AddDays(w * 7 + (sch.Weekday + 6) % 7);
                if (day < term.Start || day > term.End)
                    continue;
                db.Add(new ClassSession
                {
                    SectionId = sch.SectionId,
                    ScheduleId = sch.Id,
                    Day = day,
                    From = sch.From,
                    Until = sch.Until,
                    RoomId = sch.RoomId,
                    Room = sch.Room,
                    Status = ClassSessionStatus.Scheduled
                });
            }
        }

        db.Add(new PortalSetting { Key = Marker, Value = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) });
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Đã khởi tạo cơ cấu trường học mở rộng: {Programs} khoa/ngành, {NewInstructors} GV mới, {NewStudents} SV mới, {NewClasses} lớp mới.",
            programs.Count, newInstructorSpecs.Length, newStudentSpecs.Length, createdSchedules.Count);
    }
}
