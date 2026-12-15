using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services.Patient
{
    /// <summary>Lets a patient manage which care providers can access their record.</summary>
    public class PatientRecordAccessService : IPatientRecordAccessService
    {
        private readonly ISqlConnectionFactory _connectionFactory;

        public PatientRecordAccessService(ISqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        // The patient is always the logged-in user, so the PatientId is looked up via Patient.UserId

        // Practice access is not stored in RecordAccess: every active GP of the practice
        // linked to the patient (Patient.PracticeId) always has access (AC 3.3.7)
        private const string IsPracticeGpExists = @"
            EXISTS (
                SELECT 1
                FROM dbo.GeneralPractitioner gp
                WHERE gp.UserId = {0}
                AND gp.PracticeId = p.PracticeId)";

        /// <summary>AC 3.3.3: practice GPs first, then the access rows granted by the patient or the system.</summary>
        public async Task<List<RecordAccessEntryDto>> GetAccessAsync(int userId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand($@"
    SELECT x.UserId, x.FullName, x.Role, x.GrantedAt, x.GrantedVia, x.CanRevoke, x.OpenAppointmentCount
    FROM (
        SELECT u.UserId,
               u.FirstName + ' ' + u.LastName AS FullName,
               'GeneralPractitioner' AS Role,
               CAST(NULL AS datetime2) AS GrantedAt,
               'Practice' AS GrantedVia,
               CAST(0 AS bit) AS CanRevoke,
               0 AS SortGroup,
               0 AS OpenAppointmentCount
        FROM dbo.Patient p
        JOIN dbo.GeneralPractitioner gp ON gp.PracticeId = p.PracticeId
        JOIN dbo.AppUser u ON u.UserId = gp.UserId
        WHERE p.UserId = @UserId
          AND u.Status = 'Active'

        UNION ALL

        SELECT u.UserId,
               u.FirstName + ' ' + u.LastName,
               r.Name,
               ra.GrantedAt,
               ra.GrantedVia,
               CAST(1 AS bit),
               1,
               (SELECT COUNT(1)
                FROM dbo.Appointment a
                JOIN dbo.Specialist s ON s.SpecialistId = a.SpecialistId
                WHERE a.PatientId = p.PatientId
                  AND s.UserId = ra.UserId
                  AND a.Status = 'Not completed'
                  AND a.CancelledAt IS NULL
                  AND a.StartTime > dbo.GetLocalTime())
        FROM dbo.RecordAccess ra
        JOIN dbo.Patient p ON p.PatientId = ra.PatientId
        JOIN dbo.AppUser u ON u.UserId = ra.UserId
        JOIN dbo.Role r ON r.RoleId = u.RoleId
        WHERE p.UserId = @UserId
          AND ra.RevokedAt IS NULL
          AND NOT {string.Format(IsPracticeGpExists, "ra.UserId")}
    ) x
    ORDER BY x.SortGroup, x.FullName", connection);
            cmd.Parameters.AddWithValue("@UserId", userId);

            var result = new List<RecordAccessEntryDto>();
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                result.Add(new RecordAccessEntryDto
{
    UserId = reader.GetInt32(0),
    FullName = reader.GetString(1),
    Role = reader.GetString(2),
    GrantedAt = reader.IsDBNull(3) ? null : reader.GetDateTime(3),
    GrantedVia = reader.GetString(4),
    CanRevoke = reader.GetBoolean(5),
    OpenAppointmentCount = reader.GetInt32(6)
});
            }
            return result;
        }

        /// <summary>Searches active care providers that do not have access yet.</summary>
        public async Task<List<ProviderSearchResultDto>> SearchProvidersAsync(int userId, string search)
        {
            var term = search?.Trim() ?? string.Empty;
            if (term.Length < 2)
                throw new ArgumentException("Vul minimaal 2 tekens in om te zoeken.");

            // Escape LIKE wildcards in the user input
            var pattern = "%" + term.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand($@"
            SELECT TOP (20)
                   u.UserId,
                   u.FirstName + ' ' + u.LastName AS FullName,
                   r.Name AS Role
            FROM dbo.Patient p
            CROSS JOIN dbo.AppUser u
            JOIN dbo.Role r ON r.RoleId = u.RoleId
            WHERE p.UserId = @UserId
              AND r.Name IN ('GeneralPractitioner', 'Specialist', 'Nurse')
              AND u.Status = 'Active'
              AND (u.FirstName + ' ' + u.LastName) LIKE @Pattern
              AND NOT {string.Format(IsPracticeGpExists, "u.UserId")}
              AND NOT EXISTS (
                    SELECT 1
                    FROM dbo.RecordAccess ra
                    WHERE ra.PatientId = p.PatientId
                      AND ra.UserId = u.UserId
                      AND ra.RevokedAt IS NULL)
            ORDER BY u.LastName, u.FirstName", connection);
            cmd.Parameters.AddWithValue("@Pattern", pattern);
            cmd.Parameters.AddWithValue("@UserId", userId);

            var result = new List<ProviderSearchResultDto>();
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                result.Add(new ProviderSearchResultDto(
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    null)); // TODO: join Specialty once the specialist link is known
            }
            return result;
        }

        /// <summary>AC 3.3.2: grants access, stored with GrantedVia = 'Patient'.</summary>
        public async Task GrantAsync(int userId, int providerUserId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

            using var checkCmd = new SqlCommand(@"
            SELECT COUNT(1)
            FROM dbo.AppUser u
            JOIN dbo.Role r ON r.RoleId = u.RoleId
            WHERE u.UserId = @ProviderUserId
              AND u.Status = 'Active'
              AND r.Name IN ('GeneralPractitioner', 'Specialist', 'Nurse')", connection);
            checkCmd.Parameters.AddWithValue("@ProviderUserId", providerUserId);

            if ((int)(await checkCmd.ExecuteScalarAsync())! == 0)
                throw new KeyNotFoundException("Zorgverlener niet gevonden.");

            if (await IsPracticeGpAsync(connection, userId, providerUserId))
                throw new InvalidOperationException("Deze huisarts heeft al toegang via uw huisartspraktijk.");

            // GrantedAt uses its column default; the NOT EXISTS keeps one active row per patient and provider
            using var cmd = new SqlCommand(@"
            INSERT INTO dbo.RecordAccess (PatientId, UserId, GrantedVia)
            SELECT p.PatientId, @ProviderUserId, 'Patient'
            FROM dbo.Patient p
            WHERE p.UserId = @UserId
              AND NOT EXISTS (
                    SELECT 1 FROM dbo.RecordAccess ra
                    WHERE ra.PatientId = p.PatientId
                      AND ra.UserId = @ProviderUserId
                      AND ra.RevokedAt IS NULL)", connection);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@ProviderUserId", providerUserId);

            try
            {
                if (await cmd.ExecuteNonQueryAsync() == 0)
                    throw new InvalidOperationException("Deze zorgverlener heeft al toegang tot uw dossier.");
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                // Unique index on active access hit by a concurrent request
                throw new InvalidOperationException("Deze zorgverlener heeft al toegang tot uw dossier.");
            }
        }

        /// <summary>AC 3.3.4 + 3.3.7: revokes one provider, never a GP of the own practice.</summary>
        // AC 3.3.4 + 3.3.7: revoke one provider, never a GP of the own practice.
// Future open appointments with this provider are cancelled in the same transaction.
public async Task<RevokeAccessResult> RevokeAsync(int userId, int providerUserId)
{
    using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

    if (await IsPracticeGpAsync(connection, userId, providerUserId))
        throw new UnauthorizedAccessException("De toegang van uw huisartspraktijk kunt u niet opzeggen.");

    // Disposing without Commit rolls everything back
    await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();

    // The database trigger reopens eligible treatments in this transaction.
    // The Status and CancelledAt conditions protect against a concurrent change.
    int cancelled;
    await using (var cancelCmd = new SqlCommand(@"
        UPDATE a
        SET a.Status = 'Cancelled', a.CancelledAt = dbo.GetLocalTime(), a.CancelledByUserId = @UserId
        FROM dbo.Appointment a
        JOIN dbo.Patient p ON p.PatientId = a.PatientId
        JOIN dbo.Specialist s ON s.SpecialistId = a.SpecialistId
        WHERE p.UserId = @UserId
          AND s.UserId = @ProviderUserId
          AND a.Status = 'Not completed'
          AND a.CancelledAt IS NULL
          AND a.StartTime > dbo.GetLocalTime()", connection, tx))
    {
        cancelCmd.Parameters.AddWithValue("@UserId", userId);
        cancelCmd.Parameters.AddWithValue("@ProviderUserId", providerUserId);
        cancelled = await cancelCmd.ExecuteNonQueryAsync();
    }

    await using (var revokeCmd = new SqlCommand(@"
        UPDATE ra
        SET ra.RevokedAt = dbo.GetLocalTime()
        FROM dbo.RecordAccess ra
        JOIN dbo.Patient p ON p.PatientId = ra.PatientId
        WHERE p.UserId = @UserId
          AND ra.UserId = @ProviderUserId
          AND ra.RevokedAt IS NULL", connection, tx))
    {
        revokeCmd.Parameters.AddWithValue("@UserId", userId);
        revokeCmd.Parameters.AddWithValue("@ProviderUserId", providerUserId);

        if (await revokeCmd.ExecuteNonQueryAsync() == 0)
            throw new KeyNotFoundException("Deze zorgverlener heeft geen toegang tot uw dossier.");
    }

    await tx.CommitAsync();
    return new RevokeAccessResult(cancelled);
}

        // True when the provider is a GP of the practice linked to this patient
        private static async Task<bool> IsPracticeGpAsync(SqlConnection connection, int userId, int providerUserId)
        {
            using var cmd = new SqlCommand(@"
                SELECT COUNT(1)
                FROM dbo.Patient p
                JOIN dbo.GeneralPractitioner gp ON gp.PracticeId = p.PracticeId
                WHERE p.UserId = @UserId
                AND gp.UserId = @ProviderUserId", connection);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@ProviderUserId", providerUserId);

            return (int)(await cmd.ExecuteScalarAsync())! > 0;
        }
    }
}