using StudentManagement.Domain.Entities;

namespace StudentManagement.Application.Models;

public sealed record FacultyCourseRow(
    int CourseId,
    string CourseCode,
    string CourseName,
    int Credits,
    int SemesterNo,
    int ClassCount,
    int StudentCount,
    IReadOnlyList<string> ClassCodes,
    IReadOnlyList<string> InstructorNames);

public sealed record FacultyInstructorRow(
    int InstructorId,
    string? InstructorCode,
    string FullName,
    string Email,
    string? LinkedGmail,
    bool IsGmailVerified,
    int CourseCount,
    int ClassCount,
    int StudentCount,
    IReadOnlyList<string> ClassCodes);

public sealed record FacultySummary(
    int Id,
    string Name,
    IReadOnlyList<FacultyCourseRow> Courses,
    IReadOnlyList<FacultyInstructorRow> Instructors,
    int ClassCount,
    int UniqueStudentCount,
    int TotalCredits);

public sealed class FacultiesIndexViewModel
{
    public IReadOnlyList<FacultySummary> Faculties { get; init; } = [];
    public IReadOnlyList<Course> UnassignedCourses { get; init; } = [];
    public IReadOnlyList<Course> AllCourses { get; init; } = [];
    public int TotalFaculties { get; init; }
    public int TotalCourses { get; init; }
    public int TotalClasses { get; init; }
    public int TotalInstructors { get; init; }
    public int TotalStudents { get; init; }
    public string Query { get; init; } = string.Empty;
    public bool CanManage { get; init; }
}

public sealed record ClassStudentItem(
    int StudentId,
    string StudentCode,
    string FullName,
    string Email,
    string? LinkedGmail,
    bool IsGmailVerified,
    string Status);

public sealed record ClassRowModel(
    int Id,
    string SectionCode,
    int CourseId,
    string CourseCode,
    string CourseName,
    int Credits,
    int? FacultyId,
    string FacultyName,
    int TermId,
    string TermName,
    bool TermClosed,
    int? InstructorId,
    string? InstructorCode,
    string InstructorName,
    string? InstructorDepartment,
    int Capacity,
    int ActiveStudentCount,
    int PassedStudentCount,
    int FailedStudentCount,
    bool Locked,
    string Status,
    IReadOnlyList<string> ScheduleSummaries,
    IReadOnlyList<ClassStudentItem> Students,
    int? CohortId = null,
    string? CohortName = null,
    int SemesterNo = 1,
    bool IsUnderfilled = false);

public sealed record CohortClassSummary(
    int CohortId,
    string CohortName,
    int FacultyId,
    string FacultyName,
    int? CurrentTermId,
    string CurrentTermName,
    int SemesterNo,
    int ActiveStudentCount,
    int MaxCapacity,
    bool IsUnderfilled,
    bool HasSiblingCapacity,
    IReadOnlyList<ClassRowModel> SubjectSections,
    IReadOnlyList<ClassStudentItem> Members,
    bool IsDissolved = false);

public sealed class ClassesIndexViewModel
{
    public IReadOnlyList<CohortClassSummary> Cohorts { get; init; } = [];
    public IReadOnlyList<ClassRowModel> Classes { get; init; } = [];
    public IReadOnlyList<StudyProgram> Faculties { get; init; } = [];
    public IReadOnlyList<Course> Courses { get; init; } = [];
    public IReadOnlyList<AcademicTerm> Terms { get; init; } = [];
    public IReadOnlyList<Instructor> Instructors { get; init; } = [];
    public IReadOnlyList<Student> ActiveStudents { get; init; } = [];
    public Dictionary<int, string> StudentCurrentClassMap { get; init; } = [];
    public Dictionary<int, string> CourseFacultyMap { get; init; } = [];
    public Dictionary<int, int> CourseFacultyIdMap { get; init; } = [];
    public int TotalCohorts { get; init; }
    public int TotalClasses { get; init; }
    public int OpenClasses { get; init; }
    public int TotalEnrolledSeats { get; init; }
    public int DistinctCoursesWithClasses { get; init; }
    public int MinClassSize { get; init; } = 23;
    public int MaxClassSize { get; init; } = 35;
    public int UnderfilledCount { get; init; }
    public int Term1CohortCount { get; init; }
    public int Term2CohortCount { get; init; }
    public int Term3CohortCount { get; init; }
    public string ViewMode { get; init; } = "cohorts";
    public int? SemesterFilter { get; init; }
    public string Query { get; init; } = string.Empty;
    public int? FacultyFilter { get; init; }
    public int? CourseFilter { get; init; }
    public int? InstructorFilter { get; init; }
    public int? TermFilter { get; init; }
    public string StatusFilter { get; init; } = string.Empty;
    public int? HighlightClassId { get; init; }
    public int? HighlightCohortId { get; init; }
    public bool CanManage { get; init; }
    public bool IsInstructor { get; init; }
}

public sealed class ClassEditViewModel
{
    public int Id { get; set; }
    public string SectionCode { get; set; } = string.Empty;
    public int CourseId { get; set; }
    public int TermId { get; set; }
    public int? InstructorId { get; set; }
    public int Capacity { get; set; } = 35;
    public bool Locked { get; set; }
    public string Status { get; set; } = "Open";
    public int ActiveStudentCount { get; set; }
    public IReadOnlyList<Course> Courses { get; set; } = [];
    public IReadOnlyList<AcademicTerm> Terms { get; set; } = [];
    public IReadOnlyList<Instructor> Instructors { get; set; } = [];
    public Dictionary<int, string> CourseFacultyMap { get; set; } = [];
}

public sealed record CourseHierarchyMeta(
    int? FacultyId,
    string FacultyName,
    int SemesterNo,
    int ClassCount,
    int StudentCount,
    IReadOnlyList<string> ClassCodes,
    IReadOnlyList<string> InstructorNames);

public sealed record InstructorHierarchyMeta(
    int? FacultyId,
    int CourseCount,
    int ClassCount,
    int StudentCount,
    IReadOnlyList<string> CourseNames,
    IReadOnlyList<string> ClassCodes);

public sealed record StudentHierarchyMeta(
    int ClassCount,
    IReadOnlyList<string> ClassCodes,
    IReadOnlyList<string> FacultyNames,
    string CohortLabel = "",
    int CohortYear = 0,
    bool IsRecentlyAdded = false,
    bool IsUnassigned = false,
    DateTime? AccountCreatedUtc = null,
    IReadOnlyList<string>? SubjectCodes = null,
    string? MultiClassBadge = null);
