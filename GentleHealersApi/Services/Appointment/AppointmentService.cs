using System.Data.Common;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Exceptions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services;

public static class AppointmentRoles
{
    public const string Patient = "Patient";
    public const string Specialist = "Specialist";
    public const string AdministrativeStaff = "AdministrativeStaff";
}

public class AppointmentService : IAppointmentService
{
    // AC 2.4.5: a treatment code only returns to the open referral within this absolute limit,
    // counted from Referral.CreatedAt (the AC text also mentions 2 weeks; confirm which one applies)
    private const int MaxAbsoluteMonths = 2;

    // Fallback notice period in hours if ChangeCancelNoticeHours is missing or invalid in dbo.Setting
    private const int DefaultChangeCancelNoticeHours = 48;

    private readonly ISqlConnectionFactory _connectionFactory;

    public AppointmentService(ISqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    private Task<SqlConnection> OpenAsync(int userId) =>
        _connectionFactory.GetAuthenticatedConnectionAsync(userId);

    // ---------------------------------------------------------------- queries

    private const string BaseSelect = @"
SELECT a.AppointmentId, a.ReferralTreatmentId, a.PatientId, a.SpecialistId, a.FollowUpAppointmentId,
       a.StartTime, a.EndTime, a.Status,
       ISNULL(pu.FirstName + N' ' + pu.LastName, N'(naam niet beschikbaar)') AS PatientName,
       su.FirstName + N' ' + su.LastName AS SpecialistName,
       sp.Name AS SpecialtyName,
       l.Name AS LocationName,
       rt.Note AS ReferrerNote,
       CASE WHEN EXISTS (
            SELECT 1 FROM dbo.Appointment prev
            WHERE prev.PatientId = a.PatientId AND prev.SpecialistId = a.SpecialistId
              AND prev.Status = 'Completed' AND prev.AppointmentId <> a.AppointmentId)
            THEN 1 ELSE 0 END AS HasPriorCompleted
FROM dbo.Appointment a
LEFT JOIN dbo.Patient p ON p.PatientId = a.PatientId          -- LEFT: row-level security may hide the patient
LEFT JOIN dbo.AppUser pu ON pu.UserId = p.UserId
JOIN dbo.Specialist s ON s.SpecialistId = a.SpecialistId
JOIN dbo.AppUser su ON su.UserId = s.UserId
JOIN dbo.Specialty sp ON sp.SpecialtyId = a.SpecialtyId
JOIN dbo.Location l ON l.LocationId = sp.LocationId
LEFT JOIN dbo.ReferralTreatment rt ON rt.ReferralTreatmentId = a.ReferralTreatmentId
";

    private sealed record AppointmentRow(
        int Id, int? ReferralTreatmentId, int PatientId, int SpecialistId, int? FollowUpAppointmentId,
        DateTime StartTime, DateTime EndTime, string Status,
        string PatientName, string SpecialistName, string SpecialtyName, string LocationName,
        string? ReferrerNote, bool HasPriorCompleted);

    private sealed record Viewer(int UserId, string Role, int? PatientId, int? SpecialistId);

    private static AppointmentRow MapRow(DbDataReader r) => new(
        r.GetInt32(0),
        r.IsDBNull(1) ? null : r.GetInt32(1),
        r.GetInt32(2),
        r.GetInt32(3),
        r.IsDBNull(4) ? null : r.GetInt32(4),
        r.GetDateTime(5),
        r.GetDateTime(6),
        r.GetString(7),
        r.GetString(8),
        r.GetString(9),
        r.GetString(10),
        r.GetString(11),
        r.IsDBNull(12) ? null : r.GetString(12),
        r.GetInt32(13) == 1);

    private async Task<TimeSpan> GetCancelLimitAsync(SqlConnection conn, SqlTransaction? tx = null)
    {
        // Read the configured notice window from dbo.Setting so changes in the database take effect immediately
        const string sql = "SELECT SettingValue FROM dbo.Setting WHERE SettingKey = @key";

        await using var cmd = new SqlCommand(sql, conn, tx);
        cmd.Parameters.AddWithValue("@key", "ChangeCancelNoticeHours");

        var raw = await cmd.ExecuteScalarAsync() as string;
        if (double.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var hours) && hours >= 0)
            return TimeSpan.FromHours(hours);

        return TimeSpan.FromHours(DefaultChangeCancelNoticeHours);
    }

