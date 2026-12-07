namespace StudentManagement.Domain.Constants;

public static class UserRoles
{
    public const string Admin = "Admin";
    public const string Instructor = "Instructor";
    public const string Student = "Student";

    public static readonly IReadOnlyList<string> All = [Admin, Instructor, Student];

    public static bool IsValid(string? role) => Normalize(role) is not null;

    public static string? Normalize(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return null;
        }

        var trimmed = role.Trim();
        if (trimmed.Equals(Admin, StringComparison.OrdinalIgnoreCase)) return Admin;
        if (trimmed.Equals(Instructor, StringComparison.OrdinalIgnoreCase)) return Instructor;
        if (trimmed.Equals(Student, StringComparison.OrdinalIgnoreCase)) return Student;
        return null;
    }
}
