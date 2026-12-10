using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services.Patient
{
    public class PatientAllergyService : IPatientAllergyService
    {
        private static readonly string[] AllowedSeverities = { "Mild", "Matig", "Ernstig" };

        private readonly ISqlConnectionFactory _connectionFactory;

        public PatientAllergyService(ISqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        private const string SelectColumns =
            "AllergyId, PatientId, Substance, Severity, RegisteredAt, IsActive, StoppedAt";

        public async Task<List<PatientAllergyDto>> GetActiveAsync(int patientId, int userId)
        {
            // Row-level security filters the rows, so no extra access check is needed here
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand($@"
                SELECT {SelectColumns}
                FROM dbo.PatientAllergy
                    WHERE PatientId = @PatientId
                    ORDER BY IsActive DESC, RegisteredAt DESC, AllergyId DESC", connection);
            cmd.Parameters.AddWithValue("@PatientId", patientId);

            var result = new List<PatientAllergyDto>();
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                result.Add(Map(reader));
            return result;
        }

        public async Task<PatientAllergyDto> GetAsync(int patientId, int allergyId, int userId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand($@"
                SELECT {SelectColumns}
                FROM dbo.PatientAllergy
                WHERE AllergyId = @AllergyId AND PatientId = @PatientId", connection);
            cmd.Parameters.AddWithValue("@AllergyId", allergyId);
            cmd.Parameters.AddWithValue("@PatientId", patientId);

            using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
                throw new KeyNotFoundException("Allergie niet gevonden.");
            return Map(reader);
        }

        public async Task<int> AddAsync(int patientId, SavePatientAllergyRequest request, int userId)
        {
            var (substance, severity) = Validate(request);

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            // RegisteredAt and IsActive use their column defaults
            using var cmd = new SqlCommand(@"
                INSERT INTO dbo.PatientAllergy (PatientId, Substance, Severity, CreatedByUserId)
                OUTPUT INSERTED.AllergyId
                VALUES (@PatientId, @Substance, @Severity, @UserId)", connection);
            cmd.Parameters.AddWithValue("@PatientId", patientId);
            cmd.Parameters.AddWithValue("@Substance", substance);
            cmd.Parameters.AddWithValue("@Severity", (object?)severity ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@UserId", userId);

            return (int)(await cmd.ExecuteScalarAsync())!;
        }

        public async Task UpdateAsync(int patientId, int allergyId, SavePatientAllergyRequest request, int userId)
        {
            var (substance, severity) = Validate(request);

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand(@"
                UPDATE dbo.PatientAllergy
                SET Substance = @Substance, Severity = @Severity, 
                    IsActive = @IsActive,
                    StoppedAt = CASE WHEN @IsActive = 1 THEN NULL
                                    WHEN IsActive = 1 THEN dbo.GetLocalTime()
                                    ELSE StoppedAt END,
                    StoppedByUserId = CASE WHEN @IsActive = 1 THEN NULL
                                        WHEN IsActive = 1 THEN @UserId
                                        ELSE StoppedByUserId END
                WHERE AllergyId = @AllergyId AND PatientId = @PatientId", connection);
            cmd.Parameters.AddWithValue("@AllergyId", allergyId);
            cmd.Parameters.AddWithValue("@PatientId", patientId);
            cmd.Parameters.AddWithValue("@Substance", substance);
            cmd.Parameters.AddWithValue("@IsActive", request.IsActive);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Severity", (object?)severity ?? DBNull.Value);

            if (await cmd.ExecuteNonQueryAsync() == 0)
                throw new KeyNotFoundException("Allergie niet gevonden.");
        }

        public async Task DeactivateAsync(int patientId, int allergyId, int userId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand(@"
                UPDATE dbo.PatientAllergy
                SET IsActive = 0
                WHERE AllergyId = @AllergyId AND PatientId = @PatientId AND IsActive = 1", connection);
            cmd.Parameters.AddWithValue("@AllergyId", allergyId);
            cmd.Parameters.AddWithValue("@PatientId", patientId);

            if (await cmd.ExecuteNonQueryAsync() == 0)
                throw new KeyNotFoundException("Allergie niet gevonden.");
        }

        private static PatientAllergyDto Map(SqlDataReader reader) => new()
        {
            AllergyId = reader.GetInt32(0),
            PatientId = reader.GetInt32(1),
            Substance = reader.GetString(2),
            Severity = reader.IsDBNull(3) ? null : reader.GetString(3),
            RegisteredAt = reader.GetDateTime(4),
            IsActive = reader.GetBoolean(5),
            StoppedAt = reader.IsDBNull(6) ? null : reader.GetDateTime(6)
        };

        // Trims the input and checks it against the column lengths and the allowed severities
        private static (string Substance, string? Severity) Validate(SavePatientAllergyRequest request)
        {
            var substance = request.Substance?.Trim() ?? string.Empty;
            var severity = string.IsNullOrWhiteSpace(request.Severity) ? null : request.Severity.Trim();

            if (substance.Length is 0 or > 150)
                throw new ArgumentException("Vul een stof in van maximaal 150 tekens.");
            if (severity is not null && !AllowedSeverities.Contains(severity))
                throw new ArgumentException("Kies een geldige ernst: Mild, Matig of Ernstig.");

            return (substance, severity);
        }
    }
}