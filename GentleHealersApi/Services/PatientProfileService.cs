using System.Data;
using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services;

public sealed class PatientProfileService(ISqlConnectionFactory connectionFactory) : IPatientProfileService
{
    public async Task<PatientProfileDto> GetProfileAsync(int userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        return await ReadProfileAsync(connection, null, userId, cancellationToken);
    }

    public async Task<IReadOnlyList<PatientProfileHealthInsurerDto>> GetHealthInsurersAsync(
        int userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            SELECT HealthInsurerId, Name
            FROM dbo.HealthInsurer
            ORDER BY Name, HealthInsurerId;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var insurers = new List<PatientProfileHealthInsurerDto>();
        while (await reader.ReadAsync(cancellationToken))
            insurers.Add(new PatientProfileHealthInsurerDto(reader.GetInt32(0), reader.GetString(1)));

        return insurers;
    }

    public async Task<PatientProfileDto> UpdateProfileAsync(
        int userId, UpdatePatientProfileDto profile, CancellationToken cancellationToken = default)
    {
        if (profile.HealthInsurerId is not int healthInsurerId)
            throw new ArgumentException("Kies een zorgverzekeraar uit de lijst.");

        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        PatientProfileDto updatedProfile;

        try
        {
            await EnsureEmailIsAvailableAsync(connection, transaction, userId, profile.Email, cancellationToken);
            await EnsureHealthInsurerExistsAsync(connection, transaction, healthInsurerId, cancellationToken);

            await using (var userCommand = new SqlCommand("""
                UPDATE dbo.AppUser
                SET FirstName = @FirstName, LastName = @LastName, Email = @Email
                WHERE UserId = @UserId;
                """, connection, transaction))
            {
                userCommand.Parameters.Add("@FirstName", SqlDbType.NVarChar, 100).Value = profile.FirstName.Trim();
                userCommand.Parameters.Add("@LastName", SqlDbType.NVarChar, 100).Value = profile.LastName.Trim();
                userCommand.Parameters.Add("@Email", SqlDbType.NVarChar, 256).Value = profile.Email.Trim().ToLowerInvariant();
                userCommand.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                if (await userCommand.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new KeyNotFoundException("Het patiëntaccount kon niet worden gevonden.");
            }

            await using (var patientCommand = new SqlCommand("""
                UPDATE dbo.Patient
                SET Street = @Street, HouseNumber = @HouseNumber, HouseNumberAddition = @Addition,
                    PostalCode = @PostalCode, City = @City, Phone = @Phone, PolicyNumber = @PolicyNumber,
                    HealthInsurerId = @HealthInsurerId
                WHERE UserId = @UserId;
                """, connection, transaction))
            {
                patientCommand.Parameters.Add("@Street", SqlDbType.NVarChar, 150).Value = profile.Street.Trim();
                patientCommand.Parameters.Add("@HouseNumber", SqlDbType.Int).Value = profile.HouseNumber!.Value;
                var addition = profile.HouseNumberAddition?.Trim();
                patientCommand.Parameters.Add("@Addition", SqlDbType.NVarChar, 10).Value = string.IsNullOrEmpty(addition) ? DBNull.Value : addition;
                patientCommand.Parameters.Add("@PostalCode", SqlDbType.Char, 6).Value = profile.PostalCode.Trim().Replace(" ", "").ToUpperInvariant();
                patientCommand.Parameters.Add("@City", SqlDbType.NVarChar, 100).Value = profile.City.Trim();
                patientCommand.Parameters.Add("@Phone", SqlDbType.NVarChar, 30).Value = profile.Phone.Trim();
                patientCommand.Parameters.Add("@PolicyNumber", SqlDbType.NVarChar, 50).Value = profile.PolicyNumber.Trim();
                patientCommand.Parameters.Add("@HealthInsurerId", SqlDbType.Int).Value = healthInsurerId;
                patientCommand.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                if (await patientCommand.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new KeyNotFoundException("Het patiëntprofiel kon niet worden gevonden.");
            }

            updatedProfile = await ReadProfileAsync(connection, transaction, userId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            if (transaction.Connection is not null)
                await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        return updatedProfile;
    }

    private static async Task EnsureEmailIsAvailableAsync(
        SqlConnection connection, SqlTransaction transaction, int userId, string email, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT 1 FROM dbo.AppUser WHERE Email = @Email AND UserId <> @UserId;
            """, connection, transaction);
        command.Parameters.Add("@Email", SqlDbType.NVarChar, 256).Value = email.Trim().ToLowerInvariant();
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        if (await command.ExecuteScalarAsync(cancellationToken) is not null)
            throw new InvalidOperationException("Dit e-mailadres is al in gebruik. Gebruik een ander e-mailadres.");
    }

    private static async Task EnsureHealthInsurerExistsAsync(
        SqlConnection connection, SqlTransaction transaction, int healthInsurerId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT 1 FROM dbo.HealthInsurer WITH (HOLDLOCK) WHERE HealthInsurerId = @HealthInsurerId;
            """, connection, transaction);
        command.Parameters.Add("@HealthInsurerId", SqlDbType.Int).Value = healthInsurerId;
        if (await command.ExecuteScalarAsync(cancellationToken) is null)
            throw new ArgumentException("Kies een zorgverzekeraar uit de lijst.");
    }

    private static async Task<PatientProfileDto> ReadProfileAsync(
        SqlConnection connection, SqlTransaction? transaction, int userId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT u.FirstName, u.LastName, u.Email, p.Street, p.HouseNumber,
                   p.HouseNumberAddition, p.PostalCode, p.City, p.Phone, p.Bsn,
                   p.DateOfBirth, p.PolicyNumber, p.HealthInsurerId, p.PatientId
            FROM dbo.AppUser u
            INNER JOIN dbo.Patient p ON p.UserId = u.UserId
            WHERE u.UserId = @UserId;
            """, connection, transaction);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new KeyNotFoundException("Het patiëntprofiel kon niet worden gevonden.");

        return new PatientProfileDto(
            reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? string.Empty : reader.GetString(6), reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
            reader.IsDBNull(8) ? string.Empty : reader.GetString(8), reader.GetString(9),
            DateOnly.FromDateTime(reader.GetDateTime(10)), reader.IsDBNull(11) ? string.Empty : reader.GetString(11),
            reader.IsDBNull(12) ? null : reader.GetInt32(12), reader.GetInt32(13));
    }
}
