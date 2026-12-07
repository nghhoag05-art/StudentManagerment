using System.Globalization;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Services;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Infrastructure.Persistence;

internal static class CampusRichSeedData
{
    private const string Marker = "CampusRichSeedData.v1";
    private const string DefaultPassword = "CampusDemo@123";
    private const string SeedReason = "Dữ liệu học vụ mẫu mở rộng";
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    public static async Task SeedAsync(ApplicationDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        if (await db.Set<PortalSetting>().AnyAsync(x => x.Key == Marker, cancellationToken))
        {
            return;
        }

        var instructorSpecs = new[]
        {
            (Code: "GV-CNTT01", Email: "manh.hoang@campus.edu.vn", Gmail: "hoangducmanh.gv@gmail.com", Verified: true, Name: "TS. Hoàng Đức Mạnh", Dept: "Công nghệ phần mềm"),
            (Code: "GV-CNTT02", Email: "phuong.pham@campus.edu.vn", Gmail: "lanphuong.cntt@gmail.com", Verified: true, Name: "ThS. Phạm Thị Lan Phương", Dept: "Hệ thống thông tin"),
            (Code: "GV-AI01",   Email: "khai.dang@campus.edu.vn",   Gmail: "dangquangkhai.ai@gmail.com", Verified: true, Name: "TS. Đặng Quang Khải", Dept: "Trí tuệ nhân tạo & Dữ liệu"),
            (Code: "GV-SEC01",  Email: "dang.vu@campus.edu.vn",     Gmail: "vuhaidang.sec@gmail.com", Verified: true, Name: "ThS. Vũ Hải Đăng", Dept: "An toàn thông tin"),
            (Code: "GV-KT01",   Email: "tam.ngo@campus.edu.vn",     Gmail: "ngothanhtam.kt@gmail.com", Verified: false, Name: "TS. Ngô Thanh Tâm", Dept: "Quản trị kinh doanh"),
            (Code: "GV-NN01",   Email: "linh.bui@campus.edu.vn",    Gmail: "buidieulinh.eng@gmail.com", Verified: true, Name: "ThS. Bùi Diệu Linh", Dept: "Ngoại ngữ chuyên ngành")
        };

        var studentSpecs = new[]
        {
            (Code: "SV2601", Email: "quan.nm2601@campus.edu.vn",  Gmail: "nguyenminhquan2601@gmail.com", Verified: true,  Name: "Nguyễn Minh Quân",  Phone: "0912345601", Status: StudentStatus.Active),
            (Code: "SV2602", Email: "vy.tt2602@campus.edu.vn",    Gmail: "tranthaovy2602@gmail.com",     Verified: true,  Name: "Trần Thảo Vy",      Phone: "0912345602", Status: StudentStatus.Active),
            (Code: "SV2603", Email: "nam.lh2603@campus.edu.vn",   Gmail: "lehoangnam2603@gmail.com",     Verified: true,  Name: "Lê Hoàng Nam",      Phone: "0987654303", Status: StudentStatus.Active),
            (Code: "SV2604", Email: "linh.pk2604@campus.edu.vn",  Gmail: "phamkhanhlinh2604@gmail.com",  Verified: true,  Name: "Phạm Khánh Linh",   Phone: "0987654304", Status: StudentStatus.Active),
            (Code: "SV2605", Email: "anh.vd2605@campus.edu.vn",   Gmail: "vuducanh2605@gmail.com",       Verified: false, Name: "Vũ Đức Anh",        Phone: "0934567805", Status: StudentStatus.Active),
            (Code: "SV2606", Email: "bao.dg2606@campus.edu.vn",   Gmail: "dogiabao2606@gmail.com",       Verified: true,  Name: "Đỗ Gia Bảo",        Phone: "0934567806", Status: StudentStatus.Active),
            (Code: "SV2607", Email: "thao.bp2607@campus.edu.vn",  Gmail: "buiphuongthao2607@gmail.com",  Verified: true,  Name: "Bùi Phương Thảo",   Phone: "0978123407", Status: StudentStatus.Active),
            (Code: "SV2608", Email: "minh.hn2608@campus.edu.vn",  Gmail: "hoangnhatminh2608@gmail.com",  Verified: false, Name: "Hoàng Nhật Minh",   Phone: "0978123408", Status: StudentStatus.Active),
            (Code: "SV2609", Email: "tram.nb2609@campus.edu.vn",  Gmail: "ngobaotram2609@gmail.com",     Verified: true,  Name: "Ngô Bảo Trâm",      Phone: "0965432109", Status: StudentStatus.Active),
            (Code: "SV2610", Email: "kiet.dt2610@campus.edu.vn",  Gmail: "dangtuankiet2610@gmail.com",   Verified: true,  Name: "Đặng Tuấn Kiệt",    Phone: "0965432110", Status: StudentStatus.Active),
            (Code: "SV2611", Email: "yen.dh2611@campus.edu.vn",   Gmail: "duonghaiyen2611@gmail.com",    Verified: false, Name: "Dương Hải Yến",     Phone: "0904567811", Status: StudentStatus.Active),
            (Code: "SV2612", Email: "trung.lq2612@campus.edu.vn", Gmail: "lyquoctrung2612@gmail.com",    Verified: true,  Name: "Lý Quốc Trung",     Phone: "0904567812", Status: StudentStatus.Active),
            (Code: "SV2613", Email: "duyen.tm2613@campus.edu.vn", Gmail: "truongmyduyen2613@gmail.com",  Verified: true,  Name: "Trương Mỹ Duyên",   Phone: "0918765413", Status: StudentStatus.Active),
            (Code: "SV2614", Email: "dat.pt2614@campus.edu.vn",   Gmail: "phanthanhdat2614@gmail.com",   Verified: false, Name: "Phan Thành Đạt",    Phone: "0918765414", Status: StudentStatus.Deferred)
        };

        var courseSpecs = new[]
        {
            (Code: "SE201",  Name: "Kiến trúc và Phát triển phần mềm", Credits: 3, Desc: "Thiết kế phân lớp, Clean Architecture, kiểm thử tự động và quy trình phát hành."),
            (Code: "DB202",  Name: "Hệ quản trị cơ sở dữ liệu",        Credits: 3, Desc: "Chuẩn hóa lược đồ, truy vấn SQL nâng cao, giao dịch và tối ưu chỉ mục."),
            (Code: "AI301",  Name: "Nhập môn Trí tuệ nhân tạo",        Credits: 3, Desc: "Thuật toán tìm kiếm, học máy cơ bản, đánh giá mô hình và ứng dụng thực tế."),
            (Code: "SEC302", Name: "An toàn và Bảo mật hệ thống",      Credits: 3, Desc: "Xác thực JWT, bảo vệ OWASP Top 10, mã hóa và giám sát hệ thống web."),
            (Code: "BUS205", Name: "Quản trị dự án công nghệ",         Credits: 2, Desc: "Lập kế hoạch Agile/Scrum, quản lý rủi ro và phối hợp nhóm phần mềm."),
            (Code: "ENG201", Name: "Tiếng Anh chuyên ngành CNTT",      Credits: 2, Desc: "Đọc hiểu tài liệu kỹ thuật, viết báo cáo và thuyết trình giải pháp công nghệ.")
        };

        var allEmails = instructorSpecs.Select(x => x.Email).Concat(studentSpecs.Select(x => x.Email)).ToArray();
        var allGmails = instructorSpecs.Select(x => x.Gmail).Concat(studentSpecs.Select(x => x.Gmail)).ToArray();
        var allStudentCodes = studentSpecs.Select(x => x.Code).ToArray();
        var allInstructorCodes = instructorSpecs.Select(x => x.Code).ToArray();
        var allCourseCodes = courseSpecs.Select(x => x.Code).ToArray();
        var roomCodes = new[] { "C301", "C302", "LAB-IT01", "LAB-AI02" };

        if (await db.Users.AnyAsync(x => Enumerable.Contains(allEmails, x.Email) || (x.LinkedGmail != null && Enumerable.Contains(allGmails, x.LinkedGmail)), cancellationToken)
            || await db.Students.AnyAsync(x => Enumerable.Contains(allStudentCodes, x.StudentCode), cancellationToken)
            || await db.Instructors.AnyAsync(x => x.InstructorCode != null && Enumerable.Contains(allInstructorCodes, x.InstructorCode), cancellationToken)
            || await db.Courses.AnyAsync(x => Enumerable.Contains(allCourseCodes, x.CourseCode), cancellationToken))
        {
            logger.LogInformation("Dữ liệu học vụ mẫu mở rộng đã tồn tại một phần, bỏ qua khởi tạo lặp.");
            db.Add(new PortalSetting { Key = Marker, Value = "skipped-existing" });
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var adminId = await db.Users
            .Where(u => u.Role == UserRoles.Admin && u.IsActive)
            .OrderBy(u => u.Id)
            .Select(u => (int?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var weekStart = AcademicCalendar.StartOfWeek(AcademicCalendar.Today);
        var termStart = weekStart.AddDays(-14);
        var termEnd = weekStart.AddDays(48);
        var enrollmentTime = new DateTimeOffset(termStart.ToDateTime(TimeOnly.MinValue), VietnamUtcOffset).UtcDateTime;

        var userMap = new Dictionary<string, UserAccount>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in instructorSpecs)
        {
            var user = DatabaseInitializer.NewUser(item.Email, item.Name, DefaultPassword, UserRoles.Instructor);
            user.LinkedGmail = item.Gmail;
            user.GmailVerifiedAtUtc = item.Verified ? now.AddDays(-10) : null;
            userMap[item.Code] = user;
        }

        foreach (var item in studentSpecs)
        {
            var user = DatabaseInitializer.NewUser(item.Email, item.Name, DefaultPassword, UserRoles.Student);
            user.LinkedGmail = item.Gmail;
            user.GmailVerifiedAtUtc = item.Verified ? now.AddDays(-7) : null;
            userMap[item.Code] = user;
        }

        db.Users.AddRange(userMap.Values);
        await db.SaveChangesAsync(cancellationToken);

        var instructors = instructorSpecs.ToDictionary(
            x => x.Code,
            x => new Instructor
            {
                UserId = userMap[x.Code].Id,
                InstructorCode = x.Code,
                FullName = x.Name,
                Email = x.Email,
                Department = x.Dept
            });

        var students = studentSpecs.Select((x, idx) => new Student
        {
            UserId = userMap[x.Code].Id,
            StudentCode = x.Code,
            FullName = x.Name,
            Email = x.Email,
            PhoneNumber = x.Phone,
            EnrolledOn = termStart.AddDays(-(60 + idx * 3)).ToDateTime(TimeOnly.MinValue),
            Status = x.Status
        }).ToDictionary(s => s.StudentCode);

        var courses = courseSpecs.ToDictionary(
            x => x.Code,
            x => new Course
            {
                CourseCode = x.Code,
                Name = x.Name,
                Credits = x.Credits,
                Description = x.Desc
            });

        var existingRooms = await db.Set<Room>()
            .Where(r => Enumerable.Contains(roomCodes, r.Code))
            .ToDictionaryAsync(r => r.Code, cancellationToken);
        var rooms = new Dictionary<string, Room>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in roomCodes)
        {
            if (existingRooms.TryGetValue(code, out var existingRoom))
            {
                rooms[code] = existingRoom;
            }
            else
            {
                var room = new Room { Code = code };
                db.Add(room);
                rooms[code] = room;
            }
        }

        var term = new AcademicTerm
        {
            Name = "HK1 2026–2027",
            Start = termStart,
            End = termEnd,
            Closed = false
        };

        db.AddRange(instructors.Values);
        db.AddRange(students.Values);
        db.AddRange(courses.Values);
        db.Add(term);
        await db.SaveChangesAsync(cancellationToken);

        var sectionDefs = new[]
        {
            (Code: "SE201-01",  Course: "SE201",  Instructor: "GV-CNTT01", Capacity: 35),
            (Code: "DB202-01",  Course: "DB202",  Instructor: "GV-CNTT02", Capacity: 35),
            (Code: "AI301-01",  Course: "AI301",  Instructor: "GV-AI01",   Capacity: 30),
            (Code: "SEC302-01", Course: "SEC302", Instructor: "GV-SEC01",  Capacity: 30),
            (Code: "BUS205-01", Course: "BUS205", Instructor: "GV-KT01",   Capacity: 40),
            (Code: "ENG201-01", Course: "ENG201", Instructor: "GV-NN01",   Capacity: 40)
        };

        var sections = sectionDefs.ToDictionary(
            x => x.Code,
            x => new ClassSection
            {
                SectionCode = x.Code,
                CourseId = courses[x.Course].Id,
                TermId = term.Id,
                Capacity = x.Capacity,
                Status = ClassSectionStatus.Open
            });

        db.AddRange(sections.Values);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var def in sectionDefs)
        {
            db.Add(new TeachingAssignment
            {
                ClassSectionId = sections[def.Code].Id,
                InstructorId = instructors[def.Instructor].Id,
                StartedAt = enrollmentTime,
                AssignedByUserId = adminId,
                Reason = SeedReason,
                Role = TeachingAssignmentRole.Primary
            });
        }

        var enrollmentGroups = new Dictionary<string, string[]>
        {
            ["SE201-01"]  = ["SV2601", "SV2602", "SV2603", "SV2604", "SV2605", "SV2606", "SV2607", "SV2608"],
            ["DB202-01"]  = ["SV2601", "SV2602", "SV2603", "SV2606", "SV2609", "SV2610", "SV2611"],
            ["AI301-01"]  = ["SV2601", "SV2604", "SV2605", "SV2607", "SV2609", "SV2612", "SV2613"],
            ["SEC302-01"] = ["SV2602", "SV2603", "SV2606", "SV2608", "SV2610", "SV2612"],
            ["BUS205-01"] = ["SV2604", "SV2607", "SV2608", "SV2609", "SV2611", "SV2613"],
            ["ENG201-01"] = ["SV2605", "SV2610", "SV2611", "SV2612", "SV2613"]
        };

        var enrollments = new Dictionary<(string SectionCode, string StudentCode), SectionEnrollment>();
        foreach (var (sectionCode, studentCodes) in enrollmentGroups)
        {
            var sec = sections[sectionCode];
            foreach (var studentCode in studentCodes)
            {
                var enrollment = new SectionEnrollment
                {
                    StudentId = students[studentCode].Id,
                    ClassSectionId = sec.Id,
                    CourseId = sec.CourseId,
                    TermId = sec.TermId,
                    Created = enrollmentTime,
                    Notes = SeedReason
                };
                enrollments[(sectionCode, studentCode)] = enrollment;
                db.Add(enrollment);
            }
        }

        var schedules = new[]
        {
            NewSchedule(sections["SE201-01"],  DayOfWeek.Monday,    new TimeOnly(7, 30),  new TimeOnly(9, 30),  rooms["LAB-IT01"]),
            NewSchedule(sections["SE201-01"],  DayOfWeek.Thursday,  new TimeOnly(7, 30),  new TimeOnly(9, 30),  rooms["LAB-IT01"]),
            NewSchedule(sections["DB202-01"],  DayOfWeek.Monday,    new TimeOnly(13, 30), new TimeOnly(15, 30), rooms["C301"]),
            NewSchedule(sections["DB202-01"],  DayOfWeek.Thursday,  new TimeOnly(13, 30), new TimeOnly(15, 30), rooms["C301"]),
            NewSchedule(sections["AI301-01"],  DayOfWeek.Tuesday,   new TimeOnly(7, 30),  new TimeOnly(9, 30),  rooms["LAB-AI02"]),
            NewSchedule(sections["AI301-01"],  DayOfWeek.Friday,    new TimeOnly(7, 30),  new TimeOnly(9, 30),  rooms["LAB-AI02"]),
            NewSchedule(sections["SEC302-01"], DayOfWeek.Tuesday,   new TimeOnly(13, 30), new TimeOnly(15, 30), rooms["LAB-IT01"]),
            NewSchedule(sections["SEC302-01"], DayOfWeek.Friday,    new TimeOnly(13, 30), new TimeOnly(15, 30), rooms["LAB-IT01"]),
            NewSchedule(sections["BUS205-01"], DayOfWeek.Wednesday, new TimeOnly(8, 0),   new TimeOnly(10, 0),  rooms["C302"]),
            NewSchedule(sections["ENG201-01"], DayOfWeek.Saturday,  new TimeOnly(8, 0),   new TimeOnly(10, 0),  rooms["C301"])
        };
        db.AddRange(schedules);

        var assessments = new Dictionary<string, Assessment>
        {
            ["SE-LAB"]   = new() { SectionId = sections["SE201-01"].Id,  Name = "Thực hành kiến trúc & Git", Weight = 40 },
            ["SE-FINAL"] = new() { SectionId = sections["SE201-01"].Id,  Name = "Đồ án cuối kỳ",             Weight = 60 },
            ["DB-LAB"]   = new() { SectionId = sections["DB202-01"].Id,  Name = "Thiết kế ERD & SQL",        Weight = 40 },
            ["DB-MID"]   = new() { SectionId = sections["DB202-01"].Id,  Name = "Kiểm tra thực hành",        Weight = 60 },
            ["AI-LAB"]   = new() { SectionId = sections["AI301-01"].Id,  Name = "Lab Học máy cơ bản",        Weight = 50 },
            ["AI-PROJ"]  = new() { SectionId = sections["AI301-01"].Id,  Name = "Báo cáo đồ án AI",          Weight = 50 },
            ["SEC-LAB"]  = new() { SectionId = sections["SEC302-01"].Id, Name = "Lab OWASP & JWT",           Weight = 40 },
            ["SEC-TEST"] = new() { SectionId = sections["SEC302-01"].Id, Name = "Đánh giá bảo mật web",      Weight = 60 }
        };
        db.AddRange(assessments.Values);
        await db.SaveChangesAsync(cancellationToken);

        const int totalWeeks = 7;
        var sessions = schedules.SelectMany(sch => Enumerable.Range(0, totalWeeks).Select(w => new ClassSession
        {
            SectionId = sch.SectionId,
            ScheduleId = sch.Id,
            Day = termStart.AddDays(w * 7 + (sch.Weekday + 6) % 7),
            From = sch.From,
            Until = sch.Until,
            RoomId = sch.RoomId,
            Room = sch.Room
        })).ToList();
        db.AddRange(sessions);
        await db.SaveChangesAsync(cancellationToken);

        // Seed realistic attendance marks for the first 2 past weeks
        var pastDaysCutoff = weekStart;
        var sectionInstructorUser = sectionDefs.ToDictionary(
            x => sections[x.Code].Id,
            x => userMap[x.Instructor].Id);

        var sessionMarks = new List<SessionMark>();
        foreach (var secCode in new[] { "SE201-01", "DB202-01", "AI301-01", "SEC302-01" })
        {
            var sec = sections[secCode];
            var secPastSessions = sessions
                .Where(s => s.SectionId == sec.Id && s.Day < pastDaysCutoff)
                .OrderBy(s => s.Day)
                .Take(3)
                .ToList();

            var rosterCodes = enrollmentGroups[secCode];
            for (var sIdx = 0; sIdx < secPastSessions.Count; sIdx++)
            {
                var session = secPastSessions[sIdx];
                for (var rIdx = 0; rIdx < rosterCodes.Length; rIdx++)
                {
                    var enr = enrollments[(secCode, rosterCodes[rIdx])];
                    var selector = (sIdx * 5 + rIdx) % 10;
                    var (status, note) = selector switch
                    {
                        8 => (AttendanceStatus.Late, "Vào lớp muộn 10 phút"),
                        9 => (AttendanceStatus.Absent, "Chưa báo phép"),
                        7 => ("Excused", "Có đơn xin phép hợp lệ"),
                        _ => (AttendanceStatus.Present, "")
                    };
                    sessionMarks.Add(new SessionMark
                    {
                        SessionId = session.Id,
                        StudentId = enr.StudentId,
                        SectionEnrollmentId = enr.Id,
                        Status = status,
                        Note = note,
                        ActorId = sectionInstructorUser[sec.Id],
                        Updated = now
                    });
                }
            }
        }
        db.AddRange(sessionMarks);

        // Seed grades: Published for SE201-01 & AI301-01, Submitted for DB202-01, Draft for SEC302-01
        void AddGradesForSection(string secCode, string a1Key, string a2Key, string state, double[] scores1, double[] scores2, string fb1, string fb2)
        {
            var rosterCodes = enrollmentGroups[secCode];
            for (var i = 0; i < rosterCodes.Length; i++)
            {
                var enr = enrollments[(secCode, rosterCodes[i])];
                db.Add(new Grade
                {
                    AssessmentId = assessments[a1Key].Id,
                    StudentId = enr.StudentId,
                    SectionEnrollmentId = enr.Id,
                    Score = scores1[i % scores1.Length],
                    Feedback = fb1,
                    State = state
                });
                db.Add(new Grade
                {
                    AssessmentId = assessments[a2Key].Id,
                    StudentId = enr.StudentId,
                    SectionEnrollmentId = enr.Id,
                    Score = scores2[i % scores2.Length],
                    Feedback = fb2,
                    State = state
                });
            }
        }

        AddGradesForSection("SE201-01", "SE-LAB", "SE-FINAL", "Published",
            [9.0, 8.5, 7.5, 9.5, 8.0, 8.5, 9.0, 7.0],
            [8.8, 9.0, 8.0, 9.2, 7.8, 8.5, 8.6, 7.5],
            "Cấu trúc mã nguồn rõ ràng, tuân thủ phân lớp tốt.",
            "Hoàn thành đầy đủ tính năng và kiểm thử.");

        AddGradesForSection("AI301-01", "AI-LAB", "AI-PROJ", "Published",
            [8.5, 9.0, 7.8, 8.8, 9.2, 8.0, 8.6],
            [9.0, 8.5, 8.2, 9.0, 8.8, 8.4, 8.5],
            "Kết quả huấn luyện mô hình tốt.",
            "Trình bày trực quan và phân tích sai số đầy đủ.");

        AddGradesForSection("DB202-01", "DB-LAB", "DB-MID", "Submitted",
            [8.0, 9.0, 8.5, 7.5, 8.8, 8.2, 7.8],
            [8.5, 8.8, 8.0, 8.2, 9.0, 7.9, 8.1],
            "Thiết kế ERD đạt chuẩn 3NF.",
            "Truy vấn SQL tối ưu tốt, chờ phòng đào tạo duyệt công bố.");

        AddGradesForSection("SEC302-01", "SEC-LAB", "SEC-TEST", "Draft",
            [8.5, 8.0, 9.0, 7.5, 8.8, 8.2],
            [8.0, 8.5, 9.2, 7.8, 8.4, 8.6],
            "Cấu hình bảo mật JWT đúng yêu cầu.",
            "Điểm nháp đang rà soát.");

        // Upcoming Exams
        var examBase = weekStart.AddDays(21);
        db.AddRange(
            new Exam { SectionId = sections["SE201-01"].Id,  Starts = examBase.ToDateTime(new TimeOnly(8, 0)),  Ends = examBase.ToDateTime(new TimeOnly(10, 0)),  Room = "LAB-IT01", Note = "Bảo vệ đồ án cuối kỳ" },
            new Exam { SectionId = sections["DB202-01"].Id,  Starts = examBase.AddDays(1).ToDateTime(new TimeOnly(13, 30)), Ends = examBase.AddDays(1).ToDateTime(new TimeOnly(15, 30)), Room = "C301", Note = "Thi thực hành SQL" },
            new Exam { SectionId = sections["AI301-01"].Id,  Starts = examBase.AddDays(2).ToDateTime(new TimeOnly(8, 0)),   Ends = examBase.AddDays(2).ToDateTime(new TimeOnly(10, 0)),  Room = "LAB-AI02", Note = "Thi vấn đáp mô hình AI" },
            new Exam { SectionId = sections["SEC302-01"].Id, Starts = examBase.AddDays(3).ToDateTime(new TimeOnly(13, 30)), Ends = examBase.AddDays(3).ToDateTime(new TimeOnly(15, 30)), Room = "LAB-IT01", Note = "Thi thực hành bảo mật web" },
            new Exam { SectionId = sections["BUS205-01"].Id, Starts = examBase.AddDays(4).ToDateTime(new TimeOnly(9, 0)),   Ends = examBase.AddDays(4).ToDateTime(new TimeOnly(10, 30)), Room = "C302", Note = "Thuyết trình kế hoạch dự án" },
            new Exam { SectionId = sections["ENG201-01"].Id, Starts = examBase.AddDays(5).ToDateTime(new TimeOnly(8, 30)),  Ends = examBase.AddDays(5).ToDateTime(new TimeOnly(10, 0)),  Room = "C301", Note = "Thi đọc hiểu & viết kỹ thuật" });

        // Academic requests
        var firstSeSession = sessions.First(s => s.SectionId == sections["SE201-01"].Id);
        db.AddRange(
            new AcademicRequest
            {
                SectionId = sections["SE201-01"].Id,
                UserId = userMap["SV2605"].Id,
                StudentId = students["SV2605"].Id,
                SessionId = firstSeSession.Id,
                Kind = "Attendance",
                Reason = "Em có giấy xác nhận khám bệnh tại trạm y tế, xin điều chỉnh trạng thái buổi học sang Có phép.",
                State = "Pending",
                Reply = ""
            },
            new AcademicRequest
            {
                SectionId = sections["SE201-01"].Id,
                UserId = userMap["SV2603"].Id,
                StudentId = students["SV2603"].Id,
                Kind = "Grade",
                Reason = "Xin giảng viên xem lại phần điểm cộng thuyết trình nhóm trong bài Thực hành kiến trúc & Git.",
                State = "Pending",
                Reply = ""
            },
            new AcademicRequest
            {
                SectionId = sections["AI301-01"].Id,
                UserId = userMap["GV-AI01"].Id,
                Kind = "Schedule",
                Reason = "Đề nghị giữ phòng LAB-AI02 thêm 30 phút cho nhóm thuyết trình đồ án AI.",
                State = "Approved",
                Reply = "Phòng đào tạo đã xác nhận phòng trống và phê duyệt."
            });

        db.Add(new PortalSetting { Key = Marker, Value = termStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Đã khởi tạo dữ liệu mẫu mở rộng: {Instructors} giảng viên, {Students} sinh viên, {Courses} môn học.",
            instructors.Count, students.Count, courses.Count);

        Schedule NewSchedule(ClassSection section, DayOfWeek weekday, TimeOnly from, TimeOnly until, Room room) => new()
        {
            SectionId = section.Id,
            Weekday = (int)weekday,
            Start = termStart,
            End = termEnd,
            From = from,
            Until = until,
            Room = room.Code,
            RoomId = room.Id
        };
    }

    public static async Task BackfillExistingGmailsAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var usersWithoutLinkedGmail = await db.Users
            .Where(u => u.LinkedGmail == null &&
                        (u.Email.ToLower().EndsWith("@gmail.com") || u.Email.ToLower().EndsWith("@googlemail.com")))
            .ToListAsync(cancellationToken);

        if (usersWithoutLinkedGmail.Count == 0)
        {
            return;
        }

        var existingLinked = (await db.Users.AsNoTracking()
            .Where(u => u.LinkedGmail != null)
            .Select(u => u.LinkedGmail!)
            .ToListAsync(cancellationToken))
            .Select(GmailAddressValidator.CanonicalizeOrNull)
            .Where(x => x is not null)
            .ToHashSet(StringComparer.Ordinal);

        var updated = false;
        foreach (var user in usersWithoutLinkedGmail)
        {
            if (GmailAddressValidator.TryValidate(user.Email, out var validation) &&
                existingLinked.Add(validation.CanonicalGmail))
            {
                user.LinkedGmail = validation.NormalizedGmail;
                updated = true;
            }
        }

        if (updated)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
