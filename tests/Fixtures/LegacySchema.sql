CREATE TABLE Users (
    Id INTEGER PRIMARY KEY, Email TEXT NOT NULL UNIQUE, FullName TEXT NOT NULL,
    PasswordHash TEXT NOT NULL, Role TEXT NOT NULL, IsActive INTEGER NOT NULL,
    TokenVersion TEXT NOT NULL, CreatedAtUtc TEXT NOT NULL, MustChangePassword INTEGER NOT NULL
);
CREATE TABLE Students (
    Id INTEGER PRIMARY KEY, StudentCode TEXT NOT NULL UNIQUE, FullName TEXT NOT NULL,
    Email TEXT NOT NULL UNIQUE, PhoneNumber TEXT, EnrolledOn TEXT NOT NULL, UserId INTEGER
);
CREATE TABLE Instructors (
    Id INTEGER PRIMARY KEY, FullName TEXT NOT NULL, Email TEXT NOT NULL UNIQUE,
    Department TEXT NOT NULL, UserId INTEGER
);
CREATE TABLE Courses (
    Id INTEGER PRIMARY KEY, CourseCode TEXT NOT NULL UNIQUE, Name TEXT NOT NULL,
    Credits INTEGER NOT NULL, Description TEXT,
    InstructorId INTEGER REFERENCES Instructors(Id)
);
CREATE TABLE Enrollments (
    Id INTEGER PRIMARY KEY, StudentId INTEGER NOT NULL REFERENCES Students(Id),
    CourseId INTEGER NOT NULL REFERENCES Courses(Id), Notes TEXT, EnrolledAtUtc TEXT NOT NULL
);
CREATE UNIQUE INDEX IX_Enrollments_StudentId_CourseId ON Enrollments(StudentId, CourseId);
CREATE TABLE AttendanceRecords (
    Id INTEGER PRIMARY KEY, CourseId INTEGER NOT NULL REFERENCES Courses(Id),
    StudentId INTEGER NOT NULL REFERENCES Students(Id), SessionDate TEXT NOT NULL,
    Status TEXT NOT NULL, Note TEXT, MarkedByUserId INTEGER, UpdatedAtUtc TEXT NOT NULL
);
CREATE UNIQUE INDEX IX_AttendanceRecords_CourseId_StudentId_SessionDate
    ON AttendanceRecords(CourseId, StudentId, SessionDate);

INSERT INTO Users VALUES
    (1, 'admin@gmail.com', 'Legacy admin', 'preserve-admin-password-hash', 'Admin', 1, 'admin-token', '2026-01-01 10:00:00', 0),
    (11, 'student@example.edu', 'Linked student', 'preserve-student-password-hash', 'Student', 1, 'student-token', '2026-01-02 10:00:00', 1),
    (12, 'instructor@example.edu', 'Linked instructor', 'preserve-instructor-password-hash', 'Instructor', 1, 'teacher-token', '2026-01-02 10:00:00', 0);
INSERT INTO Students VALUES
    (301, 'SV301', 'Linked student', 'student@example.edu', NULL, '2026-01-03 00:00:00', 11),
    (302, 'SV302', 'Unlinked student', 'unlinked@example.edu', NULL, '2026-01-03 00:00:00', NULL);
INSERT INTO Instructors VALUES
    (421, 'Linked instructor', 'instructor@example.edu', 'Computing', 12);
INSERT INTO Courses VALUES (501, 'LEG101', 'Legacy computing', 3, 'Original description', 421);
INSERT INTO Enrollments VALUES (901, 301, 501, 'Original enrollment note', '2026-02-01 10:00:00');
INSERT INTO AttendanceRecords VALUES
    (911, 501, 301, '2026-03-02', 'Present', 'Original attendance note', 12, '2026-03-02 10:00:00');
