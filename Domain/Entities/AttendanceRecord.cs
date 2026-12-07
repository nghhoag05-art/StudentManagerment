using System.ComponentModel.DataAnnotations;
using StudentManagement.Domain.Constants;

namespace StudentManagement.Domain.Entities;

public sealed class AttendanceRecord
{
    public int Id { get; set; }

    public int CourseId { get; set; }
    public Course? Course { get; set; }

    public int StudentId { get; set; }
    public Student? Student { get; set; }

    public DateOnly SessionDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Required, StringLength(20)]
    public string Status { get; set; } = AttendanceStatus.Present;

    [StringLength(250)]
    public string? Note { get; set; }

    public int? MarkedByUserId { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

