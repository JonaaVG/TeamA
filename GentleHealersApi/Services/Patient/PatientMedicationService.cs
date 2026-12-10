using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services.Patient
{
    public class PatientMedicationService : IPatientMedicationService
    {
        private readonly ISqlConnectionFactory _connectionFactory;

        public PatientMedicationService(ISqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        private const string SelectColumns =
            "MedicationId, PatientId, MedicationName, Dosage, Frequency, PrescribedAt, IsActive, StoppedAt";

        public async Task<List<PatientMedicationDto>> GetActiveAsync(int patientId, int userId)
        {
            // Row-level security filters the rows, so no extra access check is needed here
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand($@"
                SELECT {SelectColumns}
                FROM dbo.PatientMedication
                WHERE PatientId = @PatientId
                ORDER BY IsActive DESC, PrescribedAt DESC, MedicationId DESC", connection);
            cmd.Parameters.AddWithValue("@PatientId", patientId);

            var result = new List<PatientMedicationDto>();
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                result.Add(Map(reader));
            return result;
        }

        public async Task<PatientMedicationDto> GetAsync(int patientId, int medicationId, int userId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand($@"
                SELECT {SelectColumns}
                FROM dbo.PatientMedication
                WHERE MedicationId = @MedicationId AND PatientId = @PatientId", connection);
            cmd.Parameters.AddWithValue("@MedicationId", medicationId);
            cmd.Parameters.AddWithValue("@PatientId", patientId);

            using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
                throw new KeyNotFoundException("Medicijn niet gevonden.");
            return Map(reader);
        }

        public async Task<int> AddAsync(int patientId, SavePatientMedicationRequest request, int userId)
        {
            var (name, dosage, frequency) = Validate(request);

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            // PrescribedAt and IsActive use their column defaults
            using var cmd = new SqlCommand(@"
                INSERT INTO dbo.PatientMedication (PatientId, MedicationName, Dosage, Frequency, CreatedByUserId)
                OUTPUT INSERTED.MedicationId
                VALUES (@PatientId, @MedicationName, @Dosage, @Frequency, @UserId)", connection);
            cmd.Parameters.AddWithValue("@PatientId", patientId);
            cmd.Parameters.AddWithValue("@MedicationName", name);
            cmd.Parameters.AddWithValue("@Dosage", dosage);
            cmd.Parameters.AddWithValue("@Frequency", frequency);
            cmd.Parameters.AddWithValue("@UserId", userId);

            return (int)(await cmd.ExecuteScalarAsync())!;
        }

        public async Task UpdateAsync(int patientId, int medicationId, SavePatientMedicationRequest request, int userId)
        {
            var (name, dosage, frequency) = Validate(request);

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand(@"
                UPDATE dbo.PatientMedication
                SET MedicationName = @MedicationName, Dosage = @Dosage, Frequency = @Frequency,
                    IsActive = @IsActive,
                    StoppedAt = CASE WHEN @IsActive = 1 THEN NULL
                                    WHEN IsActive = 1 THEN dbo.GetLocalTime()
                                    ELSE StoppedAt END,
                    StoppedByUserId = CASE WHEN @IsActive = 1 THEN NULL
                                        WHEN IsActive = 1 THEN @UserId
                                        ELSE StoppedByUserId END
                WHERE MedicationId = @MedicationId AND PatientId = @PatientId", connection);
            cmd.Parameters.AddWithValue("@MedicationId", medicationId);
            cmd.Parameters.AddWithValue("@PatientId", patientId);
            cmd.Parameters.AddWithValue("@MedicationName", name);
            cmd.Parameters.AddWithValue("@Dosage", dosage);
            cmd.Parameters.AddWithValue("@Frequency", frequency);
            cmd.Parameters.AddWithValue("@IsActive", request.IsActive);
            cmd.Parameters.AddWithValue("@UserId", userId);

            if (await cmd.ExecuteNonQueryAsync() == 0)
                throw new KeyNotFoundException("Medicijn niet gevonden.");
        }

        public async Task DeactivateAsync(int patientId, int medicationId, int userId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand(@"
                UPDATE dbo.PatientMedication
                SET IsActive = 0, StoppedAt = dbo.GetLocalTime(), StoppedByUserId = @UserId
                WHERE MedicationId = @MedicationId AND PatientId = @PatientId AND IsActive = 1", connection);
            cmd.Parameters.AddWithValue("@MedicationId", medicationId);
            cmd.Parameters.AddWithValue("@PatientId", patientId);
            cmd.Parameters.AddWithValue("@UserId", userId);

            if (await cmd.ExecuteNonQueryAsync() == 0)
                throw new KeyNotFoundException("Medicijn niet gevonden.");
        }

        private static PatientMedicationDto Map(SqlDataReader reader) => new()
        {
            MedicationId = reader.GetInt32(0),
            PatientId = reader.GetInt32(1),
            MedicationName = reader.GetString(2),
            Dosage = reader.GetString(3),
            Frequency = reader.GetString(4),
            PrescribedAt = reader.GetDateTime(5),
            IsActive = reader.GetBoolean(6),
            StoppedAt = reader.IsDBNull(7) ? null : reader.GetDateTime(7)
        };

        // Trims the input and checks it against the column lengths
        private static (string Name, string Dosage, string Frequency) Validate(SavePatientMedicationRequest request)
        {
            var name = request.MedicationName?.Trim() ?? string.Empty;
            var dosage = request.Dosage?.Trim() ?? string.Empty;
            var frequency = request.Frequency?.Trim() ?? string.Empty;

            if (name.Length is 0 or > 150)
                throw new ArgumentException("Vul een medicijnnaam in van maximaal 150 tekens.");
            if (dosage.Length is 0 or > 50)
                throw new ArgumentException("Vul een dosering in van maximaal 50 tekens.");
            if (frequency.Length is 0 or > 50)
                throw new ArgumentException("Vul een frequentie in van maximaal 50 tekens.");

            return (name, dosage, frequency);
        }
    }
}