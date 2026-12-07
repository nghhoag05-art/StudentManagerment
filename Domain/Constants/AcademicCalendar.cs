namespace StudentManagement.Domain.Constants;

public static class AcademicCalendar
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static DateOnly Today => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(VietnamOffset).DateTime);

    public static DateOnly StartOfWeek(DateOnly day) =>
        day.AddDays(-((int)day.DayOfWeek + 6) % 7);
}
