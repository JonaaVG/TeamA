using GentleHealersApi.DTOs.User;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services
{
    public class UserService : IUserService
    {
        private readonly ISqlConnectionFactory _connectionFactory;
        private readonly IConfiguration _configuration;

        public UserService(ISqlConnectionFactory connectionFactory, IConfiguration configuration)
        {
            _connectionFactory = connectionFactory;
            _configuration = configuration;
        }

        public async Task<UserCreatedDto> CreateUserAsync(CreateUserDto dto, int practitionerUserId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(practitionerUserId);
            using var transaction = connection.BeginTransaction();
            try
            {
                var result = await CreateUserAsync(dto, connection, transaction);
                await transaction.CommitAsync();
                return result;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>
        /// Creates the user, activation token, Specialist row, and selected specialty link
        /// in one transaction so a failure cannot leave a partial Specialist account.
        /// </summary>
        public async Task<UserCreatedDto> CreateSpecialistAccountAsync(
            CreateUserDto dto, int administratorUserId, int specialtyId)
        {
            if (!string.Equals(dto.RoleName, "Specialist", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Een specialisme kan alleen aan een Specialist-account worden gekoppeld.");
            }

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(administratorUserId);
            using var transaction = connection.BeginTransaction();

            try
            {
                await using (var specialtyCommand = new SqlCommand(
                    "SELECT 1 FROM dbo.Specialty WHERE SpecialtyId = @SpecialtyId",
                    connection,
                    transaction))
                {
                    specialtyCommand.Parameters.AddWithValue("@SpecialtyId", specialtyId);
                    if (await specialtyCommand.ExecuteScalarAsync() is null)
                    {
                        throw new ArgumentException("Het gekozen specialisme bestaat niet.");
                    }
                }

                var createdUser = await CreateUserAsync(dto, connection, transaction);

                int specialistId;
                await using (var specialistCommand = new SqlCommand(
                    "INSERT INTO dbo.Specialist (UserId) OUTPUT INSERTED.SpecialistId VALUES (@UserId)",
                    connection,
                    transaction))
                {
                    specialistCommand.Parameters.AddWithValue("@UserId", createdUser.UserId);
                    specialistId = Convert.ToInt32(await specialistCommand.ExecuteScalarAsync());
                }

                await using (var linkCommand = new SqlCommand(
                    "INSERT INTO dbo.SpecialistSpecialty (SpecialistId, SpecialtyId) VALUES (@SpecialistId, @SpecialtyId)",
                    connection,
                    transaction))
                {
                    linkCommand.Parameters.AddWithValue("@SpecialistId", specialistId);
                    linkCommand.Parameters.AddWithValue("@SpecialtyId", specialtyId);
                    await linkCommand.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
                return createdUser;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>
        /// Creates the user, activation token, and GeneralPractitioner practice link
        /// in one transaction.
        /// </summary>
        public async Task<UserCreatedDto> CreateGeneralPractitionerAccountAsync(
            CreateUserDto dto, int administratorUserId, int practiceId)
        {
            if (!string.Equals(dto.RoleName, "GeneralPractitioner", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Een huisartsenpraktijk kan alleen aan een GeneralPractitioner-account worden gekoppeld.");
            }

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(administratorUserId);
            using var transaction = connection.BeginTransaction();

            try
            {
                await using (var practiceCommand = new SqlCommand(
                    "SELECT 1 FROM dbo.GeneralPractitionerPractice WHERE PracticeId = @PracticeId",
                    connection,
                    transaction))
                {
                    practiceCommand.Parameters.AddWithValue("@PracticeId", practiceId);
                    if (await practiceCommand.ExecuteScalarAsync() is null)
                    {
                        throw new ArgumentException("De gekozen huisartsenpraktijk bestaat niet.");
                    }
                }

                var createdUser = await CreateUserAsync(dto, connection, transaction);

                await using (var generalPractitionerCommand = new SqlCommand("""
                    INSERT INTO dbo.GeneralPractitioner (UserId, PracticeId)
                    VALUES (@UserId, @PracticeId);
                    """, connection, transaction))
                {
                    generalPractitionerCommand.Parameters.AddWithValue("@UserId", createdUser.UserId);
                    generalPractitionerCommand.Parameters.AddWithValue("@PracticeId", practiceId);
                    await generalPractitionerCommand.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
                return createdUser;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<List<HealthInsurerOptionDto>> GetAvailableHealthInsurersAsync(int creatorUserId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(creatorUserId);
            using var command = new SqlCommand("""
                SELECT HealthInsurerId, Name
                FROM dbo.HealthInsurer
                ORDER BY Name, HealthInsurerId;
                """, connection);
            using var reader = await command.ExecuteReaderAsync();

            var insurers = new List<HealthInsurerOptionDto>();
            while (await reader.ReadAsync())
            {
                insurers.Add(new HealthInsurerOptionDto(reader.GetInt32(0), reader.GetString(1)));
            }

            return insurers;
        }

        public async Task<UserCreatedDto> CreateHealthInsurerAccountAsync(
            CreateUserDto dto, int creatorUserId, int healthInsurerId)
        {
            if (!string.Equals(dto.RoleName, "HealthInsurer", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Een zorgverzekeraar kan alleen aan een zorgverzekeraarsaccount worden gekoppeld.");
            }

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(creatorUserId);
            using var transaction = connection.BeginTransaction();

            try
            {
                var createdUser = await CreateUserAsync(dto, connection, transaction);
                using var command = new SqlCommand("""
                    INSERT INTO dbo.HealthInsurerUser (UserId, HealthInsurerId)
                    SELECT @UserId, HealthInsurerId
                    FROM dbo.HealthInsurer
                    WHERE HealthInsurerId = @HealthInsurerId;
                    """, connection, transaction);
                command.Parameters.AddWithValue("@UserId", createdUser.UserId);
                command.Parameters.AddWithValue("@HealthInsurerId", healthInsurerId);
                if (await command.ExecuteNonQueryAsync() != 1)
                {
                    throw new ArgumentException("De gekozen zorgverzekeraar bestaat niet.");
                }

                await transaction.CommitAsync();
                return createdUser;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        // Nieuwe overload: commit/rollback gebeurt door de aanroeper
        public async Task<UserCreatedDto> CreateUserAsync(
            CreateUserDto dto, SqlConnection connection, SqlTransaction transaction)
        {
            var email = dto.Email.Trim().ToLowerInvariant();

            // 1. Email check
            using (var checkCmd = new SqlCommand(
                "SELECT COUNT(1) FROM dbo.AppUser WHERE Email = @Email", connection, transaction))
            {
                checkCmd.Parameters.AddWithValue("@Email", email);
                if (Convert.ToInt32(await checkCmd.ExecuteScalarAsync()) > 0)
                    throw new InvalidOperationException("Er bestaat al een account met dit e-mailadres.");
            }

            // 2. RoleId
            int roleId;
            using (var roleCmd = new SqlCommand(
                "SELECT RoleId FROM dbo.Role WHERE Name = @RoleName", connection, transaction))
            {
                roleCmd.Parameters.AddWithValue("@RoleName", dto.RoleName);
                var result = await roleCmd.ExecuteScalarAsync();
                if (result == null)
                    throw new ArgumentException($"De rol '{dto.RoleName}' bestaat niet.");
                roleId = (int)result;
            }

            // 3. Token
            var rawToken = TokenHelper.GenerateRawToken();
            var tokenHash = TokenHelper.HashToken(rawToken);

            // 4. Insert AppUser
            int newUserId;
            using (var userCmd = new SqlCommand(@"
        INSERT INTO dbo.AppUser (RoleId, FirstName, LastName, Email)
        VALUES (@RoleId, @FirstName, @LastName, @Email);
        SELECT SCOPE_IDENTITY();", connection, transaction))
            {
                userCmd.Parameters.AddWithValue("@RoleId", roleId);
                userCmd.Parameters.AddWithValue("@FirstName", dto.FirstName.Trim());
                userCmd.Parameters.AddWithValue("@LastName", dto.LastName.Trim());
                userCmd.Parameters.AddWithValue("@Email", email);
                try
                {
                    newUserId = Convert.ToInt32(await userCmd.ExecuteScalarAsync());
                }
                catch (SqlException exception) when (exception.Number is 2601 or 2627)
                {
                    // The unique email constraint also protects against a race between
                    // the earlier existence check and this insert.
                    throw new InvalidOperationException(
                        "Er bestaat al een account met dit e-mailadres.", exception);
                }
            }

            // 5. Insert UserToken
            using (var tokenCmd = new SqlCommand(@"
        INSERT INTO dbo.UserToken (UserId, Type, TokenHash)
        VALUES (@UserId, 'Activation', @TokenHash);", connection, transaction))
            {
                tokenCmd.Parameters.AddWithValue("@UserId", newUserId);
                tokenCmd.Parameters.AddWithValue("@TokenHash", tokenHash);
                await tokenCmd.ExecuteNonQueryAsync();
            }

            var baseUrl = _configuration["AppSettings:PortalBaseUrl"];
            return new UserCreatedDto
            {
                UserId = newUserId,
                FirstName = dto.FirstName.Trim(),
                LastName = dto.LastName.Trim(),
                Email = email,
                ActivationLink = $"{baseUrl}/activeer?token={rawToken}&email={Uri.EscapeDataString(dto.Email)}"
            };
        }

        public async Task DeleteUserAsync(int userId, int practitionerUserId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(practitionerUserId);
            using var transaction = connection.BeginTransaction();
            try
            {
                using (var tokenCmd = new SqlCommand(
                    "DELETE FROM dbo.UserToken WHERE UserId = @UserId", connection, transaction))
                {
                    tokenCmd.Parameters.AddWithValue("@UserId", userId);
                    await tokenCmd.ExecuteNonQueryAsync();
                }

                using (var userCmd = new SqlCommand(
                    "DELETE FROM dbo.AppUser WHERE UserId = @UserId", connection, transaction))
                {
                    userCmd.Parameters.AddWithValue("@UserId", userId);
                    await userCmd.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<bool> ValidateActivationTokenAsync(string email, string token)
        {
            using var connection = await _connectionFactory.GetConnectionAsync();
            var query = @"
                SELECT ut.TokenHash
                FROM dbo.UserToken ut
                JOIN dbo.AppUser au ON ut.UserId = au.UserId
                WHERE au.Email = @Email
                  AND au.Status = 'Invited'
                  AND ut.Type = 'Activation'
                  AND ut.ExpiresAt > SYSUTCDATETIME()
                  AND ut.UsedAt IS NULL";

            using var command = new SqlCommand(query, connection);
            command.Parameters.AddWithValue("@Email", email.Trim().ToLowerInvariant());

            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var storedHash = reader.GetString(0);
                if (TokenHelper.VerifyToken(token, storedHash))
                {
                    return true;
                }
            }

            return false;
        }

        public async Task<bool> SetPasswordAsync(SetPasswordDto dto)
        {
            using var connection = await _connectionFactory.GetConnectionAsync();
            var query = @"
                SELECT ut.UserTokenId, ut.TokenHash, au.UserId
                FROM dbo.UserToken ut
                INNER JOIN dbo.AppUser au ON ut.UserId = au.UserId
                WHERE au.Email = @Email
                AND au.Status = 'Invited'
                AND ut.Type = 'Activation'
                AND ut.ExpiresAt > SYSUTCDATETIME()
                AND ut.UsedAt IS NULL";

            using var command = new SqlCommand(query, connection);
            command.Parameters.AddWithValue("@Email", dto.Email.Trim().ToLowerInvariant());

            int userId;
            int tokenId;

            using (var reader = await command.ExecuteReaderAsync())
            {
                if (!await reader.ReadAsync())
                    return false;

                tokenId = reader.GetInt32(0);
                var storedHash = reader.GetString(1);
                userId = reader.GetInt32(2);

                if (!TokenHelper.VerifyToken(dto.Token, storedHash))
                    return false;
            }

            var passwordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);

            using var transaction = connection.BeginTransaction();

            try
            {
                var updateUser = @"
                    UPDATE dbo.AppUser
                    SET PasswordHash = @PasswordHash, Status = 'Active'
                    WHERE UserId = @UserId AND Status = 'Invited'";

                using (var userCommand = new SqlCommand(updateUser, connection, transaction))
                {
                    userCommand.Parameters.AddWithValue("@PasswordHash", passwordHash);
                    userCommand.Parameters.AddWithValue("@UserId", userId);
                    if (await userCommand.ExecuteNonQueryAsync() != 1)
                    {
                        await transaction.RollbackAsync();
                        return false;
                    }
                }

                var updateToken = @"
                    UPDATE dbo.UserToken
                    SET UsedAt = SYSUTCDATETIME()
                    WHERE UserTokenId = @TokenId
                      AND UsedAt IS NULL AND ExpiresAt > SYSUTCDATETIME()";

                using (var tokenCommand = new SqlCommand(updateToken, connection, transaction))
                {
                    tokenCommand.Parameters.AddWithValue("@TokenId", tokenId);
                    if (await tokenCommand.ExecuteNonQueryAsync() != 1)
                    {
                        await transaction.RollbackAsync();
                        return false;
                    }
                }

                await transaction.CommitAsync();
                return true;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
    }
}
