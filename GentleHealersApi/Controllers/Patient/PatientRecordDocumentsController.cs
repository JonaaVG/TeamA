using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces.Patient;
using GentleHealersApi.Services.Patient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Controllers.Patient;

[ApiController]
[Authorize]
[Route("api/patient/{patientId:int}/documents")]
public sealed class PatientRecordDocumentsController(IPatientRecordDocumentService documents) : ControllerBase
{
    private const long MaximumRequestSizeBytes = PatientRecordDocumentService.MaximumFileSizeBytes + 64 * 1024;

    [HttpGet]
    [Authorize(Roles = "Patient,GeneralPractitioner,Specialist")]
    [ProducesResponseType(typeof(IReadOnlyList<PatientRecordDocumentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PatientRecordDocumentDto>>> Get(
        int patientId, CancellationToken cancellationToken)
    {
        var results = await documents.GetDocumentsAsync(patientId, User.GetUserIdFromClaims(), cancellationToken);
        return Ok(results);
    }

    [HttpGet("{recordItemId:int}/content")]
    [Authorize(Roles = "Patient,GeneralPractitioner,Specialist")]
    public async Task<IActionResult> GetContent(
        int patientId, int recordItemId, CancellationToken cancellationToken)
    {
        var document = await documents.GetContentAsync(
            patientId, User.GetUserIdFromClaims(), recordItemId, cancellationToken);
        if (document is null) return NotFound();

        var contentType = document.FileType;
        if (string.IsNullOrWhiteSpace(contentType) || !contentType.Contains('/'))
        {
            var provider = new FileExtensionContentTypeProvider();
            if (!provider.TryGetContentType(document.FileName, out contentType))
                contentType = "application/octet-stream";
        }

        return File(document.Content, contentType, enableRangeProcessing: true);
    }

    [HttpPost]
    [Authorize(Roles = "GeneralPractitioner,Specialist")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaximumRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaximumRequestSizeBytes)]
    [ProducesResponseType(typeof(PatientRecordDocumentUploadDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PatientRecordDocumentUploadDto>> Upload(
        int patientId, [FromForm] string? title, [FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        try
        {
            var result = await documents.UploadAsync(
                patientId, User.GetUserIdFromClaims(), title, file, cancellationToken);
            return CreatedAtAction(nameof(GetContent),
                new { patientId, recordItemId = result.RecordItemId }, result);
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
