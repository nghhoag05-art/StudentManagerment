using System.ComponentModel.DataAnnotations;

namespace StudentManagement.Domain.Entities;

public sealed class Enrollment
{
    public int Id { get; set; }

    [Required]
    public int StudentId { get; set; }

    public Student? Student { get; set; }

    [Required]
    public int CourseId { get; set; }

    public Course? Course { get; set; }

    [StringLength(250)]
    public string? Notes { get; set; }

    public DateTime EnrolledAtUtc { get; set; } = DateTime.UtcNow;
}
