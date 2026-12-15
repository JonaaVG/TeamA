using System.Security.Claims;
using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GentleHealersApi.Controllers
{
    // AC 3.3.6: only the patient manages access, so only the Patient role is allowed
    [ApiController]
    [Route("api/record-access")]
    [Authorize(Roles = "Patient")]
    public class PatientRecordAccessController : ControllerBase
    {
        private readonly IPatientRecordAccessService _service;

        public PatientRecordAccessController(IPatientRecordAccessService service)
        {
            _service = service;
        }

        // The patient is always taken from the JWT, never from the request
        private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        [HttpGet]
        public async Task<IActionResult> GetAccess()
            => Ok(await _service.GetAccessAsync(CurrentUserId));

        [HttpGet("providers")]
        public async Task<IActionResult> Search([FromQuery] string search)
        {
            try
            {
                return Ok(await _service.SearchProvidersAsync(CurrentUserId, search));
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost]
        public async Task<IActionResult> Grant([FromBody] GrantRecordAccessRequest request)
        {
            try
            {
                await _service.GrantAsync(CurrentUserId, request.UserId);
                return NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }

        [HttpDelete("{providerUserId:int}")]
        public async Task<IActionResult> Revoke(int providerUserId)
        {
            try
            {
                var result = await _service.RevokeAsync(CurrentUserId, providerUserId);
                return Ok(result); // { cancelledAppointments }
            }
            catch (UnauthorizedAccessException ex) // AC 3.3.7
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }
    }
}