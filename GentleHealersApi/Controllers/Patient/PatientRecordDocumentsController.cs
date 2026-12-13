using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace GentleHealersApi.Controllers.Patient;

[ApiController]
[Authorize]
[Route("api/patient/{patientId:int}/documents")]
public sealed class PatientRecordDocumentsController(IPatientRecordDocumentService documents) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PatientRecordDocumentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PatientRecordDocumentDto>>> Get(
        int patientId, CancellationToken cancellationToken)
    {
        var results = await documents.GetDocumentsAsync(patientId, User.GetUserIdFromClaims(), cancellationToken);
        return Ok(results);
    }

    [HttpGet("{recordItemId:int}/content")]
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
}
