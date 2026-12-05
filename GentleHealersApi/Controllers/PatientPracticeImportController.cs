using GentleHealersApi.DTOs.Admin;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Controllers;

/// <summary>Validates an uploaded file and creates one practice with its patient accounts.</summary>
[ApiController]
[Route("api/admin/patient-practice-import")]
[Authorize(Roles = "SystemAdministrator")]
public sealed class PatientPracticeImportController(
    IPatientPracticeImportService importService,
    ILogger<PatientPracticeImportController> logger) : ControllerBase
{
    /// <summary>Validates the uploaded file, then creates the practice and patient accounts atomically.</summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(PatientPracticeImportService.MaximumFileSize + 1_048_576)]
    [ProducesResponseType(typeof(PatientPracticeImportResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(PatientPracticeImportValidationError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(PatientPracticeImportError), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PatientPracticeImportResult>> Import(
        [FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        try
        {
            var userId = User.GetUserIdFromClaims();
            return Ok(await importService.ImportAsync(file, userId, cancellationToken));
        }
        catch (PatientPracticeImportValidationException exception)
        {
            return BadRequest(new PatientPracticeImportValidationError(exception.Message, exception.Errors));
        }
        catch (PatientPracticeImportException exception)
        {
            return BadRequest(new PatientPracticeImportError(exception.Message));
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            logger.LogWarning(exception, "Duplicate data prevented a patient and practice import.");
            return Conflict(new PatientPracticeImportError("Een praktijk, patiënt-BSN of e-mailadres bestaat inmiddels al. Controleer het bestand opnieuw."));
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            logger.LogError(exception, "Patient and practice import could not be stored.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new PatientPracticeImportError("De import kon niet worden opgeslagen. Probeer het later opnieuw."));
        }
    }
}