    private async Task<Viewer> ResolveViewerAsync(SqlConnection conn, int userId, SqlTransaction? tx = null)
    {
        // Resolve the user's current role from the database so rules stay aligned with DB state
        const string roleSql = @"
SELECT TOP 1 r.Name
FROM dbo.AppUser u
JOIN dbo.Role r ON r.RoleId = u.RoleId
WHERE u.UserId = @userId";

        string role;
        await using (var roleCmd = new SqlCommand(roleSql, conn, tx))
        {
            roleCmd.Parameters.AddWithValue("@userId", userId);
            role = await roleCmd.ExecuteScalarAsync() as string
                   ?? throw new AppointmentForbiddenException("User role could not be resolved.");
        }

        int? patientId = null;
        int? specialistId = null;

        if (role == AppointmentRoles.Patient || role == AppointmentRoles.Specialist)
        {
            var idSql = role == AppointmentRoles.Patient
                ? "SELECT PatientId FROM dbo.Patient WHERE UserId = @userId"
                : "SELECT SpecialistId FROM dbo.Specialist WHERE UserId = @userId";

            await using var cmd = new SqlCommand(idSql, conn, tx);
            cmd.Parameters.AddWithValue("@userId", userId);
            var result = await cmd.ExecuteScalarAsync();
            if (result is int id)
            {
                if (role == AppointmentRoles.Patient) patientId = id;
                else specialistId = id;
            }
        }

        return new Viewer(userId, role, patientId, specialistId);
    }

    private async Task<AppointmentRow?> LoadRowAsync(SqlConnection conn, SqlTransaction? tx, int appointmentId)
    {
        await using var cmd = new SqlCommand(BaseSelect + " WHERE a.AppointmentId = @id", conn, tx);
        cmd.Parameters.AddWithValue("@id", appointmentId);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? MapRow(reader) : null;
    }

    private async Task<Dictionary<int, List<AppointmentTreatmentDto>>> LoadTreatmentsAsync(
        SqlConnection conn, IReadOnlyCollection<int> appointmentIds)
    {
        var result = new Dictionary<int, List<AppointmentTreatmentDto>>();
        if (appointmentIds.Count == 0) return result;

        var names = appointmentIds.Select((_, i) => $"@i{i}").ToList();
        var sql = $@"
SELECT att.AppointmentId, att.TreatmentCodeId, tc.CareCode, tc.Description, att.IsExtra, att.AddedAt,
       u.FirstName + N' ' + u.LastName AS AddedByName
FROM dbo.AppointmentTreatment att
JOIN dbo.TreatmentCode tc ON tc.TreatmentCodeId = att.TreatmentCodeId
JOIN dbo.AppUser u ON u.UserId = att.AddedByUserId
WHERE att.AppointmentId IN ({string.Join(", ", names)})
ORDER BY att.IsExtra, att.AppointmentTreatmentId";

        await using var cmd = new SqlCommand(sql, conn);
        var index = 0;
        foreach (var id in appointmentIds) cmd.Parameters.AddWithValue(names[index++], id);

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var appointmentId = r.GetInt32(0);
            if (!result.TryGetValue(appointmentId, out var list))
                result[appointmentId] = list = new List<AppointmentTreatmentDto>();

            list.Add(new AppointmentTreatmentDto(
                r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetBoolean(4),
                r.GetString(6), r.GetDateTime(5)));
        }

