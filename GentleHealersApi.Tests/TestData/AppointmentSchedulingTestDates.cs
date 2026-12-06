namespace GentleHealersApi.Tests.TestData;

internal static class AppointmentSchedulingTestDates
{
    internal static DateOnly NextBookableMonday()
    {
        var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Amsterdam");
        // Two calendar days keep Monday's morning slots outside the 24-hour notice period.
        var earliest = DateOnly.FromDateTime(now).AddDays(2);
        int daysUntilMonday = ((int)DayOfWeek.Monday - (int)earliest.DayOfWeek + 7) % 7;
        return earliest.AddDays(daysUntilMonday);
    }

    internal static DateOnly MondayOf(DateOnly date) =>
        date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
}
