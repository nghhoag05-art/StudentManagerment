namespace StudentManagement.Infrastructure.Persistence;

internal sealed partial class LegacyAcademicMigration
{
    private async Task CopyAcademicDataAsync()
    {
        await CopyAsync("StudyProgram");
        await CopyAsync("AcademicTerm");
        await CopyAsync("PortalSetting");
        await CopyAsync("Cohort", condition: "EXISTS (SELECT 1 FROM StudyProgram p WHERE p.Id = s.ProgramId)");
        await ExecuteAsync($"""
            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, 'Cohort', CAST(Id AS TEXT), 'CohortIntakeNeedsReview',
                'Giữ ProgramId lịch sử. Cần xác định Intake và lớp cố định trước khi xếp theo Cohort.'
            FROM Cohort WHERE IntakeId IS NULL;
            """);

        await CopySectionsAsync();
        await CopyEnrollmentsAsync();
        await CopySchedulesAsync();

        await CopyAsync("Exam", condition: "EXISTS (SELECT 1 FROM ClassSection c WHERE c.Id = s.SectionId)");
        await CopyAsync("Assessment", condition: "EXISTS (SELECT 1 FROM ClassSection c WHERE c.Id = s.SectionId)");
        await CopyEnrollmentRecordsAsync("SessionMark", "ClassSession", "SessionId");
        await CopyEnrollmentRecordsAsync("Grade", "Assessment", "AssessmentId");
        await CopyAsync("AcademicRequest", condition: """
            EXISTS (SELECT 1 FROM ClassSection c WHERE c.Id = s.SectionId)
            AND EXISTS (SELECT 1 FROM Users u WHERE u.Id = s.UserId)
            AND (s.StudentId IS NULL OR EXISTS (SELECT 1 FROM Students p WHERE p.Id = s.StudentId))
            AND (s.SessionId IS NULL OR EXISTS (
                SELECT 1 FROM ClassSession b WHERE b.Id = s.SessionId AND b.SectionId = s.SectionId
            ))
            """);
        await CopyAsync("AcademicChange", condition: "EXISTS (SELECT 1 FROM ClassSection c WHERE c.Id = s.SectionId)");
        foreach (var table in new[] { "SessionMark", "AcademicChange" })
        {
            await ExecuteAsync($"""
                INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
                SELECT {Version}, '{table}', CAST(s.Id AS TEXT), 'ActorNeedsReview',
                    'Giữ ActorId=' || s.ActorId || ' lịch sử. Tài khoản thực hiện hiện không tồn tại.'
                FROM {Identifier(table)} s
                WHERE s.ActorId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM Users u WHERE u.Id = s.ActorId);
                """);
        }
    }

    private async Task CopySectionsAsync()
    {
        if (!_sources.Contains("ClassSection"))
            return;

        var columns = await GetColumnsAsync("temp", "_v1_ClassSection");
        var cohortId = columns.Contains("CohortId")
            ? "(SELECT c.Id FROM Cohort c WHERE c.Id = s.CohortId)"
            : "NULL";
        await CopyAsync("ClassSection", new()
        {
            ["CohortId"] = cohortId,
            ["Status"] = "'Open'"
        }, replace: ["CohortId"], condition: """
            s.Capacity > 0
            AND EXISTS (SELECT 1 FROM Courses c WHERE c.Id = s.CourseId)
            AND EXISTS (SELECT 1 FROM AcademicTerm t WHERE t.Id = s.TermId)
            """, unresolvedDetail: """
            'Kiểm tra Capacity=' || coalesce(s.Capacity, 'NULL') || ', CourseId=' || coalesce(s.CourseId, 'NULL') ||
            ', TermId=' || coalesce(s.TermId, 'NULL') ||
            '. Xem LegacyV1_ClassSection.'
            """);

        if (columns.Contains("CohortId"))
            await ExecuteAsync($"""
                INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
                SELECT {Version}, 'ClassSection', CAST(s.Id AS TEXT), 'SectionCohortNeedsReview',
                    'CohortId=' || s.CohortId || ' không tồn tại trong dữ liệu có thể chuyển.'
                FROM {Source("ClassSection")} s JOIN ClassSection c ON c.Id = s.Id
                WHERE s.CohortId IS NOT NULL AND c.CohortId IS NULL;
                """);

        if (!columns.Contains("InstructorId"))
            return;

        await ExecuteAsync($"""
            INSERT INTO TeachingAssignment (ClassSectionId, InstructorId, Reason, Role)
            SELECT c.Id, i.Id, 'Phân công trực tiếp của lớp trong dữ liệu cũ.', 'Primary'
            FROM {Source("ClassSection")} s JOIN ClassSection c ON c.Id = s.Id
            JOIN Instructors i ON i.Id = s.InstructorId;

            INSERT INTO SchemaMigrationLinks (Version, SourceTable, SourceId, TargetTable, TargetId)
            SELECT {Version}, 'ClassSection', ClassSectionId, 'TeachingAssignment', Id
            FROM TeachingAssignment;

            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, 'ClassSection', CAST(s.Id AS TEXT), 'SectionInstructorNeedsReview',
                'InstructorId=' || s.InstructorId || ' không tồn tại.'
            FROM {Source("ClassSection")} s JOIN ClassSection c ON c.Id = s.Id
            WHERE s.InstructorId IS NOT NULL AND NOT EXISTS (
                SELECT 1 FROM TeachingAssignment a WHERE a.ClassSectionId = c.Id
            );
            """);
    }

