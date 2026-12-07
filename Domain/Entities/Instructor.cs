using System.ComponentModel.DataAnnotations;

namespace StudentManagement.Domain.Entities;

public sealed class Instructor
{
    public int Id { get; set; }

    [Required, StringLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(160)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string Department { get; set; } = string.Empty;

    public int? UserId { get; set; }

    [StringLength(20)]
    public string? InstructorCode { get; set; }

    public ICollection<Course> Courses { get; set; } = new List<Course>();
}
