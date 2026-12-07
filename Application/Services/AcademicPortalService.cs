using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentManagement.Application.Models;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;
using StudentManagement.Infrastructure.Persistence;

namespace StudentManagement.Application.Services;

public sealed class AcademicPortalService(
    ApplicationDbContext db,
    IPermissionChecker permissions,
    IConfiguration config,
    IGmailNotificationService? notifications = null,
    AcademicProgressionService? progression = null)
{
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    private IQueryable<T> Rows<T>() where T : class => db.Set<T>().AsNoTracking();
    private IQueryable<TeachingAssignment> CurrentAssignments => Rows<TeachingAssignment>()
        .Where(x => x.EndedAt == null && x.Role == TeachingAssignmentRole.Primary);

    private static IQueryable<AcademicSection> ProjectSections(IQueryable<ClassSection> sections) =>
        sections.Select(x => new AcademicSection(
            x.Id, x.SectionCode, x.CourseId, x.TermId, x.Capacity, x.Locked, x.Status, x.AllowLateEnrollment));

    private static void Check(bool ok, string message) { if (!ok) throw new ArgumentException(message); }

    private async Task<bool> Staff(ClaimsPrincipal user) =>
        !user.IsInRole("Student") && !user.IsInRole("Instructor")
        && await permissions.HasPermissionAsync(user, AppPolicies.ManageEnrollments);

    private async Task<int?> Profile(ClaimsPrincipal user, bool teacher)
    {
        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return null;
        }

        return teacher
            ? await db.Instructors.Where(x => x.UserId == userId).Select(x => (int?)x.Id).SingleOrDefaultAsync()
            : await db.Students.Where(x => x.UserId == userId).Select(x => (int?)x.Id).SingleOrDefaultAsync();
    }

    private async Task<int> GetAttendanceRequestDaysAsync()
    {
        var row = await db.Set<PortalSetting>().AsNoTracking().SingleOrDefaultAsync(x => x.Key == "AttendanceRequestDays");
        return row != null && int.TryParse(row.Value, out var days) && days > 0
            ? days
            : config.GetValue("Academic:AttendanceRequestDays", 14);
    }

    public static DateTimeOffset CurrentVietnamTime() => DateTimeOffset.UtcNow.ToOffset(VietnamUtcOffset);

    public async Task<AcademicPortal> Read(
        ClaimsPrincipal user,
        DateOnly? week,
        int? term,
        int? section,
        int? instructor,
        int? student,
        string? status,
        int? course = null)
    {
        var staff = await Staff(user);
        var teacher = user.IsInRole("Instructor");
        var learner = user.IsInRole("Student");
        if (!staff && !teacher && !learner) throw new UnauthorizedAccessException();

        var me = await Profile(user, teacher);
        var sections = Rows<ClassSection>();
        var roster = Rows<SectionEnrollment>();
        var assignments = CurrentAssignments;
        var own = learner
            ? roster.Where(x => x.StudentId == me && x.Status != SectionEnrollmentStatus.Dropped)
                .Select(x => x.ClassSectionId)
            : null;
        var subSectionIds = teacher && me.HasValue
            ? Rows<ClassSession>().Where(x => x.SubstituteInstructorId == me.Value).Select(x => x.SectionId)
            : null;

        if (!staff)
        {
            sections = teacher
                ? sections.Where(x => me != null && (assignments.Any(a => a.ClassSectionId == x.Id && a.InstructorId == me)
                    || subSectionIds!.Contains(x.Id)))
                : sections.Where(x => own!.Contains(x.Id));
        }
        if (term.HasValue) sections = sections.Where(x => x.TermId == term);
        if (course.HasValue) sections = sections.Where(x => x.CourseId == course);
        if (section.HasValue) sections = sections.Where(x => x.Id == section);
        if (instructor.HasValue) sections = sections.Where(x => assignments.Any(a => a.ClassSectionId == x.Id && a.InstructorId == instructor));
        if (student.HasValue) sections = sections.Where(x => roster.Any(r => r.ClassSectionId == x.Id && r.StudentId == student));
        if (status == "locked" || status == "open") sections = sections.Where(x => x.Locked == (status == "locked"));

        var list = await ProjectSections(sections.OrderBy(x => x.SectionCode)).ToListAsync();
        var ids = list.Select(x => x.Id).ToList();
        var userId = int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var day = week ?? AcademicCalendar.Today;

        var m = new AcademicPortal
        {
            Staff = staff,
            Teacher = teacher,
            MyStudentId = learner ? me : null,
            MyInstructorId = teacher ? me : null,
            Sections = list,
            Week = AcademicCalendar.StartOfWeek(day),
            AttendanceRequestDays = await GetAttendanceRequestDaysAsync()
        };

        m.Roster = await roster.Where(x => ids.Contains(x.ClassSectionId) && (!learner || x.StudentId == me) && (student == null || x.StudentId == student)).ToListAsync();
        var studentIds = m.Roster.Select(x => x.StudentId).ToList();
        m.Students = await Rows<Student>().Where(x => staff || studentIds.Contains(x.Id)).ToListAsync();
        m.CurrentAssignments = await assignments.Where(x => ids.Contains(x.ClassSectionId)).ToListAsync();
        var courseIds = list.Select(x => x.CourseId).ToList();
        m.Sessions = await Rows<ClassSession>().Where(x => ids.Contains(x.SectionId)).OrderBy(x => x.Day).ThenBy(x => x.From).ToListAsync();
        var subTeacherIds = m.Sessions.Where(s => s.SubstituteInstructorId.HasValue).Select(s => s.SubstituteInstructorId!.Value).Distinct().ToList();
        var teacherIds = m.CurrentAssignments.Select(x => x.InstructorId).Concat(subTeacherIds).Distinct().ToList();

        m.Courses = await Rows<Course>().Where(x => staff || courseIds.Contains(x.Id)).ToListAsync();
        m.Teachers = await Rows<Instructor>().Where(x => staff || teacherIds.Contains(x.Id)).ToListAsync();
        m.Terms = await Rows<AcademicTerm>().OrderByDescending(x => x.Start).ToListAsync();
        var sessionIds = m.Sessions.Select(x => x.Id).ToList();
        var enrollmentIds = m.Roster.Select(x => x.Id).ToList();
        m.Marks = await Rows<SessionMark>().Where(x => sessionIds.Contains(x.SessionId) && enrollmentIds.Contains(x.SectionEnrollmentId)).ToListAsync();
        var examSectionIds = learner
            ? m.Roster.Where(r => r.Status == SectionEnrollmentStatus.Active).Select(r => r.ClassSectionId).Distinct().ToList()
            : ids;
        m.Exams = await Rows<Exam>().Where(x => examSectionIds.Contains(x.SectionId)).OrderBy(x => x.Starts).ToListAsync();
        m.Assessments = await Rows<Assessment>().Where(x => ids.Contains(x.SectionId)).ToListAsync();
        var assessmentIds = m.Assessments.Select(x => x.Id).ToList();
        m.Grades = await Rows<Grade>().Where(x => assessmentIds.Contains(x.AssessmentId) && enrollmentIds.Contains(x.SectionEnrollmentId)
            && (!learner || x.State == "Published")).ToListAsync();
        var teacherHandledRequestKinds = new[] { "Attendance", "Grade", "Feedback" };
        m.Requests = await Rows<AcademicRequest>().Where(x =>
            learner
                ? x.UserId == userId
                : staff
                    ? true
                    : x.UserId == userId || (ids.Contains(x.SectionId) && Enumerable.Contains(teacherHandledRequestKinds, x.Kind)))
            .OrderByDescending(x => x.Id).ToListAsync();
        if (!learner) m.History = await Rows<AcademicChange>().Where(x => ids.Contains(x.SectionId)).OrderByDescending(x => x.Id).Take(200).ToListAsync();
        if (learner && me != null)
        {
            m.RequestOptions = await ProjectSections(Rows<ClassSection>().Where(
                x => !x.Locked && !db.Set<AcademicTerm>().Any(t => t.Id == x.TermId && t.Closed))).ToListAsync();
            var optCourseIds = m.RequestOptions.Select(x => x.CourseId).Distinct().ToList();
            var missingCourses = await Rows<Course>().Where(c => optCourseIds.Contains(c.Id) && !courseIds.Contains(c.Id)).ToListAsync();
            if (missingCourses.Count > 0) m.Courses.AddRange(missingCourses);
        }

        return m;
    }

    public async Task Apply(ClaimsPrincipal user, AcademicCommand command, CancellationToken cancellationToken = default)
    {
        var outcome = await SqliteWriteTransaction.ExecuteAsync(db, ct => ApplyCore(user, command, ct), cancellationToken);
        if (notifications is null)
        {
            return;
        }

        switch (command.Action)
        {
            case "enroll":
                await notifications.NotifyEnrollmentAsync(outcome.SectionId, command.StudentId, command.Note, cancellationToken);
                break;
            case "attendance":
                await notifications.NotifyAttendanceAsync(outcome.SectionId, command.SessionId, command.StudentId, command.Status, command.Note, outcome.AttendanceWasEdit, cancellationToken);
                break;
            case "publish":
                await notifications.NotifyGradesPublishedAsync(outcome.SectionId, command.StudentId, cancellationToken);
                break;
            case "exam":
                await notifications.NotifyExamScheduledAsync(outcome.SectionId, command.Start, command.From, command.Until, command.Room, command.Note, cancellationToken);
                break;
            case "cancel_session":
                await notifications.NotifySessionStatusChangedAsync(outcome.SectionId, command.SessionId, outcome.NextSessionStatus ?? ClassSessionStatus.Cancelled, command.Note, cancellationToken);
                break;
            case "reschedule_session":
            case "substitute_session":
                await notifications.NotifySessionStatusChangedAsync(outcome.SectionId, command.SessionId, ClassSessionStatus.Scheduled, outcome.DetailSummary ?? command.Note, cancellationToken);
                break;
            case "request":
                await notifications.NotifyAcademicRequestCreatedAsync(outcome.SectionId, outcome.ActorId, command.Status, outcome.DetailSummary ?? command.Note, cancellationToken);
                break;
            case "reply":
            case "approve":
            case "reject":
                await notifications.NotifyAcademicRequestUpdatedAsync(command.RequestId, command.Action, command.Note, cancellationToken);
                if (command.Action == "approve" && outcome.ApprovedEnrollmentStudentId.HasValue)
                {
                    await notifications.NotifyEnrollmentAsync(outcome.SectionId, outcome.ApprovedEnrollmentStudentId.Value, command.Note, cancellationToken);
                }
                break;
        }
    }

    public async Task<int> SaveClassAttendanceAsync(
        ClaimsPrincipal user,
        int sectionId,
        int sessionId,
        IReadOnlyDictionary<int, (string Status, string Note)> studentMarks,
        CancellationToken cancellationToken = default)
    {
        var notificationsQueue = new List<(int StudentId, string Status, string Note, bool IsEdit)>();
        var savedCount = await SqliteWriteTransaction.ExecuteAsync(db, async ct =>
        {
            var staff = await Staff(user);
            var teacher = user.IsInRole("Instructor");
            var actor = int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var me = await Profile(user, teacher);

            var section = await db.Set<ClassSection>().FindAsync([sectionId], ct);
            var term = section is null ? null : await db.Set<AcademicTerm>().FindAsync([section.TermId], ct);
            Check(section != null && term != null && !section.Locked && !term.Closed, "Lớp hoặc học kỳ đã khóa.");

            var session = await db.Set<ClassSession>().FirstOrDefaultAsync(x => x.Id == sessionId && x.SectionId == sectionId, ct);
            Check(session != null && session.Status != ClassSessionStatus.Cancelled, "Buổi học không tồn tại hoặc đã bị hủy.");

            var assignedInstructor = await CurrentAssignments
                .Where(x => x.ClassSectionId == sectionId)
                .Select(x => (int?)x.InstructorId)
                .SingleOrDefaultAsync(ct);

            var isAssignedOrSubstitute = teacher && me.HasValue &&
                (assignedInstructor == me.Value || session!.SubstituteInstructorId == me.Value);
            if (!staff && !isAssignedOrSubstitute)
                throw new UnauthorizedAccessException();

            if (!staff)
            {
                EnforceLiveAttendanceWindow(session!);
            }

            var enrollments = await db.Set<SectionEnrollment>()
                .Where(e => e.ClassSectionId == sectionId && e.Status == SectionEnrollmentStatus.Active)
                .ToDictionaryAsync(e => e.StudentId, ct);

            var existingMarks = await db.Set<SessionMark>()
                .Where(m => m.SessionId == sessionId)
                .ToDictionaryAsync(m => m.SectionEnrollmentId, ct);

            var validStatuses = new[] { "Present", "Late", "Absent", "Excused" };
            var count = 0;
            foreach (var (studentId, (status, note)) in studentMarks)
            {
                if (!enrollments.TryGetValue(studentId, out var enrollment)) continue;
                if (!validStatuses.Contains(status)) continue;

                var trimmedNote = (note ?? string.Empty).Trim();
                if (existingMarks.TryGetValue(enrollment.Id, out var mark))
                {
                    if (mark.Status == status && mark.Note == trimmedNote) continue;
                    mark.Status = status;
                    mark.Note = trimmedNote;
                    mark.ActorId = actor;
                    mark.Updated = DateTime.UtcNow;
                    notificationsQueue.Add((studentId, status, trimmedNote, true));
                }
                else
                {
                    db.Add(new SessionMark
                    {
                        SessionId = sessionId,
                        StudentId = studentId,
                        SectionEnrollmentId = enrollment.Id,
                        Status = status,
                        Note = trimmedNote,
                        ActorId = actor,
                        Updated = DateTime.UtcNow
                    });
                    notificationsQueue.Add((studentId, status, trimmedNote, false));
                }
                count++;
            }

            if (count > 0)
            {
                db.Add(new AcademicChange
                {
                    SectionId = sectionId,
                    ActorId = actor,
                    Action = "attendance",
                    Detail = $"Điểm danh buổi {session!.Day:dd/MM/yyyy} ({session.From:HH:mm}–{session.Until:HH:mm}): cập nhật {count} sinh viên.",
                    Created = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
            }

            return count;
        }, cancellationToken);

        if (notifications is not null)
        {
            foreach (var item in notificationsQueue)
            {
                await notifications.NotifyAttendanceAsync(sectionId, sessionId, item.StudentId, item.Status, item.Note, item.IsEdit, cancellationToken);
            }
        }

        return savedCount;
    }

    public static void EnforceLiveAttendanceWindow(ClassSession session)
    {
        var vnNow = CurrentVietnamTime();
        var today = DateOnly.FromDateTime(vnNow.DateTime);
        var nowTime = TimeOnly.FromDateTime(vnNow.DateTime);

        if (session.Day > today || (session.Day == today && nowTime < session.From))
        {
            throw new ArgumentException(
                $"Chưa tới giờ điểm danh! Buổi học bắt đầu lúc {session.From:HH:mm} ngày {session.Day:dd/MM/yyyy} (hiện tại {nowTime:HH:mm} ngày {today:dd/MM/yyyy}).");
        }

        if (session.Day < today || (session.Day == today && nowTime > session.Until))
        {
            throw new ArgumentException(
                $"Đã hết giờ điểm danh! Buổi học đã kết thúc lúc {session.Until:HH:mm} ngày {session.Day:dd/MM/yyyy}. Không thể điểm danh sau khi hết giờ.");
        }
    }

    private sealed record ApplyOutcome(
        int SectionId,
        int ActorId,
        bool AttendanceWasEdit = false,
        string? NextSessionStatus = null,
        int? ApprovedEnrollmentStudentId = null,
        string? DetailSummary = null);

    private async Task<ApplyOutcome> ApplyCore(ClaimsPrincipal user, AcademicCommand c, CancellationToken cancellationToken)
    {
        var staff = await Staff(user);
        var teacher = user.IsInRole("Instructor");
        var learner = user.IsInRole("Student");
        var actor = int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var me = await Profile(user, teacher);
        var s = await db.Set<ClassSection>().FindAsync([c.SectionId], cancellationToken);
        var term = s == null ? null : await db.Set<AcademicTerm>().FindAsync([s.TermId], cancellationToken);
        var assignedInstructor = s is null ? null : await CurrentAssignments.Where(x => x.ClassSectionId == s.Id)
            .Select(x => (int?)x.InstructorId).SingleOrDefaultAsync(cancellationToken);

        void Require(bool ok) { if (!ok) throw new UnauthorizedAccessException(); }
        void Office() => Require(staff && user.IsInRole(UserRoles.Admin));
        void AuditClass(string action, int sectionId, string detailText) => db.Add(new AuditLog
        {
            ActorUserId = actor,
            Action = action,
            EntityType = nameof(ClassSection),
            EntityId = sectionId,
            Reason = c.Note,
            Detail = detailText,
            CreatedAtUtc = DateTime.UtcNow
        });
        void Open() { Check(s != null && term != null && !s.Locked && !term.Closed, "Lớp hoặc học kỳ đã khóa, hoặc chưa chọn lớp."); }
        void Teaching() { Open(); Require(staff || (teacher && me.HasValue && assignedInstructor == me)); }
        void TeacherGradingOnly() { Open(); Require(teacher && me.HasValue && assignedInstructor == me); }

        var activeEnrollments = db.Set<SectionEnrollment>().Where(x => x.Status == SectionEnrollmentStatus.Active);
        async Task<SectionEnrollment> ActiveEnrollment(int studentId)
        {
            return await activeEnrollments.SingleOrDefaultAsync(
                x => x.ClassSectionId == c.SectionId && x.StudentId == studentId, cancellationToken)
                ?? throw new ArgumentException("Sinh viên chưa có ghi danh đang hoạt động trong lớp.");
        }

        async Task Enroll(int id, string? overrideNote = null)
        {
            Open();
            var section = s!;
            if (section.Status is not (ClassSectionStatus.Planned or ClassSectionStatus.Open) &&
                !(section.Status == ClassSectionStatus.InProgress && section.AllowLateEnrollment && !string.IsNullOrWhiteSpace(overrideNote ?? c.Note)))
            {
                throw new EnrollmentConflictException("Lớp không nhận ghi danh hoặc cần lý do ghi danh muộn.");
            }

            if (!await db.Students.AnyAsync(x => x.Id == id && x.Status == StudentStatus.Active, cancellationToken))
            {
                throw new EnrollmentConflictException("Sinh viên không có trạng thái đang học.");
            }

            // Progression checks: exempt already-passed courses; block upper-level / accelerated enrollment if student has unresolved failed courses!
            if (progression is not null)
            {
                var report = await progression.GetStudentReportAsync(id, cancellationToken);
                if (report is not null)
                {
                    if (report.PassedCourses.Any(p => p.CourseId == section.CourseId))
                    {
                        throw new EnrollmentConflictException("Sinh viên đã đạt (Pass >= 5.0) môn này ở kỳ trước nên được miễn học lại.");
                    }

                    if (report.UnresolvedFailedCourses.Count > 0)
                    {
                        var failedCourseIds = report.UnresolvedFailedCourses.Select(f => f.CourseId).ToHashSet();
                        var targetSemester = await db.Set<ProgramCourse>().AsNoTracking()
                            .Where(pc => pc.CourseId == section.CourseId)
                            .Select(pc => (int?)pc.SemesterNo)
                            .MinAsync(cancellationToken) ?? 1;
                        var minFailedSemester = report.UnresolvedFailedCourses.Min(f => f.SemesterNo);
                        var isAccelerated = !string.IsNullOrWhiteSpace(overrideNote ?? c.Note)
                            && (overrideNote ?? c.Note).Contains("Học vượt", StringComparison.OrdinalIgnoreCase);

                        if (isAccelerated || (!failedCourseIds.Contains(section.CourseId) && targetSemester > minFailedSemester))
                        {
                            var failCodes = string.Join(", ", report.UnresolvedFailedCourses.Select(f => f.CourseCode));
                            throw new EnrollmentConflictException(
                                $"Sinh viên chưa đạt môn ({failCodes}) nên chưa được duyệt lên lớp trên hoặc học vượt. Chỉ được xếp học lại môn chưa đạt cùng lớp dưới.");
                        }
                    }
                }
            }

            var studentRoster = activeEnrollments.Where(x => x.StudentId == id);
            if (await studentRoster.AnyAsync(x => x.CourseId == section.CourseId && x.TermId == section.TermId, cancellationToken))
            {
                throw new EnrollmentConflictException("Sinh viên đã ghi danh môn này trong học kỳ.");
            }
            if (await activeEnrollments.CountAsync(x => x.ClassSectionId == section.Id, cancellationToken) >= section.Capacity)
            {
                throw new EnrollmentConflictException("Lớp đã đủ sĩ số tối đa.");
            }
            if (section.CohortId.HasValue)
            {
                var activeOpenCohortData = await (
                    from e in studentRoster
                    join cs in db.Set<ClassSection>() on e.ClassSectionId equals cs.Id
                    where !cs.Locked && cs.CohortId != null
                    select new { CohortId = cs.CohortId!.Value, cs.TermId }
                ).Distinct().ToListAsync(cancellationToken);

                var existingCohortIds = activeOpenCohortData.Select(x => x.CohortId).Distinct().ToHashSet();
                if (!existingCohortIds.Contains(section.CohortId.Value))
                {
                    if (existingCohortIds.Count >= 2)
                    {
                        throw new EnrollmentConflictException("Mỗi sinh viên chỉ được học tối đa 2 lớp cùng lúc (1 lớp chính quy + tối đa 1 lớp học vượt hoặc học lại khác kỳ không trùng lịch).");
                    }

                    if (existingCohortIds.Count == 1)
                    {
                        var noteText = overrideNote ?? c.Note ?? string.Empty;
                        var isRetakeOrAcceleratedNote = noteText.Contains("Học lại", StringComparison.OrdinalIgnoreCase)
                            || noteText.Contains("Học vượt", StringComparison.OrdinalIgnoreCase)
                            || noteText.Contains("ghép", StringComparison.OrdinalIgnoreCase)
                            || noteText.Contains("chuyển", StringComparison.OrdinalIgnoreCase);

                        var existingCohortId = existingCohortIds.First();
                        var existingSem = await db.Set<CohortTerm>().AsNoTracking()
                            .Where(ct => ct.CohortId == existingCohortId)
                            .OrderByDescending(ct => ct.SemesterNo)
                            .Select(ct => (int?)ct.SemesterNo)
                            .FirstOrDefaultAsync(cancellationToken) ?? 1;
                        var targetSem = await db.Set<CohortTerm>().AsNoTracking()
                            .Where(ct => ct.CohortId == section.CohortId.Value)
                            .OrderByDescending(ct => ct.SemesterNo)
                            .Select(ct => (int?)ct.SemesterNo)
                            .FirstOrDefaultAsync(cancellationToken) ?? 1;

                        if (targetSem == existingSem && !isRetakeOrAcceleratedNote)
                        {
                            throw new EnrollmentConflictException("Sinh viên bình thường chỉ học 1 lớp chính quy trong cùng học kỳ. Chỉ sinh viên học vượt (2 kỳ cùng lúc) hoặc học lại môn chưa đạt (không trùng lịch) mới được xếp học 2 lớp.");
                        }
                    }
                }
            }
            var classes = studentRoster.Select(x => x.ClassSectionId);
            var sessions = db.Set<ClassSession>().Where(x => x.Status == ClassSessionStatus.Scheduled);
            if (await sessions.AnyAsync(a => a.SectionId == section.Id && sessions.Any(b =>
                classes.Contains(b.SectionId) && a.Day == b.Day && a.From < b.Until && b.From < a.Until), cancellationToken))
            {
                throw new EnrollmentConflictException("Sinh viên bị trùng khung giờ học với một lớp khác (học sinh có thể học nhiều lớp trong ngày nhưng không thể học 2 lớp cùng lúc).");
            }

            db.Add(new SectionEnrollment
            {
                ClassSectionId = section.Id,
                CourseId = section.CourseId,
                TermId = section.TermId,
                StudentId = id,
                Created = DateTime.UtcNow,
                Notes = overrideNote ?? c.Note,
                Status = SectionEnrollmentStatus.Active
            });
            AuditClass("Enroll", section.Id, $"Sinh viên {id}");
        }

        string detail = c.Note;
        var attendanceWasEdit = false;
        string? nextSessionStatus = null;
        int? approvedEnrollmentStudentId = null;

        switch (c.Action)
        {
            case "term":
                Office();
                Check(c.Name.Trim().Length > 0 && c.Start > DateOnly.MinValue && c.End >= c.Start, "Kiểm tra tên và thời gian học kỳ.");
                db.Add(new AcademicTerm { Name = c.Name.Trim(), Start = c.Start, End = c.End });
                break;

            case "section":
                Office();
                Check(!string.IsNullOrWhiteSpace(c.Name) && c.Number > 0
                    && await db.Courses.AnyAsync(x => x.Id == c.CourseId, cancellationToken)
                    && await db.Instructors.AnyAsync(x => x.Id == c.InstructorId, cancellationToken)
                    && await db.Set<AcademicTerm>().AnyAsync(x => x.Id == c.TermId && !x.Closed, cancellationToken),
                    "Kiểm tra mã lớp, môn học, học kỳ, giảng viên và sĩ số.");
                s = new ClassSection { SectionCode = c.Name.Trim(), TermId = c.TermId, CourseId = c.CourseId, Capacity = c.Number, Status = ClassSectionStatus.Open };
                db.Add(s);
                await db.SaveChangesAsync(cancellationToken);
                db.Add(new TeachingAssignment
                {
                    ClassSectionId = s.Id,
                    InstructorId = c.InstructorId,
                    StartedAt = DateTime.UtcNow,
                    AssignedByUserId = actor,
                    Reason = c.Note
                });
                AuditClass("AssignPrimaryInstructor", s.Id, $"Giảng viên {c.InstructorId}");
                break;

            case "enroll":
            {
                Office();
                await Enroll(c.StudentId);
                var stLabel = await db.Students.AsNoTracking()
                    .Where(st => st.Id == c.StudentId)
                    .Select(st => st.StudentCode + " — " + st.FullName)
                    .FirstOrDefaultAsync(cancellationToken) ?? $"Sinh viên #{c.StudentId}";
                detail = string.IsNullOrWhiteSpace(c.Note)
                    ? $"Xếp lớp cho {stLabel}"
                    : $"Xếp lớp cho {stLabel} ({c.Note.Trim()})";
                break;
            }

            case "capacity":
                Office();
                Open();
                Check(c.Number > 0, "Sức chứa phải lớn hơn 0.");
                if (await activeEnrollments.CountAsync(x => x.ClassSectionId == c.SectionId, cancellationToken) > c.Number)
                {
                    throw new EnrollmentConflictException("Sức chứa thấp hơn sĩ số hiện tại.");
                }
                detail = $"Sức chứa {s!.Capacity} → {c.Number}. {c.Note}";
                s.Capacity = c.Number;
                AuditClass("ChangeCapacity", s.Id, detail);
                break;

            case "lock":
                Office();
                Open();
                s!.Locked = true;
                break;

            case "unlock":
                Office();
                Check(s != null && term != null && !term.Closed && s.Locked, "Chỉ mở khóa lớp đang khóa trong học kỳ còn mở.");
                Check(c.Note.Trim().Length > 0, "Nhập lý do mở khóa lớp.");
                s!.Locked = false;
                break;

            case "close":
                Office();
                var closing = await db.Set<AcademicTerm>().FindAsync([c.TermId], cancellationToken);
                Check(closing != null, "Chọn học kỳ.");
                closing!.Closed = true;
                break;

            case "setting":
                Office();
                Check(c.Number is >= 1 and <= 90, "Thời hạn gửi yêu cầu điểm danh phải từ 1 đến 90 ngày.");
                var setting = await db.Set<PortalSetting>().FindAsync(["AttendanceRequestDays"], cancellationToken);
                if (setting == null) db.Add(new PortalSetting { Key = "AttendanceRequestDays", Value = c.Number.ToString() });
                else setting.Value = c.Number.ToString();
                detail = $"Thời hạn yêu cầu điểm danh: {c.Number} ngày";
                break;

            case "cancel_session":
                Office();
                Open();
                var targetSession = await db.Set<ClassSession>().FindAsync([c.SessionId], cancellationToken);
                Check(targetSession != null && targetSession.SectionId == s!.Id, "Không tìm thấy buổi học trong lớp.");
                Check(c.Note.Trim().Length > 0, "Nhập lý do thay đổi trạng thái buổi học.");
                Check(targetSession!.Status != ClassSessionStatus.Historical, "Buổi lịch sử không có giờ hoặc phòng để khôi phục.");
                var nextStatus = c.Status is ClassSessionStatus.Scheduled or "Đã xếp" ? ClassSessionStatus.Scheduled : ClassSessionStatus.Cancelled;
                if (nextStatus == ClassSessionStatus.Scheduled && targetSession.Status == ClassSessionStatus.Cancelled)
                {
                    var effInstructor = targetSession.SubstituteInstructorId ?? assignedInstructor;
                    await CheckScheduleAvailable(s!.Id, effInstructor, targetSession.RoomId!.Value, [targetSession.Day],
                        targetSession.From, targetSession.Until, targetSession.Id, cancellationToken);
                }
                var changeKind = nextStatus == ClassSessionStatus.Scheduled
                    ? ClassSessionChangeType.Normal
                    : c.ChangeType is ClassSessionChangeType.Holiday or ClassSessionChangeType.Emergency
                        ? c.ChangeType
                        : ClassSessionChangeType.Emergency;
                detail = $"Buổi {targetSession!.Id} ({targetSession.Day:dd/MM/yyyy}): {targetSession.Status} → {nextStatus} ({changeKind}). {c.Note}";
                nextSessionStatus = nextStatus;
                targetSession.Status = nextStatus;
                targetSession.ChangeType = changeKind;
                targetSession.ChangeReason = c.Note.Trim();
                break;

            case "substitute_session":
                Office();
                Open();
                var subSession = await db.Set<ClassSession>().FindAsync([c.SessionId], cancellationToken);
                Check(subSession != null && subSession.SectionId == s!.Id && subSession.Status == ClassSessionStatus.Scheduled, "Chọn buổi học đang xếp lịch trong lớp.");
                Check(c.InstructorId > 0 && await db.Instructors.AnyAsync(i => i.Id == c.InstructorId, cancellationToken), "Chọn giảng viên dạy thay hợp lệ.");
                Check(c.InstructorId != assignedInstructor, "Giảng viên dạy thay cần khác giảng viên chính của lớp.");
                Check(c.Note.Trim().Length > 0, "Nhập lý do phân công dạy thay.");
                await CheckInstructorAvailableAsync(c.InstructorId, subSession!.Day, subSession.From, subSession.Until, subSession.Id, cancellationToken);
                subSession.SubstituteInstructorId = c.InstructorId;
                subSession.ChangeType = ClassSessionChangeType.Substitute;
                subSession.ChangeReason = c.Note.Trim();
                var subInst = await db.Instructors.AsNoTracking().FirstAsync(i => i.Id == c.InstructorId, cancellationToken);
                detail = $"Dạy thay buổi {subSession.Day:dd/MM/yyyy} ({subSession.From:HH:mm}–{subSession.Until:HH:mm}): {subInst.FullName}. Lý do: {c.Note.Trim()}";
                break;

            case "reschedule_session":
                Teaching();
                var moveSession = await db.Set<ClassSession>().FindAsync([c.SessionId], cancellationToken);
                Check(moveSession != null && moveSession.SectionId == s!.Id && moveSession.Status != ClassSessionStatus.Historical, "Không tìm thấy buổi học để đổi lịch.");
                Check(c.Start >= term!.Start && c.Start <= term.End && c.From < c.Until && !string.IsNullOrWhiteSpace(c.Room), "Kiểm tra ngày mới, khung giờ 24h và phòng học.");
                Check(c.Note.Trim().Length > 0, "Nhập lý do đổi lịch buổi học.");
                var moveRoomCode = c.Room.Trim().ToUpperInvariant();
                var moveRoom = await db.Set<Room>().SingleOrDefaultAsync(x => x.Code == moveRoomCode, cancellationToken);
                if (moveRoom is null)
                {
                    moveRoom = new Room { Code = moveRoomCode };
                    db.Add(moveRoom);
                    await db.SaveChangesAsync(cancellationToken);
                }
                var effectiveTeacher = moveSession!.SubstituteInstructorId ?? assignedInstructor;
                await CheckScheduleAvailable(s!.Id, effectiveTeacher, moveRoom.Id, [c.Start], c.From, c.Until, moveSession.Id, cancellationToken);
                var oldDesc = $"{moveSession.Day:dd/MM/yyyy} {moveSession.From:HH:mm}–{moveSession.Until:HH:mm} ({moveSession.Room})";
                moveSession.Day = c.Start;
                moveSession.From = c.From;
                moveSession.Until = c.Until;
                moveSession.RoomId = moveRoom.Id;
                moveSession.Room = moveRoom.Code;
                moveSession.Status = ClassSessionStatus.Scheduled;
                moveSession.ChangeType = ClassSessionChangeType.Rescheduled;
                moveSession.ChangeReason = c.Note.Trim();
                detail = $"Đổi lịch buổi học: {oldDesc} → {c.Start:dd/MM/yyyy} {c.From:HH:mm}–{c.Until:HH:mm} ({moveRoom.Code}). Lý do: {c.Note.Trim()}";
                break;

            case "schedule":
                Office();
                Open();
                Check(c.Number is >= 0 and <= 6 && c.Start >= term!.Start && c.End <= term.End && c.End >= c.Start
                    && c.End.DayNumber - c.Start.DayNumber <= 370 && c.From < c.Until && !string.IsNullOrWhiteSpace(c.Room),
                    "Kiểm tra ngày, giờ (24h), phòng và học kỳ.");
                var roomCode = c.Room.Trim().ToUpperInvariant();
                var room = await db.Set<Room>().SingleOrDefaultAsync(x => x.Code == roomCode, cancellationToken);
                if (room is null)
                {
                    room = new Room { Code = roomCode };
                    db.Add(room);
                    await db.SaveChangesAsync(cancellationToken);
                }
                var dates = Enumerable.Range(c.Start.DayNumber, c.End.DayNumber - c.Start.DayNumber + 1)
                    .Select(DateOnly.FromDayNumber).Where(d => (int)d.DayOfWeek == c.Number).ToList();
                Check(dates.Count > 0, "Không có buổi trong khoảng đã chọn.");
                await CheckScheduleAvailable(s!.Id, assignedInstructor, room.Id, dates, c.From, c.Until, null, cancellationToken);
                var schedule = new Schedule { SectionId = s.Id, Weekday = c.Number, Start = c.Start, End = c.End, From = c.From, Until = c.Until, Room = room.Code, RoomId = room.Id };
                db.Add(schedule);
                await db.SaveChangesAsync(cancellationToken);
                foreach (var day in dates)
                    db.Add(new ClassSession { SectionId = s.Id, ScheduleId = schedule.Id, Day = day, From = c.From, Until = c.Until, Room = room.Code, RoomId = room.Id, Status = ClassSessionStatus.Scheduled });
                break;

            case "exam":
                Office();
                Open();
                Check(c.Start >= term!.Start && c.Start <= term.End && c.From < c.Until && c.Room.Trim().Length > 0, "Kiểm tra ngày, giờ (24h) và phòng thi.");
                db.Add(new Exam { SectionId = s!.Id, Starts = c.Start.ToDateTime(c.From), Ends = c.Start.ToDateTime(c.Until), Room = c.Room.Trim(), Note = c.Note });
                break;

            case "attendance":
            {
                Open();
                var attSession = await db.Set<ClassSession>().FirstOrDefaultAsync(x => x.Id == c.SessionId && x.SectionId == s!.Id
                    && x.Status != ClassSessionStatus.Cancelled, cancellationToken);
                Check(attSession != null, "Buổi học không khả dụng trong lớp.");
                var canTeachSession = staff || (teacher && me.HasValue && (assignedInstructor == me.Value || attSession!.SubstituteInstructorId == me.Value));
                Require(canTeachSession);
                if (!staff)
                {
                    EnforceLiveAttendanceWindow(attSession!);
                }
                var attending = await ActiveEnrollment(c.StudentId);
                Check(new[] { "Present", "Late", "Absent", "Excused" }.Contains(c.Status), "Trạng thái không hợp lệ.");
                var mark = await db.Set<SessionMark>().SingleOrDefaultAsync(x => x.SessionId == c.SessionId && x.SectionEnrollmentId == attending.Id, cancellationToken);
                if (mark == null)
                {
                    mark = new SessionMark { SessionId = c.SessionId, StudentId = c.StudentId, SectionEnrollmentId = attending.Id };
                    db.Add(mark);
                }
                else
                {
                    attendanceWasEdit = true;
                    Check(c.Note.Trim().Length > 0, "Nhập lý do sửa.");
                }
                detail = $"Buổi {c.SessionId}, SV {c.StudentId}: {mark.Status} → {c.Status}. {c.Note}";
                mark.Status = c.Status;
                mark.Note = c.Note;
                mark.ActorId = actor;
                mark.Updated = DateTime.UtcNow;
                break;
            }

            case "assessment":
                // Teacher-only grading!
                TeacherGradingOnly();
                Check(c.Number is > 0 and <= 100 && c.Name.Trim().Length > 0
                    && (await db.Set<Assessment>().Where(x => x.SectionId == s!.Id).SumAsync(x => x.Weight, cancellationToken)) + c.Number <= 100,
                    "Tổng trọng số tối đa 100%.");
                db.Add(new Assessment { SectionId = s!.Id, Name = c.Name.Trim(), Weight = c.Number });
                break;

            case "grade":
                // Teacher-only grading!
                TeacherGradingOnly();
                var grading = await ActiveEnrollment(c.StudentId);
                Check(double.IsFinite(c.Score) && c.Score is >= 0 and <= 10
                    && await db.Set<Assessment>().AnyAsync(x => x.Id == c.AssessmentId && x.SectionId == s!.Id, cancellationToken),
                    "Kiểm tra sinh viên, đầu điểm và điểm 0–10.");
                var g = await db.Set<Grade>().SingleOrDefaultAsync(x => x.AssessmentId == c.AssessmentId && x.SectionEnrollmentId == grading.Id, cancellationToken);
                if (g == null)
                {
                    g = new Grade { AssessmentId = c.AssessmentId, StudentId = c.StudentId, SectionEnrollmentId = grading.Id };
                    db.Add(g);
                }
                else if (g.State != "Draft")
                {
                    Check(c.Note.Trim().Length > 0, "Đính chính điểm đã nộp/công bố cần nhập lý do.");
                }
                detail = $"SV {c.StudentId}, đầu điểm {c.AssessmentId}: {g.Score} → {c.Score}. {c.Note}";
                g.Feedback = c.Note;
                g.Score = c.Score;
                g.State = "Draft";
                break;

            case "submit":
            case "publish":
                // Teacher-only submits & publishes grades for their own class!
                TeacherGradingOnly();
                var components = await db.Set<Assessment>().Where(x => x.SectionId == s!.Id).ToListAsync(cancellationToken);
                var keys = components.Select(x => x.Id).ToList();
                var publishing = await ActiveEnrollment(c.StudentId);
                var scores = await db.Set<Grade>().Where(x => keys.Contains(x.AssessmentId) && x.SectionEnrollmentId == publishing.Id).ToListAsync(cancellationToken);
                Check(components.Sum(x => x.Weight) == 100 && scores.Count == components.Count, "Thiếu điểm hoặc tổng trọng số chưa đủ 100%.");
                foreach (var score in scores) score.State = c.Action == "publish" ? "Published" : "Submitted";
                detail = $"Giảng viên {(c.Action == "publish" ? "chốt & công bố" : "gửi")} điểm SV {c.StudentId}";
                break;

            case "request":
            {
                Require((learner && me != null) || (teacher && me != null && assignedInstructor == me));
                Open();
                Check(c.Note.Trim().Length > 0, "Nhập lý do chi tiết.");
                var allowedStudentKinds = new[] { "Enrollment", "Accelerated", "Attendance", "Grade", "Transfer", "Feedback", "Other" };
                Check(teacher ? c.Status == "Schedule" : allowedStudentKinds.Contains(c.Status), "Loại yêu cầu không hợp lệ.");

                if (learner && c.Status is "Attendance" or "Grade")
                {
                    Check(await db.Set<SectionEnrollment>().AnyAsync(x => x.ClassSectionId == s!.Id && x.StudentId == me, cancellationToken), "Bạn không thuộc lớp này.");
                }

                if (learner && c.Status == "Accelerated" && progression is not null)
                {
                    var report = await progression.GetStudentReportAsync(me!.Value, cancellationToken);
                    Check(report == null || report.UnresolvedFailedCourses.Count == 0,
                        "Bạn còn môn chưa đạt (< 5.0) nên chưa thể đăng ký học vượt. Hãy hoàn thành môn học lại trước.");
                    Check(report == null || !report.PassedCourses.Any(p => p.CourseId == s!.CourseId),
                        "Bạn đã đạt môn học này rồi, không cần đăng ký học vượt.");
                }

                if (c.Status == "Attendance")
                {
                    var session = await db.Set<ClassSession>().FindAsync([c.SessionId], cancellationToken);
                    var maxDays = await GetAttendanceRequestDaysAsync();
                    var today = AcademicCalendar.Today;
                    Check(session?.SectionId == s!.Id && session.Day <= today && today.DayNumber - session.Day.DayNumber <= maxDays,
                        $"Buổi học ngoài thời hạn yêu cầu ({maxDays} ngày).");
                }

                var finalReason = c.Note.Trim();
                if (c.Status == "Other")
                {
                    Check(!string.IsNullOrWhiteSpace(c.OtherKind), "Vui lòng nhập tên yêu cầu khác của bạn.");
                    finalReason = $"[{c.OtherKind.Trim()}] {finalReason}";
                }

                detail = finalReason;
                db.Add(new AcademicRequest
                {
                    SectionId = s!.Id,
                    UserId = actor,
                    StudentId = learner ? me : null,
                    SessionId = c.Status == "Attendance" ? c.SessionId : null,
                    Kind = c.Status,
                    Reason = finalReason,
                    Reply = "",
                    State = "Pending"
                });
                break;
            }

            case "reply":
            case "approve":
            case "reject":
                var request = await db.Set<AcademicRequest>().FindAsync([c.RequestId], cancellationToken);
                Check(request != null && request.SectionId == s?.Id && request.State == "Pending", "Yêu cầu không còn chờ xử lý.");
                var isTeacherOwnedRequest = request!.Kind is "Attendance" or "Grade" or "Feedback";
                if (isTeacherOwnedRequest)
                {
                    if (staff)
                    {
                        throw new ArgumentException("Yêu cầu điều chỉnh điểm danh, kiểm tra điểm và phản hồi giảng dạy được chuyển trực tiếp cho Giảng viên phụ trách lớp xử lý.");
                    }
                    Teaching();
                }
                else
                {
                    if (!staff)
                    {
                        throw new ArgumentException("Yêu cầu này thuộc thẩm quyền Phòng đào tạo (Admin), giảng viên không có quyền xử lý.");
                    }
                    Office();
                }
                Check(c.Note.Trim().Length > 0, "Nhập phản hồi.");
                if (c.Action == "approve" && request.Kind is "Enrollment" or "Accelerated")
                {
                    var enrollNote = request.Kind == "Accelerated" ? $"Học vượt — {c.Note.Trim()}" : c.Note.Trim();
                    await Enroll(request.StudentId!.Value, enrollNote);
                    approvedEnrollmentStudentId = request.StudentId!.Value;
                }
                request.Reply = c.Note.Trim();
                request.State = c.Action == "reply" ? "Pending" : c.Action == "approve" ? "Approved" : "Rejected";
                detail = $"Xử lý yêu cầu #{request.Id} ({request.Kind}): {c.Note.Trim()}";
                break;

            default:
                throw new ArgumentException("Thao tác không hợp lệ.");
        }

        if (s != null) db.Add(new AcademicChange { SectionId = s.Id, ActorId = actor, Action = c.Action, Detail = detail, Created = DateTime.UtcNow });
        await db.SaveChangesAsync(cancellationToken);
        return new ApplyOutcome(s?.Id ?? 0, actor, attendanceWasEdit, nextSessionStatus, approvedEnrollmentStudentId, detail);
    }

    private async Task CheckInstructorAvailableAsync(
        int instructorId, DateOnly day, TimeOnly from, TimeOnly until, int? excludedSessionId, CancellationToken cancellationToken)
    {
        var teacherSections = CurrentAssignments.Where(x => x.InstructorId == instructorId).Select(x => x.ClassSectionId);
        var busy = await Rows<ClassSession>().AnyAsync(x =>
            x.Id != excludedSessionId
            && x.Status == ClassSessionStatus.Scheduled
            && x.Day == day
            && x.From < until && from < x.Until
            && (x.SubstituteInstructorId == instructorId || (x.SubstituteInstructorId == null && teacherSections.Contains(x.SectionId))),
            cancellationToken);
        if (busy)
        {
            throw new EnrollmentConflictException("Giảng viên đã có lịch dạy khác trong khung giờ này (1 giảng viên không thể dạy 2 lớp cùng lúc).");
        }
    }

    private async Task CheckScheduleAvailable(
        int sectionId, int? instructorId, int roomId, IReadOnlyList<DateOnly> dates,
        TimeOnly from, TimeOnly until, int? excludedSessionId, CancellationToken cancellationToken)
    {
        var active = Rows<SectionEnrollment>().Where(x => x.Status == SectionEnrollmentStatus.Active);
        var members = active.Where(x => x.ClassSectionId == sectionId).Select(x => x.StudentId);
        var studentSections = active.Where(x => members.Contains(x.StudentId)).Select(x => x.ClassSectionId);
        var teacherSections = CurrentAssignments.Where(x => x.InstructorId == instructorId).Select(x => x.ClassSectionId);
        var dateArray = dates.ToArray();

        // Notice: DIFFERENT classes in DIFFERENT rooms with DIFFERENT teachers and NON-OVERLAPPING students CAN run at the exact same time!
        var conflict = await Rows<ClassSession>().AnyAsync(x =>
            x.Id != excludedSessionId
            && x.Status == ClassSessionStatus.Scheduled
            && Enumerable.Contains(dateArray, x.Day)
            && x.From < until && from < x.Until
            && (x.RoomId == roomId
                || x.SectionId == sectionId
                || (instructorId != null && (x.SubstituteInstructorId == instructorId || (x.SubstituteInstructorId == null && teacherSections.Contains(x.SectionId))))
                || studentSections.Contains(x.SectionId)),
            cancellationToken);
        if (conflict)
        {
            throw new EnrollmentConflictException("Trùng lịch phòng, giảng viên hoặc sinh viên (nhiều lớp khác nhau được học cùng giờ, nhưng 1 giảng viên hoặc 1 sinh viên không thể học/dạy 2 lớp cùng lúc).");
        }
    }
}

public sealed class EnrollmentConflictException(string message) : Exception(message);
