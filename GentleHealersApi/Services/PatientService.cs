using System.Data;
using System.Text;
using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services
{
    public class PatientService : IPatientService
    {
        private const int MaxAgeYears = 150;
        private const int MaxSearchResults = 20;
        private const int MaxSearchTerms = 6;
        private const int MaxTermLength = 50;

        private readonly ISqlConnectionFactory _connectionFactory;

        public PatientService(ISqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<PatientCreatedDto> AddPatientAsync(CreatePatientDto dto, int practitionerUserId)
        {
            if (!IsValidBsn(dto.Bsn))
                throw new ArgumentException("Het BSN is ongeldig volgens de elfproef.");
            ValidateDateOfBirth(dto.DateOfBirth);
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(practitionerUserId);
            using var transaction = connection.BeginTransaction();
            try
            {
                var result = await AddPatientAsync(dto, practitionerUserId, connection, transaction);
                await transaction.CommitAsync();
                return result;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<PatientCreatedDto> AddPatientAsync(
            CreatePatientDto dto, int practitionerUserId,
            SqlConnection connection, SqlTransaction transaction)
        {
            if (!IsValidBsn(dto.Bsn))
                throw new ArgumentException("Het BSN is ongeldig volgens de elfproef.");
            ValidateDateOfBirth(dto.DateOfBirth);
            // 2. PracticeId
            int practiceId;
            using (var pCmd = new SqlCommand(@"
        SELECT PracticeId FROM dbo.GeneralPractitioner WHERE UserId = @UserId",
                connection, transaction))
            {
                pCmd.Parameters.AddWithValue("@UserId", practitionerUserId);
                var result = await pCmd.ExecuteScalarAsync();
                if (result == null)
                    throw new UnauthorizedAccessException("Huisarts niet gevonden of geen rechten.");
                practiceId = Convert.ToInt32(result);
            }

            // 3. User bestaat + Patient-rol (ziet nu ook de net aangemaakte user, binnen dezelfde transactie)
            using (var userCmd = new SqlCommand(@"
        SELECT COUNT(1)
        FROM dbo.AppUser u
        INNER JOIN dbo.Role r ON u.RoleId = r.RoleId
        WHERE u.UserId = @UserId AND r.Name = 'Patient'",
                connection, transaction))
            {
                userCmd.Parameters.AddWithValue("@UserId", dto.UserId);
                if (Convert.ToInt32(await userCmd.ExecuteScalarAsync()) == 0)
                    throw new ArgumentException("De gebruiker bestaat niet of heeft geen Patient-rol.");
            }

            // 4. BSN bestaat al?
            if (await ExistsAsync(connection, transaction,
                "SELECT 1 FROM dbo.Patient WHERE Bsn = @Val", "@Val", dto.Bsn))
                throw new InvalidOperationException("Er bestaat al een patiënt met dit BSN.");

            // 5. Insert Patient
            int newPatientId;
            using (var patCmd = new SqlCommand(@"
        INSERT INTO dbo.Patient (UserId, PracticeId, Bsn, DateOfBirth)
        VALUES (@UserId, @PracticeId, @Bsn, @DateOfBirth);
        SELECT SCOPE_IDENTITY();", connection, transaction))
            {
                patCmd.Parameters.AddWithValue("@UserId", dto.UserId);
                patCmd.Parameters.AddWithValue("@PracticeId", practiceId);
                patCmd.Parameters.AddWithValue("@Bsn", dto.Bsn);
                patCmd.Parameters.Add("@DateOfBirth", SqlDbType.Date)
                    .Value = dto.DateOfBirth.ToDateTime(TimeOnly.MinValue);
                newPatientId = Convert.ToInt32(await patCmd.ExecuteScalarAsync());
            }

            return new PatientCreatedDto { PatientId = newPatientId, UserId = dto.UserId };
        }

        /// <summary>
        /// Searches patients by BSN (digits only) or by first/last name.
        /// Which patients are visible is decided by the RLS policy on Patient table
        /// </summary>
        public async Task<IEnumerable<PatientSearchResultDto>> SearchPatientsAsync(string? query, int userId)
        {
            var q = query?.Trim() ?? string.Empty;

            bool isBsn = q.All(char.IsAsciiDigit);
            

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var cmd = new SqlCommand { Connection = connection };
            cmd.Parameters.Add("@Max", SqlDbType.Int).Value = MaxSearchResults;

            // The SQL text only contains fixed fragments and parameter names;
            // all user input goes through parameters.
            var sql = new StringBuilder(@"
        SELECT TOP (@Max) p.PatientId, u.FirstName, u.LastName, p.Bsn, p.DateOfBirth
        FROM dbo.Patient p
        INNER JOIN dbo.AppUser u ON u.UserId = p.UserId
        WHERE ");

            if (isBsn)
            {
                // Allow searching from 2 digits onwards using a parameterized LIKE query
                var safeBsn = q.Length > 9 ? q[..9] : q;
                sql.Append("p.Bsn LIKE @Bsn ESCAPE '\\'");
                cmd.Parameters.Add("@Bsn", SqlDbType.NVarChar, 20).Value = $"%{EscapeLike(safeBsn)}%";
            }
            else
            {
                var terms = q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                             .Take(MaxSearchTerms)
                             .Select(t => t.Length > MaxTermLength ? t[..MaxTermLength] : t)
                             .ToArray();

                for (int i = 0; i < terms.Length; i++)
                {
                    if (i > 0) sql.Append(" AND ");
                    sql.Append($"(u.FirstName LIKE @T{i} ESCAPE '\\' OR u.LastName LIKE @T{i} ESCAPE '\\')");
                    cmd.Parameters.Add($"@T{i}", SqlDbType.NVarChar, MaxTermLength * 2 + 2).Value =
                        $"%{EscapeLike(terms[i])}%";
                }
            }

            // Keep GP searches within the authenticated practitioner's own practice even
            // when row-level security is not enabled in a local or test database.
            sql.Append(@"
        AND (
            NOT EXISTS (
                SELECT 1
                FROM dbo.GeneralPractitioner ownGp
                WHERE ownGp.UserId = @UserId
            )
            OR EXISTS (
                SELECT 1
                FROM dbo.GeneralPractitioner ownGp
                WHERE ownGp.UserId = @UserId
                  AND ownGp.PracticeId = p.PracticeId
            )
        )");
            cmd.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

            sql.Append(" ORDER BY u.LastName, u.FirstName");
            cmd.CommandText = sql.ToString();

            var results = new List<PatientSearchResultDto>();
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(new PatientSearchResultDto{
                    PatientId = reader.GetInt32(reader.GetOrdinal("PatientId")),
                    FirstName = reader.GetString(reader.GetOrdinal("FirstName")),
                    LastName = reader.GetString(reader.GetOrdinal("LastName")),
                    Bsn = reader.GetString(reader.GetOrdinal("Bsn")),
                    DateOfBirth = DateOnly.FromDateTime(reader.GetDateTime(reader.GetOrdinal("DateOfBirth")))
                });
            }

            return results;
        }

        /// <summary>
        /// Nurses can search all patients for add-only record entry. This projection
        /// deliberately returns only the identity fields permitted by Story 3.6.4.
        /// Row visibility is still restricted by Patient RLS.
        /// </summary>
        public async Task<NursePatientSearchPageDto> SearchPatientsForNurseAsync(
            string? query, int userId, int page, int pageSize)
        {
            const int maximumPageSize = 50;
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, maximumPageSize);
            var offset = (long)(page - 1) * pageSize;

            var cleanQuery = query?.Trim() ?? string.Empty;
            var terms = cleanQuery
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Take(MaxSearchTerms)
                .Select(term => term.Length > MaxTermLength ? term[..MaxTermLength] : term)
                .ToArray();

            await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            await using var command = new SqlCommand { Connection = connection };
            command.Parameters.Add("@Offset", SqlDbType.BigInt).Value = offset;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = pageSize;

            var sql = new StringBuilder(@"
                SELECT COUNT_BIG(1)
                FROM dbo.Patient AS p
                INNER JOIN dbo.AppUser AS u ON u.UserId = p.UserId");

            if (terms.Length > 0)
            {
                sql.Append(" WHERE ");
                for (var i = 0; i < terms.Length; i++)
                {
                    if (i > 0) sql.Append(" AND ");
                    sql.Append($"(u.FirstName LIKE @T{i} ESCAPE '\\' OR u.LastName LIKE @T{i} ESCAPE '\\' OR u.Email LIKE @T{i} ESCAPE '\\')");
                    command.Parameters.Add($"@T{i}", SqlDbType.NVarChar, MaxTermLength * 2 + 2).Value =
                        $"%{EscapeLike(terms[i])}%";
                }
            }

            sql.Append(@";

                SELECT p.PatientId, u.FirstName, u.LastName, u.Email
                FROM dbo.Patient AS p
                INNER JOIN dbo.AppUser AS u ON u.UserId = p.UserId");

            if (terms.Length > 0)
            {
                sql.Append(" WHERE ");
                for (var i = 0; i < terms.Length; i++)
                {
                    if (i > 0) sql.Append(" AND ");
                    sql.Append($"(u.FirstName LIKE @T{i} ESCAPE '\\' OR u.LastName LIKE @T{i} ESCAPE '\\' OR u.Email LIKE @T{i} ESCAPE '\\')");
                }
            }

            sql.Append(" ORDER BY u.LastName, u.FirstName, p.PatientId OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY");
            command.CommandText = sql.ToString();

            var results = new List<NursePatientSearchResultDto>();
            await using var reader = await command.ExecuteReaderAsync();
            var totalCount = await reader.ReadAsync() ? checked((int)reader.GetInt64(0)) : 0;
            await reader.NextResultAsync();
            while (await reader.ReadAsync())
            {
                results.Add(new NursePatientSearchResultDto(
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3)));
            }

            return new NursePatientSearchPageDto(results, page, pageSize, totalCount);
        }

        public async Task<PatientRecordPatientDto?> GetPatientRecordPatientAsync(int patientId, int userId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            using var command = new SqlCommand(@"
                SELECT p.PatientId, u.FirstName, u.LastName, u.Email
                FROM dbo.Patient AS p
                INNER JOIN dbo.AppUser AS u ON u.UserId = p.UserId
                WHERE p.PatientId = @PatientId", connection);
            command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;

            using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) return null;

            return new PatientRecordPatientDto(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3));
        }

        private static string EscapeLike(string value) =>
            value.Replace("\\", "\\\\")
                 .Replace("%", "\\%")
                 .Replace("_", "\\_")
                 .Replace("[", "\\[");

        private static async Task<bool> ExistsAsync(
            SqlConnection conn, SqlTransaction tx, string query, string paramName, object value)
        {
            using var cmd = new SqlCommand(query, conn, tx);
            cmd.Parameters.AddWithValue(paramName, value);
            return await cmd.ExecuteScalarAsync() != null;
        }

        // Dutch BSN validation using the 11-proof algorithm
        private static bool IsValidBsn(string bsn)
        {
            if (string.IsNullOrWhiteSpace(bsn) ||
                bsn.Length != 9 ||
                !bsn.All(char.IsAsciiDigit))
            {
                return false;
            }

            int sum = 0;

            for (int i = 0; i < 8; i++)
            {
                sum += (bsn[i] - '0') * (9 - i);
            }

            sum -= (bsn[8] - '0');

            return sum > 0 && sum % 11 == 0;
        }

        private static void ValidateDateOfBirth(DateOnly dateOfBirth)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);

            if (dateOfBirth > today)
                throw new ArgumentException("De geboortedatum mag niet in de toekomst liggen.");

            if (dateOfBirth < today.AddYears(-MaxAgeYears))
                throw new ArgumentException($"De geboortedatum mag niet meer dan {MaxAgeYears} jaar geleden zijn.");
        }
    }
}
