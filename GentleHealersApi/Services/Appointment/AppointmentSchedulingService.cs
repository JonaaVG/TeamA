using GentleHealersApi.DTOs.GoogleCalendar;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;
using GentleHealersApi.DTOs;
using System.Data;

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
        _googleCalendar = googleCalendar;;
    }

    private sealed record ReferralTreatmentInfo(
    int DurationQuarters, int SpecialtyId, int LocationId,
    string SpecialtyName, string TreatmentDescription, string ReferredBy, DateTime ReferredAt,
    int PatientId, int TreatmentCodeId);

private sealed record FollowUpBase(
    SpecialistRow Specialist, int SpecialtyId, string SpecialtyName, int LocationId,
    DateTime PreviousStart, string PatientName);

private sealed record TreatmentCodeRow(int TreatmentCodeId, int DurationQuarters);

private sealed record BookingData(
    int PatientId, SpecialistRow Specialist, int LocationId, int SpecialtyId,
    int TreatmentCodeId, int DurationQuarters, int? ReferralTreatmentId,
    int? PreviousAppointmentId, DateTime Start);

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

    var specialist = (await LoadSpecialistsAsync(connection, info.SpecialtyId, specialistId, ct)).FirstOrDefault();
    if (specialist is null) return null;

    return await BuildWeekScheduleAsync(
        connection, specialist, info.LocationId, info.DurationQuarters,
        NormalizeWeekStart(weekStart), applyBookingNotice: true, ct);
}

private async Task<WeekScheduleDto> BuildWeekScheduleAsync(
    SqlConnection connection, SpecialistRow specialist, int locationId, int durationQuarters,
    DateTime from, bool applyBookingNotice, CancellationToken ct)
{
    var to = from.AddDays(7);
    var opening = await LoadOpeningHoursAsync(connection, locationId, ct);

    // Appointments of other patients are not visible to the caller, so read them
    // through the specialist's own connection (read-only).
    var busy = new List<(DateTime Start, DateTime End)>();
    await using (var specialistConn = await _connectionFactory.GetAuthenticatedConnectionAsync(specialist.UserId))
    {
        busy.AddRange(await LoadAppointmentsAsync(specialistConn, specialist.SpecialistId, from, to, ct));
        busy.AddRange(await LoadUnavailabilityAsync(specialistConn, specialist.SpecialistId, from, to, ct));
    }

    // The minimum notice only applies to online booking by patients, not to specialists
    var noticeHours = applyBookingNotice ? await GetMinBookingNoticeHoursAsync(connection, ct) : 0;
    var earliestBookable = NowLocal().AddHours(noticeHours);

    var fromUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(from, DateTimeKind.Unspecified), AppTimeZone);
    var toUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(to, DateTimeKind.Unspecified), AppTimeZone);

    var (status, periods) = await _googleCalendar.GetBusyPeriodsAsync(specialist.UserId, fromUtc, toUtc);
    var calendarChecked = status == CalendarLookupStatus.Ok;
    var calendarUnavailable = status == CalendarLookupStatus.Unavailable;
    if (calendarChecked)
    {
        foreach (var (start, end) in periods)
        {
            busy.Add((
                TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(start, DateTimeKind.Utc), AppTimeZone),
                TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(end, DateTimeKind.Utc), AppTimeZone)));
        }
    }

    var days = BuildDays(from, durationQuarters, opening, busy, earliestBookable);
    if (calendarUnavailable)
    {
        // Do not present slots as free when the specialist has an agenda connection
        // but the free/busy check could not be completed.
        days = days.Select(day => day with { Slots = [] }).ToList();
    }

    return new WeekScheduleDto(from, to.AddDays(-1), durationQuarters, calendarChecked, days,
        calendarUnavailable);
}

public async Task<FollowUpContextDto?> GetFollowUpContextAsync(
    int userId, int patientId, int previousAppointmentId, CancellationToken ct)
{
    await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

    var fu = await LoadFollowUpBaseAsync(connection, userId, patientId, previousAppointmentId, ct);
    if (fu is null) return null;

    var codes = await LoadTreatmentCodesAsync(connection, fu.SpecialtyId, ct);

    return new FollowUpContextDto(
        patientId, fu.PatientName, previousAppointmentId, fu.PreviousStart, fu.SpecialtyName,
        new SpecialistListItemDto(fu.Specialist.SpecialistId, fu.Specialist.FullName), codes);
}