-- BEGIN SECTIONS-V1
CREATE TABLE StudyProgram (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);
CREATE TABLE Cohort (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, ProgramId INTEGER NOT NULL REFERENCES StudyProgram(Id));
CREATE TABLE AcademicTerm (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Start TEXT NOT NULL, End TEXT NOT NULL, Closed INTEGER NOT NULL);
CREATE TABLE ClassSection (
    Id INTEGER PRIMARY KEY, Code TEXT NOT NULL, CourseId INTEGER NOT NULL REFERENCES Courses(Id),
    TermId INTEGER NOT NULL REFERENCES AcademicTerm(Id), InstructorId INTEGER REFERENCES Instructors(Id),
    CohortId INTEGER REFERENCES Cohort(Id), Capacity INTEGER NOT NULL, Locked INTEGER NOT NULL
);
CREATE TABLE SectionEnrollment (
    Id INTEGER PRIMARY KEY, StudentId INTEGER NOT NULL REFERENCES Students(Id),
    SectionId INTEGER NOT NULL REFERENCES ClassSection(Id), Created TEXT NOT NULL
);
CREATE TABLE Schedule (
    Id INTEGER PRIMARY KEY, SectionId INTEGER NOT NULL REFERENCES ClassSection(Id), Weekday INTEGER NOT NULL,
    Start TEXT NOT NULL, End TEXT NOT NULL, "From" TEXT NOT NULL, Until TEXT NOT NULL, Room TEXT NOT NULL
);
CREATE TABLE ClassSession (
    Id INTEGER PRIMARY KEY, SectionId INTEGER NOT NULL REFERENCES ClassSection(Id),
    ScheduleId INTEGER REFERENCES Schedule(Id), Day TEXT NOT NULL, "From" TEXT NOT NULL,
    Until TEXT NOT NULL, Room TEXT NOT NULL, Status TEXT NOT NULL
);
CREATE TABLE SessionMark (
    Id INTEGER PRIMARY KEY, SessionId INTEGER NOT NULL REFERENCES ClassSession(Id),
    StudentId INTEGER NOT NULL REFERENCES Students(Id), Status TEXT NOT NULL, ActorId INTEGER,
    Updated TEXT NOT NULL, Note TEXT NOT NULL
);
CREATE TABLE Exam (
    Id INTEGER PRIMARY KEY, SectionId INTEGER NOT NULL REFERENCES ClassSection(Id), Starts TEXT NOT NULL,
    Ends TEXT NOT NULL, Room TEXT NOT NULL, Note TEXT NOT NULL
);
CREATE TABLE Assessment (
    Id INTEGER PRIMARY KEY, SectionId INTEGER NOT NULL REFERENCES ClassSection(Id),
    Name TEXT NOT NULL, Weight INTEGER NOT NULL
);
CREATE TABLE Grade (
    Id INTEGER PRIMARY KEY, AssessmentId INTEGER NOT NULL REFERENCES Assessment(Id),
    StudentId INTEGER NOT NULL REFERENCES Students(Id), Score REAL NOT NULL, Feedback TEXT NOT NULL, State TEXT NOT NULL
);
CREATE TABLE AcademicRequest (
    Id INTEGER PRIMARY KEY, SectionId INTEGER NOT NULL REFERENCES ClassSection(Id),
    UserId INTEGER NOT NULL REFERENCES Users(Id), StudentId INTEGER REFERENCES Students(Id),
    SessionId INTEGER REFERENCES ClassSession(Id), Kind TEXT NOT NULL, Reason TEXT NOT NULL,
    State TEXT NOT NULL, Reply TEXT NOT NULL
);
CREATE TABLE AcademicChange (
    Id INTEGER PRIMARY KEY, SectionId INTEGER NOT NULL REFERENCES ClassSection(Id),
    ActorId INTEGER NOT NULL, Action TEXT NOT NULL, Detail TEXT NOT NULL, Created TEXT NOT NULL
);
CREATE TABLE PortalSetting (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
CREATE TABLE CampusUpgrades (Name TEXT PRIMARY KEY);
CREATE UNIQUE INDEX IX_section_code ON ClassSection (Code COLLATE NOCASE, TermId);
CREATE UNIQUE INDEX IX_section_student ON SectionEnrollment (SectionId, StudentId);
CREATE UNIQUE INDEX IX_mark ON SessionMark (SessionId, StudentId);
CREATE UNIQUE INDEX IX_score ON Grade (AssessmentId, StudentId);
CREATE UNIQUE INDEX IX_session ON ClassSession (SectionId, Day, "From");

INSERT INTO StudyProgram VALUES (101, 'Legacy program');
INSERT INTO Cohort VALUES (201, 'Legacy cohort', 101);
INSERT INTO AcademicTerm VALUES (601, 'Dữ liệu chuyển tiếp', '1900-01-01', '2099-12-31', 0);
INSERT INTO ClassSection VALUES
    (701, 'LEG101', 501, 601, 421, 201, 30, 0),
    (702, 'LEG101-02', 501, 601, NULL, 201, 30, 0);
INSERT INTO SectionEnrollment VALUES
    (801, 301, 701, '2026-02-01 10:00:00'),
    (802, 302, 701, '2026-02-01 10:00:00'),
    (803, 302, 702, '2026-02-01 10:00:00');
INSERT INTO Schedule VALUES (811, 701, 1, '2026-03-02', '2026-03-02', '09:00:00', '10:00:00', ' lab-a ');
INSERT INTO ClassSession VALUES
    (821, 701, 811, '2026-03-02', '09:00:00', '10:00:00', 'LAB-A', 'Đã xếp'),
    (822, 701, NULL, '2026-03-02', '00:00:00', '00:00:00', '', 'Lịch sử');
INSERT INTO SessionMark VALUES
    (831, 821, 301, 'Late', 12, '2026-03-02 10:00:00', 'Section session note'),
    (832, 822, 301, 'Present', 12, '2026-03-02 10:00:00', 'Original attendance note');
INSERT INTO Assessment VALUES (841, 701, 'Legacy final', 100);
INSERT INTO Grade VALUES (851, 841, 301, 8.75, 'Original published feedback', 'Published');
INSERT INTO AcademicRequest VALUES
    (861, 701, 11, 301, 821, 'Attendance', 'Original owner request', 'Approved', 'Original decision');
INSERT INTO AcademicChange VALUES (871, 701, 12, 'grade', 'Original audit entry', '2026-03-02 10:30:00');
INSERT INTO PortalSetting VALUES ('AttendanceRequestDays', '17');
INSERT INTO CampusUpgrades VALUES ('sections-v1');
