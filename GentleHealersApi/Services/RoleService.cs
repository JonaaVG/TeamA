using GentleHealersApi.DTOs;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;
using System.Data;

namespace GentleHealersApi.Services
{
    /// <summary>Performs role and account-status operations using SQL Server.</summary>
    public class RoleService : IRoleService
    {
        /// <summary>The connection string used to access the application database.</summary>
        private readonly string _connectionString;

        /// <summary>Creates the service with the configured default database connection.</summary>
        /// <param name="configuration">Application configuration containing the connection string.</param>
        public RoleService(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection");
        }

        /// <summary>Loads all roles, ordered alphabetically by name.</summary>
        /// <returns>A list of role identifiers and names.</returns>
        public async Task<List<RoleDto>> GetAllRolesAsync()
        {
            var roles = new List<RoleDto>();

            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            const string sql =
                "SELECT RoleId, Name FROM dbo.Role ORDER BY Name";

            await using var command = new SqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                roles.Add(new RoleDto
                {
                    RoleId = reader.GetInt32(0),
                    Name = reader.GetString(1)
                });
            }

            return roles;
        }

        /// <summary>Loads the role choices allowed for staff-account creation.</summary>
        public async Task<List<RoleDto>> GetAccountCreationRolesAsync()
        {
            var roles = new List<RoleDto>();

            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = """
                SELECT RoleId, Name
                FROM dbo.Role
                WHERE Name IN (
                    N'SystemAdministrator',
                    N'GeneralPractitioner',
                    N'Specialist',
                    N'Nurse',
                    N'AdministrativeStaff',
                    N'HealthInsurer'
                )
                ORDER BY Name;
                """;

            await using var command = new SqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                roles.Add(new RoleDto
                {
                    RoleId = reader.GetInt32(0),
                    Name = reader.GetString(1)
                });
            }