    private async Task CopyEnrollmentsAsync()
    {
        if (!_sources.Contains("SectionEnrollment"))
            return;

        await ExecuteAsync($"""
            WITH Candidates AS (
                SELECT s.Id, s.StudentId, s.SectionId, c.CourseId, c.TermId, s.Created, c.Capacity,
                    COUNT(*) OVER (PARTITION BY s.StudentId, c.CourseId, c.TermId) AS CandidateCount,
                    COUNT(*) OVER (PARTITION BY s.SectionId) AS ClassSize
                FROM {Source("SectionEnrollment")} s
                JOIN ClassSection c ON c.Id = s.SectionId
                JOIN Students p ON p.Id = s.StudentId
            )
            INSERT INTO SectionEnrollment (Id, StudentId, SectionId, CourseId, TermId, Created, Status, EndReason, Reason)
            SELECT Id, StudentId, SectionId, CourseId, TermId, Created,
                CASE WHEN CandidateCount = 1 AND ClassSize <= Capacity THEN 'Active' ELSE 'Dropped' END, 'None',
                CASE WHEN CandidateCount > 1 OR ClassSize > Capacity
                     THEN 'Chưa xác minh được trạng thái ghi danh trong dữ liệu cũ. Chờ Admin đối chiếu.' END
            FROM Candidates;

            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, 'SectionEnrollment', CAST(e.Id AS TEXT), 'ActiveEnrollmentNeedsReview',
                'Nhiều lớp cùng StudentId=' || e.StudentId || ', CourseId=' || e.CourseId || ', TermId=' || e.TermId ||
                '. Giữ lịch sử các lớp mà chưa chọn lớp Active.'
            FROM SectionEnrollment e
            WHERE EXISTS (
                SELECT 1 FROM SectionEnrollment other
                WHERE other.Id <> e.Id AND other.StudentId = e.StudentId
                    AND other.CourseId = e.CourseId AND other.TermId = e.TermId
            );

            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, 'ClassSection', CAST(c.Id AS TEXT), 'OvercapacityNeedsReview',
                'Nguồn có ' || COUNT(e.Id) || ' ghi danh lớp, vượt Capacity=' || c.Capacity ||
                '. Giữ lịch sử các ghi danh mà chưa chọn ghi danh Active.'
            FROM ClassSection c JOIN SectionEnrollment e ON e.SectionId = c.Id
            GROUP BY c.Id, c.Capacity HAVING COUNT(e.Id) > c.Capacity;
            """);
        await RecordUncopiedAsync("SectionEnrollment");
    }

