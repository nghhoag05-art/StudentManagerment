namespace StudentManagement.Domain.Constants;

public static class AttendanceStatus
{
    public const string Present = "Present";
    public const string Late = "Late";
    public const string Absent = "Absent";

    public static readonly IReadOnlyList<string> All = [Present, Late, Absent];

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        All.Any(item => item.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Normalize(string? status) =>
        All.FirstOrDefault(item => item.Equals(status?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Present;

    public static string Label(string? status) => Normalize(status) switch
    {
        Present => "Có mặt",
        Late => "Đi muộn",
        Absent => "Vắng",
        _ => "Có mặt"
    };
}

