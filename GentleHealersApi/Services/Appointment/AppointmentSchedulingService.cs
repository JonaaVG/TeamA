using GentleHealersApi.DTOs.GoogleCalendar;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services.Appointment;

public sealed class AppointmentSchedulingService : IAppointmentSchedulingService
{
    private const int SlotMinutes = 15;
    private const int MaxWeeksAhead = 26;

    // Makes sure that all times are in the same timezone, regardless of where the server is running
    private static readonly TimeZoneInfo AppTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly IGoogleCalendarService _googleCalendar;

    public AppointmentSchedulingService(ISqlConnectionFactory db, IGoogleCalendarService googleCalendar)
    {
        _connectionFactory = db;
        _googleCalendar = googleCalendar;
    }

    private sealed record ReferralTreatmentInfo(
        int DurationQuarters, int SpecialtyId, int LocationId,
        string SpecialtyName, string TreatmentDescription, string ReferredBy, DateTime ReferredAt);

    private sealed record SpecialistRow(int SpecialistId, int UserId, string FullName);

    // ---------------------------------------------------------------- context

    public async Task<SchedulingContextDto?> GetContextAsync(
        int userId, int referralTreatmentId, CancellationToken ct)
    {
        await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

        var info = await LoadReferralTreatmentAsync(connection, userId, referralTreatmentId, ct);
        if (info is null) return null;

        var specialists = (await LoadSpecialistsAsync(connection, info.SpecialtyId, null, ct))
            .Select(s => new SpecialistListItemDto(s.SpecialistId, s.FullName))
            .ToList();

        return new SchedulingContextDto(
            referralTreatmentId, info.SpecialtyName, info.TreatmentDescription,
            info.ReferredBy, info.ReferredAt, info.DurationQuarters, specialists);
    }

    // ---------------------------------------------------------------- weekschema