public async Task<WeekScheduleDto?> GetFollowUpWeekScheduleAsync(
    int userId, int patientId, int previousAppointmentId, int treatmentCodeId,
    DateTime? weekStart, CancellationToken ct)
{
    await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

    var fu = await LoadFollowUpBaseAsync(connection, userId, patientId, previousAppointmentId, ct);
    if (fu is null) return null;

    var code = await LoadTreatmentCodeAsync(connection, treatmentCodeId, fu.SpecialtyId, ct);
    if (code is null) return null;

    return await BuildWeekScheduleAsync(
        connection, fu.Specialist, fu.LocationId, code.DurationQuarters,
        NormalizeWeekStart(weekStart), applyBookingNotice: false, ct);
}
    // ---------------------------------------------------------------- slotberekening
public async Task<BookingResult> BookReferralAppointmentAsync(
    int userId, int referralTreatmentId, CreateAppointmentRequest req, CancellationToken ct)
{
    // AC 2.3.3: the patient must have accepted the privacy warning
    if (!req.AcceptsRecordAccess) return new(BookingStatus.ConsentRequired);

    await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

    var info = await LoadReferralTreatmentAsync(connection, userId, referralTreatmentId, ct);
    if (info is null) return new(BookingStatus.NotFound);

    var specialist = (await LoadSpecialistsAsync(connection, info.SpecialtyId, req.SpecialistId, ct)).FirstOrDefault();
    if (specialist is null) return new(BookingStatus.NotFound);

    var data = new BookingData(
        info.PatientId, specialist, info.LocationId, info.SpecialtyId,
    info.TreatmentCodeId, info.DurationQuarters, referralTreatmentId,
    PreviousAppointmentId: null, ToLocal(req.StartTime));

    return await BookAsync(connection, userId, data, applyBookingNotice: true,
        onCreated: async (conn, tx, _) =>
        {
            // Mark the referral treatment as scheduled; the Status = 'Open' guard blocks double submits
            await using var upd = new SqlCommand(
                "UPDATE ReferralTreatment SET Status = 'Scheduled' " +
                "WHERE ReferralTreatmentId = @Id AND Status = 'Open';", conn, tx);
            upd.Parameters.AddWithValue("@Id", referralTreatmentId);
            if (await upd.ExecuteNonQueryAsync(ct) != 1) return false;

            // Give the chosen specialist access to the record (AC 2.3.3).
            // TODO: add the other required RecordAccess columns (granted at, granted by, ...)
            await using var grant = new SqlCommand(@"
IF NOT EXISTS (SELECT 1 FROM dbo.RecordAccess
               WHERE PatientId = @PatientId AND UserId = @UserId AND RevokedAt IS NULL)
    INSERT INTO dbo.RecordAccess (PatientId, UserId, GrantedVia)
    VALUES (@PatientId, @UserId, @GrantedVia);", conn, tx);
grant.Parameters.AddWithValue("@PatientId", info.PatientId);
grant.Parameters.AddWithValue("@UserId", specialist.UserId);
grant.Parameters.AddWithValue("@GrantedVia", "Patient");
await grant.ExecuteNonQueryAsync(ct);
return true;
        }, ct);
}

public async Task<BookingResult> BookFollowUpAppointmentAsync(
    int userId, CreateFollowUpAppointmentRequest req, CancellationToken ct)
{
    await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

    var fu = await LoadFollowUpBaseAsync(connection, userId, req.PatientId, req.PreviousAppointmentId, ct);
    if (fu is null) return new(BookingStatus.NotFound);

    // The chosen code must belong to the same specialty as the previous appointment
    var code = await LoadTreatmentCodeAsync(connection, req.TreatmentCodeId, fu.SpecialtyId, ct);
    if (code is null) return new(BookingStatus.InvalidTreatmentCode);

    var data = new BookingData(
        req.PatientId, fu.Specialist, fu.LocationId, fu.SpecialtyId,
        code.TreatmentCodeId, code.DurationQuarters, ReferralTreatmentId: null,
        req.PreviousAppointmentId, ToLocal(req.StartTime));

    // RecordAccess already exists (checked in LoadFollowUpBaseAsync), no referral to update
    return await BookAsync(connection, userId, data, applyBookingNotice: false,
        onCreated: null, ct);
}

private async Task<BookingResult> BookAsync(
    SqlConnection connection, int userId, BookingData d, bool applyBookingNotice,
    Func<SqlConnection, SqlTransaction, int, Task<bool>>? onCreated, CancellationToken ct)
{
    var end = d.Start + TimeSpan.FromMinutes(SlotMinutes * d.DurationQuarters);

    // AC 2.3.2: block online booking within the notice period (patients only)
    if (applyBookingNotice)
    {
        var noticeHours = await GetMinBookingNoticeHoursAsync(connection, ct);
        if (d.Start < NowLocal().AddHours(noticeHours)) return new(BookingStatus.TooSoon);
    }

    // The requested start must be a slot the schedule would actually offer
    // (opening hours, 15-minute grid, Google Calendar, existing appointments)
    var weekFrom = NormalizeWeekStart(d.Start);
    var week = await BuildWeekScheduleAsync(
        connection, d.Specialist, d.LocationId, d.DurationQuarters, weekFrom, applyBookingNotice, ct);
    if (!week.Days.Any(day => day.Slots.Contains(d.Start))) return new(BookingStatus.SlotUnavailable);

    await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(ct);

    // Serialize bookings per specialist, so two requests cannot both pass the overlap check
    await using (var lockCmd = new SqlCommand("sp_getapplock", connection, tx))
    {
        lockCmd.CommandType = CommandType.StoredProcedure;
        lockCmd.Parameters.AddWithValue("@Resource", $"book-specialist-{d.Specialist.SpecialistId}");
        lockCmd.Parameters.AddWithValue("@LockMode", "Exclusive");
        lockCmd.Parameters.AddWithValue("@LockOwner", "Transaction");
        lockCmd.Parameters.AddWithValue("@LockTimeout", 5000);
        var ret = new SqlParameter { Direction = ParameterDirection.ReturnValue, SqlDbType = SqlDbType.Int };
        lockCmd.Parameters.Add(ret);
        await lockCmd.ExecuteNonQueryAsync(ct);
        if ((int)ret.Value < 0) return new(BookingStatus.SlotUnavailable);
    }

    // Final overlap check under the lock (read through the specialist's own connection)
    await using (var specialistConn = await _connectionFactory.GetAuthenticatedConnectionAsync(d.Specialist.UserId))
    {
        var clash =
            (await LoadAppointmentsAsync(specialistConn, d.Specialist.SpecialistId, d.Start, end, ct)).Count > 0 ||
            (await LoadUnavailabilityAsync(specialistConn, d.Specialist.SpecialistId, d.Start, end, ct)).Count > 0;
        if (clash) return new(BookingStatus.SlotUnavailable);
    }

    // Status/CreatedAt use their column defaults; EndTime is computed
    const string insertSql = @"
INSERT INTO Appointment
    (ReferralTreatmentId, PatientId, SpecialistId, FollowUpAppointmentId,
     SpecialtyId, StartTime, DurationQuarters, CreatedByUserId)
VALUES
    (@ReferralTreatmentId, @PatientId, @SpecialistId, @FollowUpAppointmentId,
     @SpecialtyId, @StartTime, @DurationQuarters, @CreatedByUserId);
SELECT CAST(SCOPE_IDENTITY() AS INT);";

    int appointmentId;
    await using (var cmd = new SqlCommand(insertSql, connection, tx))
    {
        cmd.Parameters.AddWithValue("@ReferralTreatmentId", (object?)d.ReferralTreatmentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@PatientId", d.PatientId);
        cmd.Parameters.AddWithValue("@SpecialistId", d.Specialist.SpecialistId);
        cmd.Parameters.AddWithValue("@FollowUpAppointmentId", (object?)d.PreviousAppointmentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@SpecialtyId", d.SpecialtyId);
        cmd.Parameters.AddWithValue("@StartTime", d.Start);
        cmd.Parameters.AddWithValue("@DurationQuarters", d.DurationQuarters);
        cmd.Parameters.AddWithValue("@CreatedByUserId", userId);
        appointmentId = (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // The initial treatment code goes in AppointmentTreatment (IsExtra = 0);
    // extra codes are added later when the appointment is edited (IsExtra = 1)
    await using (var cmd = new SqlCommand(@"
        INSERT INTO AppointmentTreatment (AppointmentId, TreatmentCodeId, IsExtra, AddedByUserId, Note)
            VALUES (@AppointmentId, @TreatmentCodeId, 0, @UserId, 
            (SELECT rt.Note
             FROM dbo.ReferralTreatment rt
             WHERE rt.ReferralTreatmentId = @ReferralTreatmentId));", connection, tx))
    {
        cmd.Parameters.AddWithValue("@AppointmentId", appointmentId);
        cmd.Parameters.AddWithValue("@TreatmentCodeId", d.TreatmentCodeId);
        cmd.Parameters.AddWithValue("@UserId", userId);
        cmd.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value =
        (object?)d.ReferralTreatmentId ?? DBNull.Value;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    if (onCreated is not null && !await onCreated(connection, tx, appointmentId))
        return new(BookingStatus.AlreadyScheduled); // dispose rolls the transaction back

    await tx.CommitAsync(ct);

    return new(BookingStatus.Created, new AppointmentCreatedDto(
        appointmentId, d.Start, end, d.Specialist.SpecialistId, d.Specialist.FullName));
}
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

        const string sql = @"
SELECT rt.DurationQuarters, tc.SpecialtyId, sp.LocationId, sp.[Name], tc.[Description],
       gu.FirstName + ' ' + gu.LastName AS ReferredBy, r.CreatedAt,
       r.PatientId, rt.TreatmentCodeId
FROM ReferralTreatment rt
JOIN Referral r              ON r.ReferralId = rt.ReferralId
JOIN Patient p               ON p.PatientId = r.PatientId
JOIN TreatmentCode tc        ON tc.TreatmentCodeId = rt.TreatmentCodeId
JOIN Specialty sp            ON sp.SpecialtyId = tc.SpecialtyId
JOIN GeneralPractitioner gp  ON gp.GeneralPractitionerId = r.GeneralPractitionerId
JOIN AppUser gu              ON gu.UserId = gp.UserId
WHERE rt.ReferralTreatmentId = @ReferralTreatmentId
  AND p.UserId = @UserId
  AND rt.Status = 'Open'
  AND r.ExpiresAt > dbo.GetLocalTime();";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@ReferralTreatmentId", referralTreatmentId);
        cmd.Parameters.AddWithValue("@UserId", userId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        return new ReferralTreatmentInfo(
    reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2),
    reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetDateTime(6),
    reader.GetInt32(7), reader.GetInt32(8));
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

    private static DateTime ToLocal(DateTime value) => value.Kind switch
{
    DateTimeKind.Utc => TimeZoneInfo.ConvertTimeFromUtc(value, AppTimeZone),
    DateTimeKind.Local => TimeZoneInfo.ConvertTime(value, AppTimeZone),
    _ => value, // slots are sent as local Amsterdam time without offset
};

private static async Task<FollowUpBase?> LoadFollowUpBaseAsync(
    SqlConnection conn, int userId, int patientId, int previousAppointmentId, CancellationToken ct)
{
    // AC 5.7.1: the logged-in specialist saw this patient (previous appointment is 'Completed')
    // and has active RecordAccess. Specialty comes from the initial treatment code of that appointment.
    // RecordAccess columns are an assumption: adjust to your table.
    const string sql = @"
SELECT s.SpecialistId, s.UserId, su.FirstName + ' ' + su.LastName,
       sp.SpecialtyId, sp.[Name], sp.LocationId, prev.StartTime,
       pu.FirstName + ' ' + pu.LastName
FROM Specialist s
JOIN AppUser su              ON su.UserId = s.UserId
JOIN Appointment prev        ON prev.AppointmentId = @PreviousAppointmentId
                            AND prev.SpecialistId = s.SpecialistId
                            AND prev.PatientId = @PatientId
                            AND prev.Status = 'Completed'
JOIN AppointmentTreatment apt ON apt.AppointmentId = prev.AppointmentId AND apt.IsExtra = 0
JOIN TreatmentCode tc        ON tc.TreatmentCodeId = apt.TreatmentCodeId
JOIN Specialty sp            ON sp.SpecialtyId = tc.SpecialtyId
JOIN Patient p               ON p.PatientId = prev.PatientId
JOIN AppUser pu              ON pu.UserId = p.UserId
WHERE s.UserId = @UserId
  AND EXISTS (SELECT 1 FROM SpecialistSpecialty ss
              WHERE ss.SpecialistId = s.SpecialistId AND ss.SpecialtyId = sp.SpecialtyId)
    AND EXISTS (SELECT 1 FROM dbo.RecordAccess ra
            WHERE ra.PatientId = @PatientId AND ra.UserId = s.UserId AND ra.RevokedAt IS NULL);";

    await using var cmd = new SqlCommand(sql, conn);
    cmd.Parameters.AddWithValue("@UserId", userId);
    cmd.Parameters.AddWithValue("@PatientId", patientId);
    cmd.Parameters.AddWithValue("@PreviousAppointmentId", previousAppointmentId);

    await using var reader = await cmd.ExecuteReaderAsync(ct);
    if (!await reader.ReadAsync(ct)) return null;

    return new FollowUpBase(
        new SpecialistRow(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2)),
        reader.GetInt32(3), reader.GetString(4), reader.GetInt32(5),
        reader.GetDateTime(6), reader.GetString(7));
}

private static async Task<List<TreatmentCodeListItemDto>> LoadTreatmentCodesAsync(
    SqlConnection conn, int specialtyId, CancellationToken ct)
{
    // Assumed columns: Code, DurationQuarters, IsActive. Adjust if they are named differently
    const string sql = @"
SELECT tc.TreatmentCodeId, tc.Code, tc.[Description], tc.DurationQuarters
FROM TreatmentCode tc
WHERE tc.SpecialtyId = @SpecialtyId AND tc.IsActive = 1
ORDER BY tc.Code;";

    await using var cmd = new SqlCommand(sql, conn);
    cmd.Parameters.AddWithValue("@SpecialtyId", specialtyId);

    var list = new List<TreatmentCodeListItemDto>();
    await using var reader = await cmd.ExecuteReaderAsync(ct);
    while (await reader.ReadAsync(ct))
        list.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3)));
    return list;
}

private static async Task<TreatmentCodeRow?> LoadTreatmentCodeAsync(
    SqlConnection conn, int treatmentCodeId, int specialtyId, CancellationToken ct)
{
    const string sql = @"
SELECT TreatmentCodeId, DurationQuarters
FROM TreatmentCode
WHERE TreatmentCodeId = @Id AND SpecialtyId = @SpecialtyId AND IsActive = 1;";

    await using var cmd = new SqlCommand(sql, conn);
    cmd.Parameters.AddWithValue("@Id", treatmentCodeId);
    cmd.Parameters.AddWithValue("@SpecialtyId", specialtyId);

    await using var reader = await cmd.ExecuteReaderAsync(ct);
    return await reader.ReadAsync(ct) ? new TreatmentCodeRow(reader.GetInt32(0), reader.GetInt32(1)) : null;
}

public async Task<AppointmentConfirmationMailDto?> GetConfirmationMailAsync(
    int userId, int appointmentId, CancellationToken ct)
{
    await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

    // Everything the confirmation mail needs in one query.
    // The p.UserId filter makes sure a patient can only fetch the mail data of their own appointment.
    // Adjust the AppUser/Specialist column names if they differ in your schema.
    const string sql = @"
SELECT pu.Email, pu.FirstName, a.PatientId, a.StartTime, a.EndTime,
       s.[Name], l.[Name], l.Street, l.HouseNumber, l.HouseNumberAddition, l.PostalCode, l.City,
       su.FirstName, su.LastName, tc.PreparationNote
FROM Appointment a
JOIN Patient p ON p.PatientId = a.PatientId
JOIN AppUser pu ON pu.UserId = p.UserId
JOIN Specialist sp ON sp.SpecialistId = a.SpecialistId
JOIN AppUser su ON su.UserId = sp.UserId
JOIN Specialty s ON s.SpecialtyId = a.SpecialtyId
JOIN [Location] l ON l.LocationId = s.LocationId
LEFT JOIN AppointmentTreatment apt ON apt.AppointmentId = a.AppointmentId AND apt.IsExtra = 0
LEFT JOIN TreatmentCode tc ON tc.TreatmentCodeId = apt.TreatmentCodeId
WHERE a.AppointmentId = @AppointmentId AND p.UserId = @UserId;";

    await using var cmd = new SqlCommand(sql, connection);
    cmd.Parameters.AddWithValue("@AppointmentId", appointmentId);
    cmd.Parameters.AddWithValue("@UserId", userId);

    await using var r = await cmd.ExecuteReaderAsync(ct);
    if (!await r.ReadAsync(ct)) return null;

    // Postal code is stored as CHAR(6), show it as "1234 AB"
    var postalCode = r.GetString(10).Trim();
    if (postalCode.Length == 6) postalCode = $"{postalCode[..4]} {postalCode[4..]}";

    var address = $"{r.GetString(7)} {r.GetInt32(8)}{(r.IsDBNull(9) ? "" : r.GetString(9))}, " +
                  $"{postalCode} {r.GetString(11)}";

    var details = new AppointmentMailDetails(
        Start: r.GetDateTime(3),
        End: r.GetDateTime(4),
        SpecialtyName: r.GetString(5),
        SpecialistName: $"{r.GetString(12)} {r.GetString(13)}",
        LocationName: r.GetString(6),
        Address: address,
        PreparationNote: r.IsDBNull(14) ? null : r.GetString(14));

    return new AppointmentConfirmationMailDto(
        r.GetInt32(2), r.GetString(0), r.GetString(1), details);
}
}