    private async Task CopySchedulesAsync()
    {
        var roomSources = new[] { "Schedule", "ClassSession" }.Where(_sources.Contains).ToArray();
        if (roomSources.Length > 0)
        {
            var roomCodes = string.Join(" UNION ",
                roomSources.Select(table => $"SELECT upper(trim(Room)) AS Code FROM {Source(table)}"));
            await ExecuteAsync($"""
                INSERT INTO Room (Code)
                SELECT Code FROM ({roomCodes}) WHERE Code <> '' ORDER BY Code;
                """);
        }

        const string roomId = "(SELECT r.Id FROM Room r WHERE r.Code = upper(trim(s.Room)))";
        const string sectionExists = "EXISTS (SELECT 1 FROM ClassSection c WHERE c.Id = s.SectionId)";
        await CopyAsync("Schedule", new() { ["RoomId"] = roomId }, condition: sectionExists);
        await ExecuteAsync($"""
            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, 'Schedule', CAST(Id AS TEXT), 'ScheduleRoomNeedsReview',
                'Lịch định kỳ thiếu mã phòng. Xem LegacyV1_Schedule.'
            FROM Schedule WHERE RoomId IS NULL;
            """);
        if (!_sources.Contains("ClassSession"))
            return;

        var columns = await GetColumnsAsync("temp", "_v1_ClassSession");
        var scheduleId = columns.Contains("ScheduleId")
            ? "(SELECT d.Id FROM Schedule d WHERE d.Id = s.ScheduleId AND d.SectionId = s.SectionId)"
            : "NULL";
        var validSlot = $"({roomId} IS NOT NULL AND s.[From] < s.[Until])";
        await CopyAsync("ClassSession", new()
        {
            ["ScheduleId"] = scheduleId,
            ["RoomId"] = roomId,
            ["Status"] = $"""
                CASE
                    WHEN NOT {validSlot} THEN 'Historical'
                    WHEN s.Status IN ('Đã xếp', 'Scheduled') THEN 'Scheduled'
                    WHEN s.Status IN ('Đã hủy', 'Cancelled') THEN 'Cancelled'
                    ELSE 'Historical'
                END
                """
        }, replace: ["ScheduleId", "Status"], condition: sectionExists);

        await ExecuteAsync($"""
            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, 'ClassSession', CAST(s.Id AS TEXT), 'SessionSlotNeedsReview',
                'Giữ phòng, giờ và trạng thái gốc trong kho lưu trữ. Không tính buổi thiếu phòng, giờ hoặc trạng thái rõ ràng vào lịch.'
            FROM {Source("ClassSession")} s JOIN ClassSession b ON b.Id = s.Id
            WHERE b.Status = 'Historical' AND s.Status NOT IN ('Lịch sử', 'Historical');
            """);

        if (columns.Contains("ScheduleId"))
            await ExecuteAsync($"""
                INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
                SELECT {Version}, 'ClassSession', CAST(s.Id AS TEXT), 'SessionScheduleNeedsReview',
                    'ScheduleId=' || s.ScheduleId || ' không tồn tại hoặc thuộc lớp khác.'
                FROM {Source("ClassSession")} s JOIN ClassSession b ON b.Id = s.Id
                WHERE s.ScheduleId IS NOT NULL AND b.ScheduleId IS NULL;
                """);
    }

    private async Task CopyEnrollmentRecordsAsync(string table, string ownerTable, string ownerId)
    {
        if (!_sources.Contains(table))
            return;

        var enrollment = $"""
            FROM SectionEnrollment e JOIN {Identifier(ownerTable)} o ON o.SectionId = e.SectionId
            WHERE o.Id = s.{Identifier(ownerId)} AND e.StudentId = s.StudentId
            """;
        await CopyAsync(table, new() { ["SectionEnrollmentId"] = $"(SELECT e.Id {enrollment})" },
            condition: $"(SELECT COUNT(*) {enrollment}) = 1", unresolvedDetail: $"""
                'Không xác minh duy nhất ghi danh của StudentId=' || s.StudentId ||
                ', {ownerId}=' || s.{Identifier(ownerId)} || '. Xem LegacyV1_{table}.'
                """);
    }

