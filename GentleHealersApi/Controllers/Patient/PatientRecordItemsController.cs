using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Controllers.Patient;

[ApiController]
[Authorize]
[Route("api/patient/{patientId:int}/record-items")]
public sealed class PatientRecordItemsController(IPatientRecordItemService recordItems) : ControllerBase
{
    private const long MaximumRequestSizeBytes = 10 * 1024 * 1024 + 64 * 1024;

    [HttpGet]
    [Authorize(Roles = "Patient,GeneralPractitioner,Specialist")]
    [ProducesResponseType(typeof(IReadOnlyList<PatientRecordItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PatientRecordItemDto>>> Get(
        int patientId, CancellationToken cancellationToken)
    {
        try
        {
            var items = await recordItems.GetItemsAsync(
                patientId, User.GetUserIdFromClaims(), cancellationToken);
            return Ok(items);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("treatment-history")]
    [Authorize(Roles = "GeneralPractitioner,Specialist")]
    [ProducesResponseType(typeof(IReadOnlyList<PatientTreatmentHistoryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PatientTreatmentHistoryDto>>> GetTreatmentHistory(
        int patientId, CancellationToken cancellationToken)
    {
        try
        {
            var treatments = await recordItems.GetTreatmentHistoryAsync(
                patientId, User.GetUserIdFromClaims(), cancellationToken);
            return Ok(treatments);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpPost]
    [Authorize(Roles = "GeneralPractitioner,Specialist,Nurse")]
    [ProducesResponseType(typeof(PatientRecordItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PatientRecordItemDto>> Add(
        int patientId, [FromBody] SavePatientRecordItemRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var item = await recordItems.AddAsync(
                patientId, request, User.GetUserIdFromClaims(), cancellationToken);
            return User.IsInRole("Nurse")
                ? StatusCode(StatusCodes.Status201Created, item)
                : CreatedAtAction(nameof(Get), new { patientId }, item);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (SqlException exception) when (exception.Number == 33504)
        {
            return Forbid();
        }
        catch (SqlException exception) when (exception.Number == 547)
        {
            return NotFound(new { message = "Patiënt niet gevonden." });
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpPost("with-document")]
    [Authorize(Roles = "GeneralPractitioner,Specialist,Nurse")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaximumRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaximumRequestSizeBytes)]
    [ProducesResponseType(typeof(PatientRecordItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PatientRecordItemDto>> AddWithDocument(
        int patientId, [FromForm] SavePatientRecordItemFormRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var item = await recordItems.AddFormAsync(
                patientId, request, User.GetUserIdFromClaims(), cancellationToken);
            return User.IsInRole("Nurse")
                ? StatusCode(StatusCodes.Status201Created, item)
                : CreatedAtAction(nameof(Get), new { patientId }, item);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (SqlException exception) when (exception.Number == 33504)
        {
            return Forbid();
        }
        catch (SqlException exception) when (exception.Number == 547)
        {
            return NotFound(new { message = "Patiënt niet gevonden." });
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }
}
