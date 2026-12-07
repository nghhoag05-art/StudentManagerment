using System.Globalization;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Infrastructure.Persistence;

internal static class DevelopmentDemoData
{
    private const string Marker = "DevelopmentDemoData.v1";
    private const string EmailDomain = "@demo.campus.test";
    private const string Password = "CampusDemo@123";
    private const string DemoReason = "Dữ liệu mẫu môi trường phát triển";
    private const int ScheduleWeeks = 7;
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    public static async Task SeedAsync(ApplicationDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        if (await db.Set<PortalSetting>().AnyAsync(x => x.Key == Marker, cancellationToken))
        {
            return;
        }

        var accountDefinitions = new[]
        {
            (Login: "admin", Name: "Quản trị viên mẫu", Role: UserRoles.Admin),
            (Login: "minhanh", Name: "Nguyễn Minh Anh", Role: UserRoles.Instructor),
            (Login: "quocbao", Name: "Trần Quốc Bảo", Role: UserRoles.Instructor),
            (Login: "thuha", Name: "Lê Thu Hà", Role: UserRoles.Student),
            (Login: "giahuy", Name: "Phạm Gia Huy", Role: UserRoles.Student),
            (Login: "ngocmai", Name: "Nguyễn Ngọc Mai", Role: UserRoles.Student),
            (Login: "minhchau", Name: "Vũ Minh Châu", Role: UserRoles.Student)
        };
        var courseCodes = new[] { "DEMO-NET101", "DEMO-WEB102" };
        var sectionCodes = new[] { "DEMO-NET101-01", "DEMO-NET101-02", "DEMO-WEB102-01" };
        var studentCodes = new[] { "DEMO-SV01", "DEMO-SV02", "DEMO-SV03", "DEMO-SV04" };
        var instructorCodes = new[] { "DEMO-GV01", "DEMO-GV02" };
        var roomCodes = new[] { "DEMO-A101", "DEMO-B202" };
        var emails = accountDefinitions.Select(x => x.Login + EmailDomain).ToArray();

        if (await db.Users.AnyAsync(x => Enumerable.Contains(emails, x.Email), cancellationToken)
            || await db.Students.AnyAsync(x => Enumerable.Contains(studentCodes, x.StudentCode) || Enumerable.Contains(emails, x.Email), cancellationToken)
            || await db.Instructors.AnyAsync(x => (x.InstructorCode != null && Enumerable.Contains(instructorCodes, x.InstructorCode)) || Enumerable.Contains(emails, x.Email), cancellationToken)
            || await db.Courses.AnyAsync(x => Enumerable.Contains(courseCodes, x.CourseCode), cancellationToken)
            || await db.Set<ClassSection>().AnyAsync(x => Enumerable.Contains(sectionCodes, x.SectionCode), cancellationToken)
            || await db.Set<Room>().AnyAsync(x => Enumerable.Contains(roomCodes, x.Code), cancellationToken))
        {
            logger.LogInformation("Dữ liệu mẫu chưa được tạo vì mã hoặc email dành cho dữ liệu mẫu đã được sử dụng.");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var weekStart = AcademicCalendar.StartOfWeek(AcademicCalendar.Today);
        var scheduleStart = weekStart.AddDays(-7);
        var scheduleEnd = scheduleStart.AddDays(ScheduleWeeks * 7 - 1);
        var enrollmentStart = new DateTimeOffset(scheduleStart.ToDateTime(TimeOnly.MinValue), VietnamUtcOffset).UtcDateTime;
        var accounts = accountDefinitions.ToDictionary(x => x.Login,
            x => DatabaseInitializer.NewUser(x.Login + EmailDomain, x.Name, Password, x.Role));
        db.Users.AddRange(accounts.Values);
        await db.SaveChangesAsync(cancellationToken);

        var minhAnh = InstructorProfile("minhanh", instructorCodes[0]);
        var quocBao = InstructorProfile("quocbao", instructorCodes[1]);
        var thuHa = StudentProfile("thuha", studentCodes[0]);
        var giaHuy = StudentProfile("giahuy", studentCodes[1]);
        var ngocMai = StudentProfile("ngocmai", studentCodes[2]);
        var minhChau = StudentProfile("minhchau", studentCodes[3]);
        var networks = new Course
        {
            CourseCode = courseCodes[0], Name = "Mạng máy tính", Credits = 3,
            Description = "Địa chỉ IP, chuyển mạch, định tuyến và thực hành mạng nội bộ."
        };
        var web = new Course
        {
            CourseCode = courseCodes[1], Name = "Phát triển ứng dụng web", Credits = 3,
            Description = "Xây dựng ứng dụng web theo mô hình MVC và kết nối dữ liệu."
        };
        var term = new AcademicTerm { Name = "Học kỳ minh họa", Start = scheduleStart, End = scheduleEnd };
        var roomA = new Room { Code = roomCodes[0] };
        var roomB = new Room { Code = roomCodes[1] };
        db.AddRange(minhAnh, quocBao, thuHa, giaHuy, ngocMai, minhChau, networks, web, term, roomA, roomB);
        await db.SaveChangesAsync(cancellationToken);

        var netOne = Section(sectionCodes[0], networks, 30);
        var netTwo = Section(sectionCodes[1], networks, 30);
        var webOne = Section(sectionCodes[2], web, 24);
        db.AddRange(netOne, netTwo, webOne);
        await db.SaveChangesAsync(cancellationToken);

        var thuHaNet = Enroll(thuHa, netOne);
        var thuHaWeb = Enroll(thuHa, webOne);
        var giaHuyWeb = Enroll(giaHuy, webOne);
        var ngocMaiNet = Enroll(ngocMai, netOne);
        db.AddRange(thuHaNet, thuHaWeb, Enroll(giaHuy, netTwo), giaHuyWeb, ngocMaiNet);
        db.AddRange(Assignment(netOne, minhAnh), Assignment(netTwo, quocBao), Assignment(webOne, quocBao));

        var schedules = new[]
        {
            WeeklySchedule(netOne, DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(10, 0), roomA),
            WeeklySchedule(netTwo, DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(11, 0), roomA),
            WeeklySchedule(webOne, DayOfWeek.Wednesday, new TimeOnly(13, 30), new TimeOnly(15, 30), roomB),
            WeeklySchedule(netOne, DayOfWeek.Thursday, new TimeOnly(8, 0), new TimeOnly(10, 0), roomA),
            WeeklySchedule(webOne, DayOfWeek.Friday, new TimeOnly(13, 30), new TimeOnly(15, 30), roomB)
        };
        db.AddRange(schedules);

        var lab = new Assessment { SectionId = netOne.Id, Name = "Thực hành cấu hình mạng LAN", Weight = 40 };
        var quiz = new Assessment { SectionId = netOne.Id, Name = "Kiểm tra kiến thức mạng", Weight = 60 };
        db.AddRange(lab, quiz);
        await db.SaveChangesAsync(cancellationToken);

        var sessions = schedules.SelectMany(schedule => Enumerable.Range(0, ScheduleWeeks).Select(week => new ClassSession
        {
            SectionId = schedule.SectionId, ScheduleId = schedule.Id,
            Day = scheduleStart.AddDays(week * 7 + (schedule.Weekday + 6) % 7),
            From = schedule.From, Until = schedule.Until, RoomId = schedule.RoomId, Room = schedule.Room
        })).ToList();
        db.AddRange(sessions);
        await db.SaveChangesAsync(cancellationToken);

        var mondayLab = sessions.Single(x => x.SectionId == netOne.Id && x.Day == scheduleStart);
        var thursdayLab = sessions.Single(x => x.SectionId == netOne.Id && x.Day == scheduleStart.AddDays(3));
        var wednesdayWeb = sessions.Single(x => x.SectionId == webOne.Id && x.Day == scheduleStart.AddDays(2));
        db.AddRange(
            Mark(mondayLab, thuHaNet, minhAnh, AttendanceStatus.Present, "Hoàn thành bài thực hành"),
            Mark(mondayLab, ngocMaiNet, minhAnh, AttendanceStatus.Present, ""),
            Mark(thursdayLab, thuHaNet, minhAnh, AttendanceStatus.Late, "Đi muộn 10 phút"),
            Mark(thursdayLab, ngocMaiNet, minhAnh, AttendanceStatus.Absent, ""),
            Mark(wednesdayWeb, thuHaWeb, quocBao, AttendanceStatus.Present, ""),
            Mark(wednesdayWeb, giaHuyWeb, quocBao, AttendanceStatus.Present, ""));
        db.AddRange(
            PublishedGrade(lab, thuHaNet, 9.0, "Cấu hình đúng và trình bày rõ các bước."),
            PublishedGrade(quiz, thuHaNet, 8.5, "Nắm tốt phần địa chỉ IP và định tuyến."),
            PublishedGrade(lab, ngocMaiNet, 8.0, "Kiểm tra lại cách ghi sơ đồ kết nối."),
            PublishedGrade(quiz, ngocMaiNet, 8.5, "Áp dụng đúng cách chia địa chỉ mạng."));
        db.Add(new PortalSetting { Key = Marker, Value = scheduleStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
        await db.SaveChangesAsync(cancellationToken);

        Instructor InstructorProfile(string login, string code) => new()
        {
            UserId = accounts[login].Id, InstructorCode = code, Email = accounts[login].Email,
            FullName = accounts[login].FullName, Department = "Công nghệ thông tin"
        };

        Student StudentProfile(string login, string code) => new()
        {
            UserId = accounts[login].Id, StudentCode = code, Email = accounts[login].Email,
            FullName = accounts[login].FullName, EnrolledOn = scheduleStart.ToDateTime(TimeOnly.MinValue)
        };

        ClassSection Section(string code, Course course, int capacity) => new()
        {
            SectionCode = code, CourseId = course.Id, TermId = term.Id, Capacity = capacity, Status = ClassSectionStatus.Open
        };

        SectionEnrollment Enroll(Student student, ClassSection section) => new()
        {
            StudentId = student.Id, ClassSectionId = section.Id, CourseId = section.CourseId, TermId = section.TermId,
            Created = enrollmentStart, Notes = DemoReason
        };

        TeachingAssignment Assignment(ClassSection section, Instructor instructor) => new()
        {
            ClassSectionId = section.Id, InstructorId = instructor.Id, StartedAt = enrollmentStart,
            AssignedByUserId = accounts["admin"].Id, Reason = DemoReason
        };

        Schedule WeeklySchedule(ClassSection section, DayOfWeek weekday, TimeOnly from, TimeOnly until, Room room) => new()
        {
            SectionId = section.Id, Weekday = (int)weekday, Start = scheduleStart, End = scheduleEnd,
            From = from, Until = until, Room = room.Code, RoomId = room.Id
        };

        SessionMark Mark(ClassSession session, SectionEnrollment enrollment, Instructor instructor, string status, string note) => new()
        {
            SessionId = session.Id, StudentId = enrollment.StudentId, SectionEnrollmentId = enrollment.Id,
            Status = status, Note = note, ActorId = instructor.UserId, Updated = now.UtcDateTime
        };
    }

    private static Grade PublishedGrade(Assessment assessment, SectionEnrollment enrollment, double score, string feedback) => new()
    {
        AssessmentId = assessment.Id, StudentId = enrollment.StudentId, SectionEnrollmentId = enrollment.Id,
        Score = score, Feedback = feedback, State = "Published"
    };
}
