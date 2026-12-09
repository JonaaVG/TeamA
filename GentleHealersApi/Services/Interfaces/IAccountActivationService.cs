using GentleHealersApi.DTOs.Account;

namespace GentleHealersApi.Services.Interfaces
{
    public interface IAccountActivationService
    {
        /// <summary>
        /// Lists accounts that are not activated yet and are within the scope of the actor:
        /// a general practitioner sees patients of their own practice,
        /// a system administrator sees all non-patient accounts.
        /// </summary>
        Task<IEnumerable<PendingActivationAccountDto>> GetPendingAccountsAsync(
            int actorUserId, string actorRole);

        /// <summary>
        /// Sends a new activation email to a not yet activated account and invalidates older activation links.
        /// Throws KeyNotFoundException (404), UnauthorizedAccessException (403),
        /// InvalidOperationException (409, already activated) or ActivationEmailFailedException (502).
        /// </summary>
        Task ResendActivationAsync(
            int targetUserId, int actorUserId, string actorRole,
            CancellationToken cancellationToken = default);
    }
}