            return roles;
        }

        /// <summary>Loads users with their assigned role and account status.</summary>
        /// <returns>A user list ordered by last name and first name.</returns>
        public async Task<List<UserRoleDto>> GetAllUsersAsync()
        {
            var users = new List<UserRoleDto>();

            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = """
        SELECT u.UserId, u.FirstName, u.LastName, u.Email,
        r.RoleId, r.Name AS RoleName, u.Status
        FROM dbo.AppUser AS u
        INNER JOIN dbo.Role AS r ON r.RoleId = u.RoleId
        ORDER BY u.LastName, u.FirstName;
        """;

            await using var command = new SqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                users.Add(new UserRoleDto
                {
                    UserId = reader.GetInt32(reader.GetOrdinal("UserId")),
                    FirstName = reader.GetString(reader.GetOrdinal("FirstName")),
                    LastName = reader.GetString(reader.GetOrdinal("LastName")),
                    Email = reader.GetString(reader.GetOrdinal("Email")),
                    RoleId = reader.GetInt32(reader.GetOrdinal("RoleId")),
                    RoleName = reader.GetString(reader.GetOrdinal("RoleName")),
                    Status = reader.GetString(reader.GetOrdinal("Status"))
                });
            }

            return users;
        }

        /// <summary>Assigns a role when both the user and role exist.</summary>
        /// <param name="userId">The user to update.</param>
        /// <param name="roleId">The existing role to assign.</param>
        /// <returns>True if a row was updated; otherwise, false.</returns>
        public async Task<bool> ChangeRoleAsync(int userId, int roleId)
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction();

            try
            {
                const string getRoleSql = "SELECT Name FROM dbo.Role WHERE RoleId = @RoleId;";
                await using var roleCommand = new SqlCommand(getRoleSql, connection, transaction);
                roleCommand.Parameters.Add("@RoleId", SqlDbType.Int).Value = roleId;
                var roleName = await roleCommand.ExecuteScalarAsync() as string;

                if (roleName is null)
                {
                    await transaction.RollbackAsync();
                    return false;
                }

                // A specialist row is referenced by appointments and must remain
                // available while any appointment history points to it.
                if (!string.Equals(roleName, "Specialist", StringComparison.OrdinalIgnoreCase))
                {
                    const string appointmentCheckSql = """
                        SELECT CASE WHEN EXISTS (
                            SELECT 1
                            FROM dbo.Specialist AS s WITH (UPDLOCK, HOLDLOCK)
                            INNER JOIN dbo.Appointment AS a ON a.SpecialistId = s.SpecialistId
                            WHERE s.UserId = @UserId
                        ) THEN 1 ELSE 0 END;
                        """;

                    await using var appointmentCheck = new SqlCommand(appointmentCheckSql, connection, transaction);
                    appointmentCheck.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                    var hasAppointments = Convert.ToInt32(await appointmentCheck.ExecuteScalarAsync()) == 1;

                    if (hasAppointments)
                    {
                        throw new InvalidOperationException(
                            "De rol kan niet worden gewijzigd: deze specialist heeft afspraken in het systeem.");
                    }
                }

                const string updateUserSql = """
                    UPDATE dbo.AppUser
                    SET RoleId = @RoleId
                    WHERE UserId = @UserId;
                    """;

                await using var updateCommand = new SqlCommand(updateUserSql, connection, transaction);
                updateCommand.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                updateCommand.Parameters.Add("@RoleId", SqlDbType.Int).Value = roleId;

                if (await updateCommand.ExecuteNonQueryAsync() == 0)
                {
                    await transaction.RollbackAsync();
                    return false;
                }

                if (string.Equals(roleName, "Specialist", StringComparison.OrdinalIgnoreCase))
                {
                    const string ensureSpecialistSql = """
                        IF NOT EXISTS (
                            SELECT 1
                            FROM dbo.Specialist WITH (UPDLOCK, HOLDLOCK)
                            WHERE UserId = @UserId
                        )
                        BEGIN
                            INSERT INTO dbo.Specialist (UserId)
                            VALUES (@UserId);
                        END;
                        """;

                    await using var specialistCommand = new SqlCommand(ensureSpecialistSql, connection, transaction);
                    specialistCommand.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                    await specialistCommand.ExecuteNonQueryAsync();
                }
                else
                {
                    // Remove specialist-only data only after confirming there are no appointments.
                    const string removeSpecialistDataSql = """
                        DELETE ss
                        FROM dbo.SpecialistSpecialty AS ss
                        INNER JOIN dbo.Specialist AS s ON s.SpecialistId = ss.SpecialistId
                        WHERE s.UserId = @UserId;

                        DELETE su
                        FROM dbo.SpecialistUnavailability AS su
                        INNER JOIN dbo.Specialist AS s ON s.SpecialistId = su.SpecialistId
                        WHERE s.UserId = @UserId;

                        DELETE FROM dbo.SpecialistCalendarConnection
                        WHERE SpecialistUserId = @UserId;

                        DELETE FROM dbo.Specialist
                        WHERE UserId = @UserId;
                        """;

                    await using var removeSpecialistCommand = new SqlCommand(removeSpecialistDataSql, connection, transaction);
                    removeSpecialistCommand.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                    await removeSpecialistCommand.ExecuteNonQueryAsync();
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

        /// <summary>Sets the specified user's account status to Inactive.</summary>
        /// <param name="userId">The user to deactivate.</param>
        /// <returns>True if a user row was updated; otherwise, false.</returns>
        public async Task<bool> DeactivateUserAsync(int userId)
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = """
        UPDATE dbo.AppUser
        SET Status = N'Inactive'
        WHERE UserId = @UserId AND Status = N'Active';
        """;

            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

            return await command.ExecuteNonQueryAsync() > 0;
        }

        /// <summary>Sets the specified user's account status to Active.</summary>
        /// <param name="userId">The user to activate.</param>
        /// <returns>True if a user row was updated; otherwise, false.</returns>
        public async Task<bool> ActivateUserAsync(int userId)
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = """
        UPDATE dbo.AppUser
        SET Status = N'Active'
        WHERE UserId = @UserId
          AND Status IN (N'Inactive', N'Blocked');
        """;

            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

            return await command.ExecuteNonQueryAsync() > 0;
        }
    }
}
