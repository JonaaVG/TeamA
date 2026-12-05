using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Controllers;

[ApiController]
[Authorize(Roles = "Patient")]
[Route("api/patient/profile")]
public sealed class PatientProfileController(IPatientProfileService profileService, ILogger<PatientProfileController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PatientProfileDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PatientProfileDto>> Get(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await profileService.GetProfileAsync(User.GetUserIdFromClaims(), cancellationToken));
        }
        catch (KeyNotFoundException exception)
        {
            return NotFound(new { message = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("health-insurers")]
    [ProducesResponseType(typeof(IReadOnlyList<PatientProfileHealthInsurerDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PatientProfileHealthInsurerDto>>> GetHealthInsurers(
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await profileService.GetHealthInsurersAsync(User.GetUserIdFromClaims(), cancellationToken));
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpPut]
    [ProducesResponseType(typeof(PatientProfileDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PatientProfileDto>> Update(
        [FromBody] UpdatePatientProfileDto profile, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await profileService.UpdateProfileAsync(User.GetUserIdFromClaims(), profile, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new { message = exception.Message });
        }
        catch (KeyNotFoundException exception)
        {
            return NotFound(new { message = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            return Conflict(new { message = "Dit e-mailadres is al in gebruik. Gebruik een ander e-mailadres." });
        }
        catch (SqlException exception)
        {
            logger.LogError(exception, "The patient profile could not be updated for user {UserId}.", User.GetUserIdFromClaims());
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Je gegevens konden niet worden opgeslagen. Probeer het later opnieuw." });
        }
    }
}