    public async Task<WeekScheduleDto?> GetWeekScheduleAsync(
        int userId, int referralTreatmentId, int specialistId, DateTime? weekStart, CancellationToken ct)
    {
        await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

        var info = await LoadReferralTreatmentAsync(connection, userId, referralTreatmentId, ct);
        if (info is null) return null;

        // De specialist moet echt bij het specialisme van deze behandelcode horen
        var specialist = (await LoadSpecialistsAsync(connection, info.SpecialtyId, specialistId, ct)).FirstOrDefault();
        if (specialist is null) return null;

        var from = NormalizeWeekStart(weekStart);
        var to = from.AddDays(7);

        // Openingstijden van de locatie waar deze behandeling plaatsvindt
        var opening = await LoadOpeningHoursAsync(connection, info.LocationId, ct);

        // Bezette momenten in de applicatie. De patiënt mag de afspraken van andere patiënten
        // niet zien, dus deze (alleen-lezen) queries lopen via de verbinding van de specialist zelf.
        var busy = new List<(DateTime Start, DateTime End)>();
        await using (var specialistConn = await _connectionFactory.GetAuthenticatedConnectionAsync(specialist.UserId))
        {
            busy.AddRange(await LoadAppointmentsAsync(specialistConn, specialist.SpecialistId, from, to, ct));
            busy.AddRange(await LoadUnavailabilityAsync(specialistConn, specialist.SpecialistId, from, to, ct));
        }
        var noticeHours = await GetMinBookingNoticeHoursAsync(connection, ct);
        var earliestBookable = NowLocal().AddHours(noticeHours);
        // Google Agenda is optioneel: niet gekoppeld of niet bereikbaar = alleen applicatiegegevens
        var fromUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(from, DateTimeKind.Unspecified), AppTimeZone);
        var toUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(to, DateTimeKind.Unspecified), AppTimeZone);

        var (status, periods) = await _googleCalendar.GetBusyPeriodsAsync(specialist.UserId, fromUtc, toUtc);
        var calendarChecked = status == CalendarLookupStatus.Ok;
        if (calendarChecked)
        {
            foreach (var (start, end) in periods)
            {
                busy.Add((
                    TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(start, DateTimeKind.Utc), AppTimeZone),
                    TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(end, DateTimeKind.Utc), AppTimeZone)));
            }
        }

        var days = BuildDays(from, info.DurationQuarters, opening, busy, earliestBookable);

        return new WeekScheduleDto(from, to.AddDays(-1), info.DurationQuarters, calendarChecked, days);
    }

    // ---------------------------------------------------------------- slotberekening

    private static List<DayScheduleDto> BuildDays(
        DateTime weekStart,
        int durationQuarters,
        IReadOnlyDictionary<int, (TimeSpan Open, TimeSpan Close)> opening,
        IReadOnlyList<(DateTime Start, DateTime End)> busy,
        DateTime earliestBookable)
    {
        var duration = TimeSpan.FromMinutes(SlotMinutes * durationQuarters);
        var step = TimeSpan.FromMinutes(SlotMinutes);
        var result = new List<DayScheduleDto>();

        for (var d = 0; d < 7; d++)
        {
            var dayOfWeek = d + 1; // 1 = maandag ... 7 = zondag
            if (!opening.TryGetValue(dayOfWeek, out var hours)) continue; // gesloten dag = geen tijdsloten

            var date = weekStart.Date.AddDays(d);
            var open = date + hours.Open;
            var close = date + hours.Close;
            var slots = new List<DateTime>();

            for (var start = open; start + duration <= close; start += step)
            {
                // A slot exactly at the boundary is still allowed (24h notice = from now + 24h)
                if (start < earliestBookable) continue;
                var end = start + duration;
                var overlaps = busy.Any(b => b.Start < end && b.End > start);
                if (!overlaps) slots.Add(start);
            }

            result.Add(new DayScheduleDto(date, slots));
        }

        return result;
    }

    private static DateTime NowLocal() => TimeZoneInfo.ConvertTime(DateTime.UtcNow, AppTimeZone);

    private static DateTime NormalizeWeekStart(DateTime? requested)
    {
        static DateTime MondayOf(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

        var today = NowLocal().Date;
        var currentMonday = MondayOf(today);
        var monday = MondayOf(requested ?? today);

        if (monday < currentMonday) return currentMonday;
        var last = currentMonday.AddDays(7 * MaxWeeksAhead);
        return monday > last ? last : monday;
    }

    // ---------------------------------------------------------------- SQL

    private static async Task<ReferralTreatmentInfo?> LoadReferralTreatmentAsync(
        SqlConnection conn, int userId, int referralTreatmentId, CancellationToken ct)
    {
        // Aanname: Referral.PatientId en Referral.GeneralPractitionerId bestaan; pas aan indien anders
        const string sql = @"
SELECT rt.DurationQuarters, tc.SpecialtyId, sp.LocationId, sp.[Name], tc.[Description],
       gu.FirstName + ' ' + gu.LastName AS ReferredBy, r.CreatedAt
FROM ReferralTreatment rt
JOIN Referral r              ON r.ReferralId = rt.ReferralId
JOIN Patient p               ON p.PatientId = r.PatientId
JOIN TreatmentCode tc        ON tc.TreatmentCodeId = rt.TreatmentCodeId
JOIN Specialty sp            ON sp.SpecialtyId = tc.SpecialtyId
JOIN GeneralPractitioner gp  ON gp.GeneralPractitionerId = r.GeneralPractitionerId
JOIN AppUser gu              ON gu.UserId = gp.UserId
WHERE rt.ReferralTreatmentId = @ReferralTreatmentId
  AND p.UserId = @UserId
  AND rt.Status = 'Open';";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@ReferralTreatmentId", referralTreatmentId);
        cmd.Parameters.AddWithValue("@UserId", userId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        return new ReferralTreatmentInfo(
            reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetDateTime(6));
    }

    private static async Task<List<SpecialistRow>> LoadSpecialistsAsync(
        SqlConnection conn, int specialtyId, int? specialistId, CancellationToken ct)
    {
        const string sql = @"
SELECT s.SpecialistId, s.UserId, u.FirstName, u.LastName
FROM SpecialistSpecialty ss
JOIN Specialist s ON s.SpecialistId = ss.SpecialistId
JOIN AppUser u    ON u.UserId = s.UserId
WHERE ss.SpecialtyId = @SpecialtyId
  AND (@SpecialistId IS NULL OR s.SpecialistId = @SpecialistId)
ORDER BY u.LastName, u.FirstName;";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@SpecialtyId", specialtyId);
        cmd.Parameters.AddWithValue("@SpecialistId", (object?)specialistId ?? DBNull.Value);

        var list = new List<SpecialistRow>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(new SpecialistRow(
                reader.GetInt32(0), reader.GetInt32(1), $"{reader.GetString(2)} {reader.GetString(3)}"));
        return list;
    }

    private static async Task<Dictionary<int, (TimeSpan Open, TimeSpan Close)>> LoadOpeningHoursAsync(
        SqlConnection conn, int locationId, CancellationToken ct)
    {
        const string sql = @"
SELECT DayOfWeek, OpeningTime, ClosingTime
FROM LocationOpeningHours
WHERE LocationId = @LocationId AND IsClosed = 0;";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@LocationId", locationId);

        var dict = new Dictionary<int, (TimeSpan, TimeSpan)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (reader.IsDBNull(1) || reader.IsDBNull(2)) continue;
            dict[reader.GetInt32(0)] = (reader.GetFieldValue<TimeSpan>(1), reader.GetFieldValue<TimeSpan>(2));
        }
        return dict;
    }

    private static Task<List<(DateTime Start, DateTime End)>> LoadAppointmentsAsync(
        SqlConnection conn, int specialistId, DateTime from, DateTime to, CancellationToken ct)
    {
        // Controleer of CancelledAt/Status bij jullie de juiste manier is om geannuleerd te herkennen
        const string sql = @"
SELECT StartTime, EndTime
FROM Appointment
WHERE SpecialistId = @SpecialistId
  AND CancelledAt IS NULL
  AND StartTime < @To AND EndTime > @From;";

        return ReadPeriodsAsync(conn, sql, specialistId, from, to, ct);
    }

    private static Task<List<(DateTime Start, DateTime End)>> LoadUnavailabilityAsync(
        SqlConnection conn, int specialistId, DateTime from, DateTime to, CancellationToken ct)
    {
        const string sql = @"
SELECT FromTime, ToTime
FROM SpecialistUnavailability
WHERE SpecialistId = @SpecialistId
  AND FromTime < @To AND ToTime > @From;";

        return ReadPeriodsAsync(conn, sql, specialistId, from, to, ct);
    }

    private static async Task<List<(DateTime Start, DateTime End)>> ReadPeriodsAsync(
        SqlConnection conn, string sql, int specialistId, DateTime from, DateTime to, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@SpecialistId", specialistId);
        cmd.Parameters.AddWithValue("@From", from);
        cmd.Parameters.AddWithValue("@To", to);

        var list = new List<(DateTime, DateTime)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add((reader.GetDateTime(0), reader.GetDateTime(1)));
        return list;
    }

    private async Task<int> GetMinBookingNoticeHoursAsync(SqlConnection conn, CancellationToken ct)
    {
        const string sql = @"
        SELECT SettingValue
        FROM dbo.Setting
        WHERE SettingKey = @key;";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@key", "MinBookingNoticeHours");

        var result = await cmd.ExecuteScalarAsync(ct);

        // Fall back to 0 (no restriction) if the setting is missing or invalid
        return result != null && int.TryParse(result.ToString(), out var hours) && hours >= 0
            ? hours
            : 0;
    }
}