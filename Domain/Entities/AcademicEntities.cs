using StudentManagement.Domain.Constants;

namespace StudentManagement.Domain.Entities;

public sealed class StudyProgram
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class ProgramCourse
{
    public int Id { get; set; }
    public int StudyProgramId { get; set; }
    public int CourseId { get; set; }
    public int SemesterNo { get; set; }
}

public sealed class Intake
{
    public int Id { get; set; }
    public int StudyProgramId { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class Cohort
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? IntakeId { get; set; }

    // Legacy cohorts may still need an intake selected by an administrator.
    public int? ProgramId { get; set; }
}

public sealed class CohortMembership
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public int CohortId { get; set; }
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }
    public string? Reason { get; set; }
    public bool IsCurrent { get; set; } = true;
}

public sealed class AcademicTerm
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public bool Closed { get; set; }
}

public sealed class CohortTerm
{
    public int Id { get; set; }
    public int CohortId { get; set; }
    public int TermId { get; set; }
    public int SemesterNo { get; set; }
}

public sealed class CohortTermSection
{
    public int Id { get; set; }
    public int CohortId { get; set; }
    public int CourseId { get; set; }
    public int TermId { get; set; }
    public int ClassSectionId { get; set; }
}

public sealed class Room
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
}

public sealed class ClassSection
{
    public int Id { get; set; }
    public string SectionCode { get; set; } = string.Empty;
    public int CourseId { get; set; }
    public int TermId { get; set; }
    public int? CohortId { get; set; }
    public int Capacity { get; set; }
    public bool Locked { get; set; }
    public string Status { get; set; } = ClassSectionStatus.Planned;
    public bool AllowLateEnrollment { get; set; }
}

public sealed class TeachingAssignment
{
    public int Id { get; set; }
    public int ClassSectionId { get; set; }
    public int InstructorId { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public int? AssignedByUserId { get; set; }
    public int? EndedByUserId { get; set; }
    public string? Reason { get; set; }
    public string? EndReason { get; set; }
    public string Role { get; set; } = TeachingAssignmentRole.Primary;
}

public sealed class SectionEnrollment
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public int ClassSectionId { get; set; }
    public int CourseId { get; set; }
    public int TermId { get; set; }
    public string Status { get; set; } = SectionEnrollmentStatus.Active;
    public string EndReason { get; set; } = EnrollmentEndReason.None;
    public int? FromEnrollmentId { get; set; }
    public DateTime Created { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? Reason { get; set; }
    public string? Notes { get; set; }
}

public sealed class Schedule
{
    public int Id { get; set; }
    public int SectionId { get; set; }
    public int Weekday { get; set; }
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public TimeOnly From { get; set; }
    public TimeOnly Until { get; set; }
    public int? RoomId { get; set; }
    public string Room { get; set; } = string.Empty;
}

public sealed class ClassSession
{
    public int Id { get; set; }
    public int SectionId { get; set; }
    public int? ScheduleId { get; set; }
    public DateOnly Day { get; set; }
    public TimeOnly From { get; set; }
    public TimeOnly Until { get; set; }
    public int? RoomId { get; set; }
    public string Room { get; set; } = string.Empty;
    public string Status { get; set; } = ClassSessionStatus.Scheduled;
    public int? SubstituteInstructorId { get; set; }
    public string ChangeType { get; set; } = ClassSessionChangeType.Normal;
    public string? ChangeReason { get; set; }
}

public sealed class SessionMark
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public int StudentId { get; set; }
    public int SectionEnrollmentId { get; set; }
    public string Status { get; set; } = string.Empty;
    public int? ActorId { get; set; }
    public DateTime Updated { get; set; }
    public string Note { get; set; } = string.Empty;
}

public sealed class Exam
{
    public int Id { get; set; }
    public int SectionId { get; set; }
    public DateTime Starts { get; set; }
    public DateTime Ends { get; set; }
    public string Room { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}

public sealed class Assessment
{
    public int Id { get; set; }
    public int SectionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Weight { get; set; }
}

public sealed class Grade
{
    public int Id { get; set; }
    public int AssessmentId { get; set; }
    public int StudentId { get; set; }
    public int SectionEnrollmentId { get; set; }
    public double Score { get; set; }
    public string Feedback { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
}

public sealed class AcademicRequest
{
    public int Id { get; set; }
    public int SectionId { get; set; }
    public int UserId { get; set; }
    public int? StudentId { get; set; }
    public int? SessionId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Reply { get; set; } = string.Empty;
}

public sealed class AcademicChange
{
    public int Id { get; set; }
    public int SectionId { get; set; }
    public int ActorId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public DateTime Created { get; set; }
}

public sealed class AuditLog
{
    public int Id { get; set; }
    public int? ActorUserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public int EntityId { get; set; }
    public string? Reason { get; set; }
    public string? Detail { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class PortalSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

