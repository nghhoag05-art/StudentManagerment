namespace StudentManagement.Domain.Constants;

public static class ClassSectionStatus
{
    public const string Planned = "Planned";
    public const string Open = "Open";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

public static class SectionEnrollmentStatus
{
    public const string Active = "Active";
    public const string Dropped = "Dropped";
    public const string Completed = "Completed";
    public const string Transferred = "Transferred";
}

public static class EnrollmentEndReason
{
    public const string None = "None";
    public const string ClassCompleted = "ClassCompleted";
    public const string AdminDrop = "AdminDrop";
    public const string ClassCancelled = "ClassCancelled";
    public const string StudentDeferred = "StudentDeferred";
    public const string StudentSuspended = "StudentSuspended";
    public const string Transferred = "Transferred";
}

public static class ClassSessionStatus
{
    public const string Scheduled = "Scheduled";
    public const string Cancelled = "Cancelled";
    public const string Historical = "Historical";
}

public static class ClassSessionChangeType
{
    public const string Normal = "Normal";
    public const string Substitute = "Substitute";
    public const string Rescheduled = "Rescheduled";
    public const string Holiday = "Holiday";
    public const string Emergency = "Emergency";
}

public static class TeachingAssignmentRole
{
    public const string Primary = "Primary";
}

public static class StudentStatus
{
    public const string Active = "Active";
    public const string Deferred = "Deferred";
    public const string Suspended = "Suspended";
    public const string Graduated = "Graduated";
    public const string Withdrawn = "Withdrawn";

    public static readonly IReadOnlyList<string> All = [Active, Deferred, Suspended, Graduated, Withdrawn];
}
