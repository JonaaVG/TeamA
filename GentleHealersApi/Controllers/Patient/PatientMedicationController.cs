using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Controllers.Patient
{
    /// <summary>
    /// Medications in the patient record. Everyone with access may read; only general practitioners may change.
    /// Row-level security in the database enforces the same rules as a second line of defence.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("api/patient/{patientId:int}/medications")]
    public class PatientMedicationController : ControllerBase
    {
        private readonly IPatientMedicationService _service;

        public PatientMedicationController(IPatientMedicationService service)
        {
            _service = service;
        }

        /// <summary>Gets the active medications of the patient.</summary>
        [HttpGet]
        [ProducesResponseType(typeof(List<PatientMedicationDto>), StatusCodes.Status200OK)]
        public Task<IActionResult> GetAll([FromRoute] int patientId) =>
            ExecuteAsync(async () =>
                Ok(await _service.GetActiveAsync(patientId, User.GetUserIdFromClaims())));

        /// <summary>Gets one active medication of the patient.</summary>
        [HttpGet("{medicationId:int}")]
        [ProducesResponseType(typeof(PatientMedicationDto), StatusCodes.Status200OK)]
        public Task<IActionResult> Get([FromRoute] int patientId, [FromRoute] int medicationId) =>
            ExecuteAsync(async () =>
                Ok(await _service.GetAsync(patientId, medicationId, User.GetUserIdFromClaims())));

        /// <summary>Adds a medication to the patient record.</summary>
        [Authorize(Roles = "GeneralPractitioner")]
        [HttpPost]
        [ProducesResponseType(StatusCodes.Status201Created)]
        public Task<IActionResult> Add([FromRoute] int patientId, [FromBody] SavePatientMedicationRequest request) =>
            ExecuteAsync(async () =>
            {
                var id = await _service.AddAsync(patientId, request, User.GetUserIdFromClaims());
                return StatusCode(StatusCodes.Status201Created, new { medicationId = id });
            });

        /// <summary>Changes a medication.</summary>
        [Authorize(Roles = "GeneralPractitioner")]
        [HttpPut("{medicationId:int}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public Task<IActionResult> Update(
            [FromRoute] int patientId, [FromRoute] int medicationId, [FromBody] SavePatientMedicationRequest request) =>
            ExecuteAsync(async () =>
            {
                await _service.UpdateAsync(patientId, medicationId, request, User.GetUserIdFromClaims());
                return NoContent();
            });

        /// <summary>Removes a medication from the list by deactivating it (the row is kept).</summary>
        [Authorize(Roles = "GeneralPractitioner")]
        [HttpDelete("{medicationId:int}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public Task<IActionResult> Deactivate([FromRoute] int patientId, [FromRoute] int medicationId) =>
            ExecuteAsync(async () =>
            {
                await _service.DeactivateAsync(patientId, medicationId, User.GetUserIdFromClaims());
                return NoContent();
            });

        // Maps exceptions to HTTP responses in the same way as the other controllers
        private async Task<IActionResult> ExecuteAsync(Func<Task<IActionResult>> action)
        {
            try { return await action(); }
            catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
            catch (KeyNotFoundException) { return NotFound(); }
            catch (UnauthorizedAccessException) { return Forbid(); }
            // 33504 = a row-level security block predicate rejected the write
            catch (SqlException ex) when (ex.Number == 33504) { return Forbid(); }
            catch (SqlException ex) when (ex.Number == 547) { return BadRequest(new { message = "Onbekende patiënt." }); }
        }
    }
}