        return result;
    }

    private async Task<List<AppointmentDto>> LoadAsync(
        SqlConnection conn, Viewer viewer, string where, Action<SqlParameterCollection> addParameters)
    {
        var now = DateTime.Now; // the database stores local time (dbo.GetLocalTime())
        var cancelLimit = await GetCancelLimitAsync(conn);
        var rows = new List<AppointmentRow>();

        await using (var cmd = new SqlCommand(BaseSelect + where + " ORDER BY a.StartTime", conn))
        {
            addParameters(cmd.Parameters);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync()) rows.Add(MapRow(reader));
        }

        var treatments = await LoadTreatmentsAsync(conn, rows.Select(x => x.Id).ToList());

        return rows.Select(row => new AppointmentDto(
            row.Id, row.ReferralTreatmentId, row.StartTime, row.EndTime, row.Status,
            row.PatientName, row.SpecialistName, row.SpecialtyName, row.LocationName, row.ReferrerNote,
            treatments.TryGetValue(row.Id, out var list) ? list : new List<AppointmentTreatmentDto>(),
            BuildActions(row, viewer, now, cancelLimit))).ToList();
    }

    public async Task<IReadOnlyList<AppointmentDto>> GetMineAsync(int userId)
    {
        await using var conn = await OpenAsync(userId);
        var viewer = await ResolveViewerAsync(conn, userId);
        if (viewer.PatientId is null) throw new AppointmentForbiddenException();

        return await LoadAsync(conn, viewer, " WHERE a.PatientId = @patientId",
            p => p.AddWithValue("@patientId", viewer.PatientId.Value));
    }

    public async Task<IReadOnlyList<AppointmentDto>> GetForPatientAsync(int userId, int patientId)
    {
        await using var conn = await OpenAsync(userId);
        var viewer = await ResolveViewerAsync(conn, userId);

        // A patient may only open their own overview; administrative staff may open any
        if (viewer.Role == AppointmentRoles.Patient && viewer.PatientId != patientId)
            throw new AppointmentForbiddenException();

        return await LoadAsync(conn, viewer, " WHERE a.PatientId = @patientId",
            p => p.AddWithValue("@patientId", patientId));
    }

    public async Task<AgendaDto> GetAgendaAsync(int userId, int? specialistId, DateTimeOffset from, DateTimeOffset to)
    {
        await using var conn = await OpenAsync(userId);
        var viewer = await ResolveViewerAsync(conn, userId);

        if (viewer.SpecialistId is null) throw new AppointmentForbiddenException();

        // AC 5.5.3: never open the agenda of another specialist
        if (specialistId is not null && specialistId != viewer.SpecialistId)
            throw new AppointmentForbiddenException("U heeft geen toegang tot de agenda van een andere specialist.");

        if (from == DateTimeOffset.MinValue || to == DateTimeOffset.MinValue || to <= from)
            throw new AppointmentRuleException("Ongeldig datumbereik voor de agenda.");

        var localFrom = from.LocalDateTime;
        var localTo = to.LocalDateTime;

        // Cancelled appointments are left out: their time slot is free again
        var appointments = await LoadAsync(conn, viewer,
            " WHERE a.SpecialistId = @specialistId AND a.CancelledAt IS NULL AND a.StartTime >= @from AND a.StartTime < @to",
            p =>
            {
                p.AddWithValue("@specialistId", viewer.SpecialistId.Value);
                p.AddWithValue("@from", localFrom);
                p.AddWithValue("@to", localTo);
            });

        var unavailability = new List<UnavailabilityDto>();
        await using (var cmd = new SqlCommand(@"
SELECT SpecialistUnavailabilityId, FromTime, ToTime, Reason
FROM dbo.SpecialistUnavailability
WHERE SpecialistId = @specialistId AND FromTime < @to AND ToTime > @from
ORDER BY FromTime", conn))
        {
            cmd.Parameters.AddWithValue("@specialistId", viewer.SpecialistId.Value);
            cmd.Parameters.AddWithValue("@from", localFrom);
            cmd.Parameters.AddWithValue("@to", localTo);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                unavailability.Add(new UnavailabilityDto(
                    r.GetInt32(0), r.GetDateTime(1), r.GetDateTime(2), r.IsDBNull(3) ? null : r.GetString(3)));
        }

        return new AgendaDto(appointments, unavailability);
    }

    // ------------------------------------------------------------------ rules

    private static bool IsInvolved(AppointmentRow a, Viewer v) =>
        v.Role == AppointmentRoles.AdministrativeStaff
        || (v.Role == AppointmentRoles.Patient && v.PatientId == a.PatientId)
        || (v.Role == AppointmentRoles.Specialist && v.SpecialistId == a.SpecialistId);

    private static void EnsureInvolved(AppointmentRow a, Viewer v)
    {
        if (!IsInvolved(a, v)) throw new AppointmentForbiddenException();
    }

    private static AppointmentActionsDto BuildActions(AppointmentRow a, Viewer v, DateTime now, TimeSpan cancelLimit)
    {
        var isOpen = a.Status == "Not completed";
        var started = a.StartTime <= now;
        var withinNotice = a.StartTime - now <= cancelLimit;

        var isAdmin = v.Role == AppointmentRoles.AdministrativeStaff;
        var isOwnPatient = v.Role == AppointmentRoles.Patient && v.PatientId == a.PatientId;
        var isOwnSpecialist = v.Role == AppointmentRoles.Specialist && v.SpecialistId == a.SpecialistId;
        var limitedRole = isOwnPatient || isOwnSpecialist;

        var cancellableState = isOpen && !started;

        var canCancel = cancellableState && (isAdmin || (limitedRole && !withinNotice));
        string? blockedReason = cancellableState && limitedRole && withinNotice ? "WithinNoticeWindow" : null;

        // Only the patient reschedules, and only appointments that came from a referral
        var canReschedule = isOwnPatient && cancellableState && !withinNotice && a.ReferralTreatmentId is not null;

        // Status can only be set once the appointment has started
        var canChangeStatus = isOpen && started && (isAdmin || isOwnSpecialist);

        // "During or right after the appointment": by the treating specialist only
        var canAddTreatmentCode = isOwnSpecialist && started && (a.Status == "Not completed" || a.Status == "Completed");

        var canPlanFollowUp = isOwnSpecialist && a.Status == "Completed" && a.FollowUpAppointmentId is null;

        // AC 5.1.2 / 2.4.4: access is revoked automatically without a prior completed appointment;
        // with one, only the patient is asked
        var revokesAutomatically = canCancel && !a.HasPriorCompleted;
        var asksRevokeAccess = canCancel && isOwnPatient && a.HasPriorCompleted;

        return new AppointmentActionsDto(
            canCancel, blockedReason, canReschedule, canChangeStatus, canAddTreatmentCode,
            canPlanFollowUp, asksRevokeAccess, revokesAutomatically);
    }

    private static string CancelBlockedMessage(AppointmentActionsDto actions, Viewer viewer, double noticeHours)
    {
        if (actions.CancelBlockedReason == "WithinNoticeWindow")
        {
            return viewer.Role == AppointmentRoles.Specialist
                ? $"Binnen {noticeHours:0.#} uur voor de afspraak kunt u niet zelf annuleren. Neem contact op met een administratief medewerker."
                : $"Binnen {noticeHours:0.#} uur voor de afspraak kunt u niet meer annuleren of verzetten. Komt u niet opdagen, dan ontvangt u een rekening.";
        }

        return "Deze afspraak kan niet meer worden geannuleerd.";
    }

    // --------------------------------------------------------------- commands

    public async Task<CancelAppointmentResult> CancelAsync(int userId, int appointmentId, bool revokeAccess)
    {
        await using var conn = await OpenAsync(userId);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        var viewer = await ResolveViewerAsync(conn, userId, tx);
        var cancelLimit = await GetCancelLimitAsync(conn, tx);

        var row = await LoadRowAsync(conn, tx, appointmentId) ?? throw new AppointmentNotFoundException();
        EnsureInvolved(row, viewer);

        var actions = BuildActions(row, viewer, DateTime.Now, cancelLimit);
        if (!actions.CanCancel)
            throw new AppointmentRuleException(CancelBlockedMessage(actions, viewer, cancelLimit.TotalHours));

        // 1. Cancel; the Status = 'Not completed' condition protects against a concurrent change
        await using (var cmd = new SqlCommand(@"
UPDATE dbo.Appointment
SET Status = 'Cancelled', CancelledAt = dbo.GetLocalTime(), CancelledByUserId = @userId
WHERE AppointmentId = @id AND Status = 'Not completed' AND CancelledAt IS NULL", conn, tx))
        {
            cmd.Parameters.AddWithValue("@userId", userId);
            cmd.Parameters.AddWithValue("@id", appointmentId);
            if (await cmd.ExecuteNonQueryAsync() == 0)
                throw new AppointmentRuleException("Deze afspraak is intussen gewijzigd. Vernieuw de pagina.");
        }

        // 2. Treatment code returns to the open referral, but only within the absolute limit
        if (row.ReferralTreatmentId is not null)
        {
            await using var cmd = new SqlCommand(@"
UPDATE rt
SET rt.Status = CASE WHEN dbo.GetLocalTime() <= DATEADD(MONTH, @months, r.CreatedAt) THEN 'Open' ELSE 'Closed' END
FROM dbo.ReferralTreatment rt
JOIN dbo.Referral r ON r.ReferralId = rt.ReferralId
WHERE rt.ReferralTreatmentId = @referralTreatmentId AND rt.Status = 'Scheduled'", conn, tx);
            cmd.Parameters.AddWithValue("@months", MaxAbsoluteMonths);
            cmd.Parameters.AddWithValue("@referralTreatmentId", row.ReferralTreatmentId.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        // 3. Look up the patient for the cancellation e-mail BEFORE access is revoked (row-level security)
        string? patientEmail = null;
        await using (var cmd = new SqlCommand(@"
SELECT u.Email FROM dbo.Patient p JOIN dbo.AppUser u ON u.UserId = p.UserId
WHERE p.PatientId = @patientId", conn, tx))
        {
            cmd.Parameters.AddWithValue("@patientId", row.PatientId);
            patientEmail = await cmd.ExecuteScalarAsync() as string;
        }

        // 4. Dossier access: automatic without prior completed appointment, otherwise only if the patient chose so
        var force = viewer.Role == AppointmentRoles.Patient && revokeAccess && row.HasPriorCompleted;
        var revoke = !row.HasPriorCompleted || force;
        if (revoke)
        {
            // Automatic revoke is skipped while another open appointment with this specialist exists
            await using var cmd = new SqlCommand(@"
UPDATE ra
SET ra.RevokedAt = dbo.GetLocalTime()
FROM dbo.RecordAccess ra
WHERE ra.PatientId = @patientId
  AND ra.UserId = (SELECT s.UserId FROM dbo.Specialist s WHERE s.SpecialistId = @specialistId)
  AND ra.RevokedAt IS NULL
  AND (@force = 1 OR NOT EXISTS (
        SELECT 1 FROM dbo.Appointment o
        WHERE o.PatientId = @patientId AND o.SpecialistId = @specialistId
          AND o.Status = 'Not completed' AND o.AppointmentId <> @id))", conn, tx);
            cmd.Parameters.AddWithValue("@patientId", row.PatientId);
            cmd.Parameters.AddWithValue("@specialistId", row.SpecialistId);
            cmd.Parameters.AddWithValue("@force", force ? 1 : 0);
            cmd.Parameters.AddWithValue("@id", appointmentId);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();

        return new CancelAppointmentResult(
            row.PatientId, patientEmail, row.PatientName, row.SpecialistName, row.SpecialtyName, row.StartTime);
    }

    public async Task ChangeStatusAsync(int userId, int appointmentId, string status)
    {
        // Cancelling has side effects and goes through CancelAsync
        if (status != "Completed" && status != "No show")
            throw new AppointmentRuleException("Ongeldige status.");

        await using var conn = await OpenAsync(userId);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        var viewer = await ResolveViewerAsync(conn, userId, tx);
        var cancelLimit = await GetCancelLimitAsync(conn, tx);

        if (viewer.Role == AppointmentRoles.Patient) throw new AppointmentForbiddenException();

        var row = await LoadRowAsync(conn, tx, appointmentId) ?? throw new AppointmentNotFoundException();
        EnsureInvolved(row, viewer);

        var actions = BuildActions(row, viewer, DateTime.Now, cancelLimit);
        if (!actions.CanChangeStatus)
        {
            throw new AppointmentRuleException(row.Status != "Not completed"
                ? "De status van deze afspraak kan niet meer worden gewijzigd."
                : "De status kan pas worden gewijzigd nadat de afspraak is begonnen.");
        }

        await using (var cmd = new SqlCommand(
            "UPDATE dbo.Appointment SET Status = @status WHERE AppointmentId = @id AND Status = 'Not completed'", conn, tx))
        {
            cmd.Parameters.AddWithValue("@status", status);
            cmd.Parameters.AddWithValue("@id", appointmentId);
            if (await cmd.ExecuteNonQueryAsync() == 0)
                throw new AppointmentRuleException("Deze afspraak is intussen gewijzigd. Vernieuw de pagina.");
        }

        // The referral treatment is done once the care was given.
        // What a "No show" means for the referral treatment is not defined in the stories yet.
        if (status == "Completed" && row.ReferralTreatmentId is not null)
        {
            await using var cmd = new SqlCommand(
                "UPDATE dbo.ReferralTreatment SET Status = 'Completed' WHERE ReferralTreatmentId = @rt AND Status = 'Scheduled'",
                conn, tx);
            cmd.Parameters.AddWithValue("@rt", row.ReferralTreatmentId.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task AddTreatmentCodeAsync(int userId, int appointmentId, int treatmentCodeId)
    {
        await using var conn = await OpenAsync(userId);
        var viewer = await ResolveViewerAsync(conn, userId);
        var cancelLimit = await GetCancelLimitAsync(conn);

        if (viewer.Role != AppointmentRoles.Specialist) throw new AppointmentForbiddenException();

        var row = await LoadRowAsync(conn, null, appointmentId) ?? throw new AppointmentNotFoundException();
        EnsureInvolved(row, viewer);

        // AC 5.2.1: only the treating specialist; start time and duration stay untouched
        if (!BuildActions(row, viewer, DateTime.Now, cancelLimit).CanAddTreatmentCode)
            throw new AppointmentRuleException("Aan deze afspraak kan nu geen behandelcode worden toegevoegd.");

        await using (var cmd = new SqlCommand(
            "SELECT COUNT(*) FROM dbo.TreatmentCode WHERE TreatmentCodeId = @code AND IsActive = 1", conn))
        {
            cmd.Parameters.AddWithValue("@code", treatmentCodeId);
            if ((int)(await cmd.ExecuteScalarAsync() ?? 0) == 0)
                throw new AppointmentRuleException("Deze behandelcode bestaat niet of is niet actief.");
        }

        await using (var cmd = new SqlCommand(@"
IF EXISTS (SELECT 1 FROM dbo.AppointmentTreatment WHERE AppointmentId = @id AND TreatmentCodeId = @code)
    SELECT 0
ELSE
BEGIN
    INSERT INTO dbo.AppointmentTreatment (AppointmentId, TreatmentCodeId, IsExtra, AddedByUserId)
    VALUES (@id, @code, 1, @userId);
    SELECT 1
END", conn))
        {
            cmd.Parameters.AddWithValue("@id", appointmentId);
            cmd.Parameters.AddWithValue("@code", treatmentCodeId);
            cmd.Parameters.AddWithValue("@userId", userId);
            if ((int)(await cmd.ExecuteScalarAsync() ?? 0) == 0)
                throw new AppointmentRuleException("Deze behandelcode is al aan de afspraak toegevoegd.");
        }
    }
}