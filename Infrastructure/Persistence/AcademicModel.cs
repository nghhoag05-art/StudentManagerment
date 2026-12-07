using Microsoft.EntityFrameworkCore;
using StudentManagement.Domain.Constants;
using StudentManagement.Domain.Entities;

namespace StudentManagement.Infrastructure.Persistence;

internal static class AcademicModel
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<StudyProgram>().ToTable("StudyProgram");
        model.Entity<ProgramCourse>(entity =>
        {
            entity.ToTable("ProgramCourse", table => table.HasCheckConstraint(
                "CK_ProgramCourse_SemesterNo", "[SemesterNo] > 0"));
            entity.HasIndex(x => new { x.StudyProgramId, x.CourseId }).IsUnique();
            entity.HasOne<StudyProgram>().WithMany().HasForeignKey(x => x.StudyProgramId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Intake>(entity =>
        {
            entity.ToTable("Intake");
            entity.HasOne<StudyProgram>().WithMany().HasForeignKey(x => x.StudyProgramId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Cohort>(entity =>
        {
            entity.ToTable("Cohort", table => table.HasCheckConstraint(
                "CK_Cohort_IntakeOrLegacyProgram", "[IntakeId] IS NOT NULL OR [ProgramId] IS NOT NULL"));
            entity.HasOne<Intake>().WithMany().HasForeignKey(x => x.IntakeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StudyProgram>().WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CohortMembership>(entity =>
        {
            entity.ToTable("CohortMembership", table => table.HasCheckConstraint(
                "CK_CohortMembership_Current", "([IsCurrent] = 1 AND [LeftAt] IS NULL) OR ([IsCurrent] = 0 AND [LeftAt] IS NOT NULL)"));
            entity.Property(x => x.IsCurrent).HasDefaultValue(true);
            entity.HasIndex(x => x.StudentId).IsUnique().HasFilter("[IsCurrent] = 1");
            entity.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Cohort>().WithMany().HasForeignKey(x => x.CohortId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AcademicTerm>().ToTable("AcademicTerm");
        model.Entity<CohortTerm>(entity =>
        {
            entity.ToTable("CohortTerm", table => table.HasCheckConstraint(
                "CK_CohortTerm_SemesterNo", "[SemesterNo] > 0"));
            entity.HasAlternateKey(x => new { x.CohortId, x.TermId });
            entity.HasOne<Cohort>().WithMany().HasForeignKey(x => x.CohortId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AcademicTerm>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CohortTermSection>(entity =>
        {
            entity.ToTable("CohortTermSection");
            entity.HasIndex(x => new { x.CohortId, x.CourseId, x.TermId }).IsUnique();
            entity.HasOne<ClassSection>().WithMany()
                .HasForeignKey(x => new { x.ClassSectionId, x.CourseId, x.TermId })
                .HasPrincipalKey(x => new { x.Id, x.CourseId, x.TermId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CohortTerm>().WithMany()
                .HasForeignKey(x => new { x.CohortId, x.TermId })
                .HasPrincipalKey(x => new { x.CohortId, x.TermId }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Room>(entity =>
        {
            entity.ToTable("Room", table => table.HasCheckConstraint(
                "CK_Room_NormalizedCode", "length([Code]) > 0 AND [Code] = upper(trim([Code]))"));
            entity.HasIndex(x => x.Code).IsUnique();
        });
        model.Entity<ClassSection>(entity =>
        {
            entity.ToTable("ClassSection", table =>
            {
                table.HasCheckConstraint("CK_ClassSection_Capacity", "[Capacity] > 0");
                table.HasCheckConstraint("CK_ClassSection_Status", "[Status] IN ('Planned', 'Open', 'InProgress', 'Completed', 'Cancelled')");
            });
            entity.Property(x => x.SectionCode).HasColumnName("Code").UseCollation("NOCASE");
            entity.Property(x => x.Status).HasDefaultValue(ClassSectionStatus.Planned);
            entity.Property(x => x.AllowLateEnrollment).HasDefaultValue(false);
            entity.Property(x => x.Locked).HasDefaultValue(false);
            entity.HasIndex(x => new { x.TermId, x.SectionCode }).IsUnique();
            entity.HasAlternateKey(x => new { x.Id, x.CourseId, x.TermId });
            entity.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AcademicTerm>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Cohort>().WithMany().HasForeignKey(x => x.CohortId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<TeachingAssignment>(entity =>
        {
            entity.ToTable("TeachingAssignment");
            entity.Property(x => x.Role).HasDefaultValue(TeachingAssignmentRole.Primary);
            entity.HasIndex(x => x.ClassSectionId).IsUnique().HasFilter("[EndedAt] IS NULL AND [Role] = 'Primary'");
            entity.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.ClassSectionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Instructor>().WithMany().HasForeignKey(x => x.InstructorId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.EndedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<SectionEnrollment>(entity =>
        {
            entity.ToTable("SectionEnrollment", table =>
            {
                table.HasCheckConstraint("CK_SectionEnrollment_Status", "[Status] IN ('Active', 'Dropped', 'Completed', 'Transferred')");
                table.HasCheckConstraint("CK_SectionEnrollment_EndReason",
                    "[EndReason] IN ('None', 'ClassCompleted', 'AdminDrop', 'ClassCancelled', 'StudentDeferred', 'StudentSuspended', 'Transferred')");
            });
            entity.Property(x => x.ClassSectionId).HasColumnName("SectionId");
            entity.Property(x => x.Status).HasDefaultValue(SectionEnrollmentStatus.Active);
            entity.Property(x => x.EndReason).HasDefaultValue(EnrollmentEndReason.None);
            entity.HasIndex(x => new { x.StudentId, x.CourseId, x.TermId }).IsUnique().HasFilter("[Status] = 'Active'");
            entity.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SectionEnrollment>().WithMany().HasForeignKey(x => x.FromEnrollmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ClassSection>().WithMany()
                .HasForeignKey(x => new { x.ClassSectionId, x.CourseId, x.TermId })
                .HasPrincipalKey(x => new { x.Id, x.CourseId, x.TermId }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Schedule>(entity =>
        {
            entity.ToTable("Schedule");
            entity.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ClassSession>(entity =>
        {
            entity.ToTable("ClassSession", table =>
            {
                table.HasCheckConstraint("CK_ClassSession_Status", "[Status] IN ('Scheduled', 'Cancelled', 'Historical')");
                table.HasCheckConstraint("CK_ClassSession_RoomAndTime", "[Status] = 'Historical' OR ([RoomId] IS NOT NULL AND [From] < [Until])");
            });
            entity.Property(x => x.Status).HasDefaultValue(ClassSessionStatus.Scheduled);
            entity.Property(x => x.ChangeType).HasDefaultValue(ClassSessionChangeType.Normal);
            entity.HasIndex(x => new { x.SectionId, x.Day, x.From }).IsUnique().HasFilter("[Status] = 'Scheduled'");
            entity.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Schedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Instructor>().WithMany().HasForeignKey(x => x.SubstituteInstructorId).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<SessionMark>(entity =>
        {
            entity.ToTable("SessionMark");
            entity.HasIndex(x => new { x.SessionId, x.SectionEnrollmentId }).IsUnique();
            entity.HasOne<ClassSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SectionEnrollment>().WithMany().HasForeignKey(x => x.SectionEnrollmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Exam>(entity =>
        {
            entity.ToTable("Exam");
            entity.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Assessment>(entity =>
        {
            entity.ToTable("Assessment");
            entity.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Grade>(entity =>
        {
            entity.ToTable("Grade");
            entity.HasIndex(x => new { x.AssessmentId, x.SectionEnrollmentId }).IsUnique();
            entity.HasOne<Assessment>().WithMany().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SectionEnrollment>().WithMany().HasForeignKey(x => x.SectionEnrollmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AcademicRequest>(entity =>
        {
            entity.ToTable("AcademicRequest");
            entity.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ClassSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AcademicChange>(entity =>
        {
            entity.ToTable("AcademicChange");
            entity.HasOne<ClassSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLog");
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PortalSetting>().ToTable("PortalSetting").HasKey(x => x.Key);
    }
}
