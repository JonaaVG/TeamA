using GentleHealersApi.DTOs.Account;
using GentleHealersApi.Exceptions;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GentleHealersApi.Controllers
{
    /// <summary>
    /// Lists not yet activated accounts and resends activation links (user story 1.5).
    /// </summary>
    [Authorize(Roles = "GeneralPractitioner,SystemAdministrator")]
    [ApiController]
    [Route("api/account-activation")]
    public class AccountActivationController : ControllerBase
    {
        private readonly IAccountActivationService _service;

        public AccountActivationController(IAccountActivationService service)
        {
            _service = service;
        }

        /// <summary>
        /// Gets the not yet activated accounts within the scope of the logged-in user.
        /// </summary>
        [HttpGet("pending")]
        [ProducesResponseType(typeof(IEnumerable<PendingActivationAccountDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<PendingActivationAccountDto>>> GetPending()
        {
            try
            {
                var results = await _service.GetPendingAccountsAsync(
                    User.GetUserIdFromClaims(), GetActorRole());
                return Ok(results);
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(403, new { message = ex.Message });
            }
        }

        /// <summary>
        /// Sends a new activation email to a not yet activated account.
        /// </summary>
        [HttpPost("{userId:int}/resend")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public async Task<IActionResult> Resend(int userId, CancellationToken cancellationToken)
        {
            try
            {
                await _service.ResendActivationAsync(
                    userId, User.GetUserIdFromClaims(), GetActorRole(), cancellationToken);
                return NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(403, new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                // Account is already activated
                return Conflict(new { message = ex.Message });
            }
            catch (ActivationEmailFailedException ex)
            {
                return StatusCode(502, new { message = ex.Message });
            }
        }

        // The role comes from the validated JWT, never from the client request
        private string GetActorRole() =>
            User.IsInRole("SystemAdministrator") ? "SystemAdministrator" : "GeneralPractitioner";
    }
}