    private async Task RecordLegacyLinksAsync()
    {
        var migratedByPreviousVersion = _sources.Contains("CampusUpgrades") &&
            await ReadScalarAsync($"""
                SELECT 1 FROM {Source("CampusUpgrades")} WHERE Name = 'sections-v1';
                """) is not null;

        const string legacySection =
            """
            JOIN AcademicTerm t ON t.Id = c.TermId
                AND t.Start = '1900-01-01' AND t.End = '2099-12-31' AND t.Name = 'Dữ liệu chuyển tiếp'
            JOIN Courses course ON course.Id = c.CourseId AND course.CourseCode = c.Code
            """;
        if (migratedByPreviousVersion)
        {
            if (_sources.Contains("Enrollments"))
                await ExecuteAsync($"""
                    INSERT INTO SchemaMigrationLinks (Version, SourceTable, SourceId, TargetTable, TargetId)
                    SELECT {Version}, 'Enrollments', s.Id, 'SectionEnrollment', MIN(e.Id)
                    FROM {Source("Enrollments")} s
                    JOIN ClassSection c ON c.CourseId = s.CourseId
                    {legacySection}
                    JOIN SectionEnrollment e ON e.SectionId = c.Id AND e.StudentId = s.StudentId
                        AND e.Created = s.EnrolledAtUtc
                    GROUP BY s.Id HAVING COUNT(*) = 1;

                    UPDATE SectionEnrollment
                    SET Notes = (
                        SELECT s.Notes FROM {Source("Enrollments")} s
                        JOIN SchemaMigrationLinks link ON link.SourceId = s.Id
                        WHERE link.Version = {Version} AND link.SourceTable = 'Enrollments'
                          AND link.TargetTable = 'SectionEnrollment' AND link.TargetId = SectionEnrollment.Id
                    )
                    WHERE Notes IS NULL AND EXISTS (
                        SELECT 1 FROM SchemaMigrationLinks link
                        WHERE link.Version = {Version} AND link.SourceTable = 'Enrollments'
                          AND link.TargetTable = 'SectionEnrollment' AND link.TargetId = SectionEnrollment.Id
                    );
                    """);

            if (_sources.Contains("AttendanceRecords"))
                await ExecuteAsync($"""
                    INSERT INTO SchemaMigrationLinks (Version, SourceTable, SourceId, TargetTable, TargetId)
                    SELECT {Version}, 'AttendanceRecords', s.Id, 'SessionMark', MIN(m.Id)
                    FROM {Source("AttendanceRecords")} s
                    JOIN ClassSection c ON c.CourseId = s.CourseId
                    {legacySection}
                    JOIN ClassSession b ON b.SectionId = c.Id AND b.Day = s.SessionDate
                        AND b.Status = 'Historical' AND b.[From] = '00:00:00' AND b.[Until] = '00:00:00'
                    JOIN SessionMark m ON m.SessionId = b.Id AND m.StudentId = s.StudentId
                    GROUP BY s.Id HAVING COUNT(*) = 1;
                    """);
        }

        await RecordUnlinkedLegacyRowsAsync("Enrollments", "LegacyEnrollmentNeedsReview");
        await RecordUnlinkedLegacyRowsAsync("AttendanceRecords", "LegacyAttendanceNeedsReview");
        if (await HasTableAsync("LegacyV1_CourseInstructors"))
            await ExecuteAsync($"""
                INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
                SELECT {Version}, 'Courses', CAST(s.CourseId AS TEXT), 'CourseInstructorNeedsReview',
                    'InstructorId=' || s.InstructorId || ' ở cấp môn học thiếu liên kết lớp tường minh tương ứng.'
                FROM LegacyV1_CourseInstructors s
                WHERE NOT EXISTS (
                    SELECT 1 FROM ClassSection c JOIN TeachingAssignment a ON a.ClassSectionId = c.Id
                    WHERE c.CourseId = s.CourseId AND a.InstructorId = s.InstructorId
                );
                """);
    }

    private async Task RecordUnlinkedLegacyRowsAsync(string table, string code)
    {
        if (!_sources.Contains(table))
            return;

        await ExecuteAsync($"""
            INSERT INTO SchemaMigrationIssues (Version, SourceTable, SourceKey, Code, Detail)
            SELECT {Version}, '{table}', CAST(s.Id AS TEXT), '{code}',
                'Không tìm được liên kết lớp/buổi học duy nhất đã được ghi nhận. Xem LegacyV1_{table}.'
            FROM {Source(table)} s
            WHERE NOT EXISTS (
                SELECT 1 FROM SchemaMigrationLinks link
                WHERE link.Version = {Version} AND link.SourceTable = '{table}' AND link.SourceId = s.Id
            );
            """);
    }
}
