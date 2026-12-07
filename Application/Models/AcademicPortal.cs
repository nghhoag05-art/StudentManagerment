using StudentManagement.Domain.Entities;
namespace StudentManagement.Application.Models;
public sealed class AcademicCommand
{
    public string Action {get;set;} = "";
    public string Name {get;set;} = "";
    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull=false)]
    public string Note {get;set;} = "";
    public string Room {get;set;} = "";
    public string Status {get;set;} = "";
    public string ChangeType {get;set;} = "";
    public string OtherKind {get;set;} = "";
    public int SectionId {get;set;}
    public int CourseId {get;set;}
    public int TermId {get;set;}
    public int InstructorId {get;set;}
    public int StudentId {get;set;}
    public int SessionId {get;set;}
    public int AssessmentId {get;set;}
    public int RequestId {get;set;}
    public int Number {get;set;}
    public double Score {get;set;}
    public DateOnly Start {get;set;}
    public DateOnly End {get;set;}
    public TimeOnly From {get;set;}
    public TimeOnly Until {get;set;}
}
public sealed class AcademicPortal
{
    public bool Staff {get;set;}
    public bool Teacher {get;set;}
    public int? MyStudentId {get;set;}
    public int? MyInstructorId {get;set;}
    public DateOnly Week {get;set;}
    public int AttendanceRequestDays {get;set;} = 14;
    public List<AcademicSection> Sections {get;set;}=[];
    public List<Course> Courses {get;set;}=[];
    public List<Instructor> Teachers {get;set;}=[];
    public List<TeachingAssignment> CurrentAssignments {get;set;}=[];
    public List<Student> Students {get;set;}=[];
    public List<AcademicTerm> Terms {get;set;}=[];
    public List<SectionEnrollment> Roster {get;set;}=[];
    public List<ClassSession> Sessions {get;set;}=[];
    public List<ClassSession> WeekSessions => Sessions.Where(s=>s.Day>=Week && s.Day<Week.AddDays(7)).ToList();
    public List<Exam> Exams {get;set;}=[];
    public List<SessionMark> Marks {get;set;}=[];
    public List<Assessment> Assessments {get;set;}=[];
    public List<Grade> Grades {get;set;}=[];
    public List<AcademicRequest> Requests {get;set;}=[];
    public List<AcademicChange> History {get;set;}=[];
    public List<AcademicSection> RequestOptions {get;set;}=[];
}

public sealed record AcademicSection(
    int Id,
    string SectionCode,
    int CourseId,
    int TermId,
    int Capacity,
    bool Locked,
    string Status,
    bool AllowLateEnrollment);
