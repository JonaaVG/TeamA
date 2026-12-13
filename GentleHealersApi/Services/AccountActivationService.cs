using System.Data;
using GentleHealersApi.DTOs;
using GentleHealersApi.DTOs.Account;
using GentleHealersApi.Exceptions;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services
{
    public class AccountActivationService : IAccountActivationService
    {
        private const string RolePatient = "Patient";
        private const string RoleGeneralPractitioner = "GeneralPractitioner";
        private const string RoleSystemAdministrator = "SystemAdministrator";
        private const string StatusInvited = "Invited";

        private readonly ISqlConnectionFactory _connectionFactory;
        private readonly IEmailService _emailService;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AccountActivationService> _logger;

        public AccountActivationService(
            ISqlConnectionFactory connectionFactory,
            IEmailService emailService,
            IConfiguration configuration,
            ILogger<AccountActivationService> logger)
        {
            _connectionFactory = connectionFactory;
            _emailService = emailService;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<IEnumerable<PendingActivationAccountDto>> GetPendingAccountsAsync(
            int actorUserId, string actorRole)
        {
            // The scope is decided here, on the server, based on the role of the logged-in user.
            string scopeSql = actorRole switch
            {
                // Patients of the own practice only (RLS on Patient narrows this down further)
                RoleGeneralPractitioner => @"
        INNER JOIN dbo.Patient p ON p.UserId = u.UserId
        INNER JOIN dbo.GeneralPractitioner gp
            ON gp.PracticeId = p.PracticeId AND gp.UserId = @ActorUserId
        WHERE u.Status = @Invited AND r.Name = @RolePatient",

                // Everybody except patients
                RoleSystemAdministrator => @"
        WHERE u.Status = @Invited AND r.Name <> @RolePatient",

                _ => throw new UnauthorizedAccessException("Onvoldoende rechten.")
            };

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(actorUserId);
            using var cmd = new SqlCommand(@"
        SELECT u.UserId, u.FirstName, u.LastName, u.Email, r.Name AS RoleName, u.CreatedAt,
               (SELECT MAX(t.CreatedAt)
                FROM dbo.UserToken t
                WHERE t.UserId = u.UserId AND t.Type = 'Activation') AS LastActivationSentAt
        FROM dbo.AppUser u
        INNER JOIN dbo.Role r ON r.RoleId = u.RoleId" + scopeSql + @"
        ORDER BY u.LastName, u.FirstName", connection);

            cmd.Parameters.Add("@ActorUserId", SqlDbType.Int).Value = actorUserId;
            cmd.Parameters.Add("@Invited", SqlDbType.NVarChar, 20).Value = StatusInvited;
            cmd.Parameters.Add("@RolePatient", SqlDbType.NVarChar, 50).Value = RolePatient;

            var results = new List<PendingActivationAccountDto>();
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var lastSentOrdinal = reader.GetOrdinal("LastActivationSentAt");
                results.Add(new PendingActivationAccountDto
                {
                    UserId = reader.GetInt32(reader.GetOrdinal("UserId")),
                    FirstName = reader.GetString(reader.GetOrdinal("FirstName")),
                    LastName = reader.GetString(reader.GetOrdinal("LastName")),
                    Email = reader.GetString(reader.GetOrdinal("Email")),
                    RoleName = reader.GetString(reader.GetOrdinal("RoleName")),
                    CreatedAt = reader.GetDateTime(reader.GetOrdinal("CreatedAt")),
                    LastActivationSentAt = reader.IsDBNull(lastSentOrdinal)
                        ? null
                        : reader.GetDateTime(lastSentOrdinal)
                });
            }

            return results;
        }

        public async Task ResendActivationAsync(
            int targetUserId, int actorUserId, string actorRole,
            CancellationToken cancellationToken = default)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(actorUserId);
            using var transaction = connection.BeginTransaction();
            try
            {
                var target = await LoadTargetAsync(connection, transaction, targetUserId)
                    ?? throw new KeyNotFoundException("Het account is niet gevonden.");

                // AC 1.5.3: authorization comes first, before anything is revealed or changed
                await EnsureInScopeAsync(connection, transaction, actorUserId, actorRole, target);

                // AC 1.5.4: only accounts that are still 'Invited' can get a new link
                if (!string.Equals(target.Status, StatusInvited, StringComparison.Ordinal))
                    throw new InvalidOperationException("Dit account is al geactiveerd.");

                // Invalidate older activation links (UserToken.ExpiresAt is a computed column,
                // so a prolonged link means a new token row)
                using (var invalidateCmd = new SqlCommand(@"
        UPDATE dbo.UserToken
        SET UsedAt = dbo.GetLocalTime()
        WHERE UserId = @UserId AND Type = 'Activation' AND UsedAt IS NULL",
                    connection, transaction))
                {
                    invalidateCmd.Parameters.Add("@UserId", SqlDbType.Int).Value = target.UserId;
                    await invalidateCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                // Store only the hash; the raw token only travels in the email
                var rawToken = TokenHelper.GenerateRawToken();
                int userTokenId;
                using (var insertCmd = new SqlCommand(@"
        INSERT INTO dbo.UserToken (UserId, Type, TokenHash)
        OUTPUT INSERTED.UserTokenId
        VALUES (@UserId, 'Activation', @TokenHash)",
                    connection, transaction))
                {
                    insertCmd.Parameters.Add("@UserId", SqlDbType.Int).Value = target.UserId;
                    insertCmd.Parameters.Add("@TokenHash", SqlDbType.NVarChar, 255).Value =
                        TokenHelper.HashToken(rawToken);
                    userTokenId = Convert.ToInt32(await insertCmd.ExecuteScalarAsync(cancellationToken));
                }

                var link = BuildActivationLink(target.Email, rawToken);

                // AC 1.5.5: if the mail fails, the transaction is rolled back, so the old link stays valid
                try
                {
                    await _emailService.SendAsync(new EmailRequest(
                        EmailType.Activation,
                        target.Email,
                        target.FirstName,
                        link,
                        target.RoleName), cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to resend activation email to user {UserId}", target.UserId);
                    throw new ActivationEmailFailedException(ex);
                }

                await transaction.CommitAsync(CancellationToken.None);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        /// <summary>
        /// Builds the activation link in the same format as the registration flow.
        /// </summary>
        private string BuildActivationLink(string email, string rawToken)
        {
            // Trim trailing slash so we do not end up with "//activeer".
            var baseUrl = _configuration["AppSettings:PortalBaseUrl"]?.TrimEnd('/');
            return $"{baseUrl}/activeer?token={rawToken}&email={Uri.EscapeDataString(email)}";
        }

        private static async Task<TargetAccount?> LoadTargetAsync(
            SqlConnection connection, SqlTransaction transaction, int targetUserId)
        {
            // UPDLOCK prevents two parallel resend requests for the same account.
            // LEFT JOIN Patient: RLS hides patients that do not belong to the caller, so PracticeId stays NULL.
            using var cmd = new SqlCommand(@"
        SELECT u.UserId, u.Email, u.FirstName, u.Status, r.Name AS RoleName, p.PracticeId
        FROM dbo.AppUser u WITH (UPDLOCK, ROWLOCK)
        INNER JOIN dbo.Role r ON r.RoleId = u.RoleId
        LEFT JOIN dbo.Patient p ON p.UserId = u.UserId
        WHERE u.UserId = @UserId", connection, transaction);
            cmd.Parameters.Add("@UserId", SqlDbType.Int).Value = targetUserId;

            using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
                return null;

            var practiceOrdinal = reader.GetOrdinal("PracticeId");
            return new TargetAccount(
                reader.GetInt32(reader.GetOrdinal("UserId")),
                reader.GetString(reader.GetOrdinal("Email")),
                reader.GetString(reader.GetOrdinal("FirstName")),
                reader.GetString(reader.GetOrdinal("Status")),
                reader.GetString(reader.GetOrdinal("RoleName")),
                reader.IsDBNull(practiceOrdinal) ? null : reader.GetInt32(practiceOrdinal));
        }

        private static async Task EnsureInScopeAsync(
            SqlConnection connection, SqlTransaction transaction,
            int actorUserId, string actorRole, TargetAccount target)
        {
            bool targetIsPatient = target.RoleName == RolePatient;

            switch (actorRole)
            {
                case RoleSystemAdministrator when !targetIsPatient:
                    return;

                case RoleGeneralPractitioner when targetIsPatient && target.PatientPracticeId.HasValue:
                    using (var cmd = new SqlCommand(
                        "SELECT PracticeId FROM dbo.GeneralPractitioner WHERE UserId = @UserId",
                        connection, transaction))
                    {
                        cmd.Parameters.Add("@UserId", SqlDbType.Int).Value = actorUserId;
                        var practiceId = await cmd.ExecuteScalarAsync();
                        if (practiceId != null && Convert.ToInt32(practiceId) == target.PatientPracticeId.Value)
                            return;
                    }
                    break;
            }

            throw new UnauthorizedAccessException("U heeft geen rechten om voor dit account een activatielink te versturen.");
        }

        private sealed record TargetAccount(
            int UserId, string Email, string FirstName, string Status, string RoleName, int? PatientPracticeId);
    }
}