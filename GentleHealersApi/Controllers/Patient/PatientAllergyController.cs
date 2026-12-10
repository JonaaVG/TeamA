using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Controllers.Patient
{
    /// <summary>
    /// Allergies in the patient record. Everyone with access may read; only general practitioners may change.
    /// Row-level security in the database enforces the same rules as a second line of defence.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("api/patient/{patientId:int}/allergies")]
    public class PatientAllergyController : ControllerBase
    {
        private readonly IPatientAllergyService _service;

        public PatientAllergyController(IPatientAllergyService service)
        {
            _service = service;
        }

        /// <summary>Gets the active allergies of the patient.</summary>
        [HttpGet]
        [ProducesResponseType(typeof(List<PatientAllergyDto>), StatusCodes.Status200OK)]
        public Task<IActionResult> GetAll([FromRoute] int patientId) =>
            ExecuteAsync(async () =>
                Ok(await _service.GetActiveAsync(patientId, User.GetUserIdFromClaims())));

        /// <summary>Gets one active allergy of the patient.</summary>
        [HttpGet("{allergyId:int}")]
        [ProducesResponseType(typeof(PatientAllergyDto), StatusCodes.Status200OK)]
        public Task<IActionResult> Get([FromRoute] int patientId, [FromRoute] int allergyId) =>
            ExecuteAsync(async () =>
                Ok(await _service.GetAsync(patientId, allergyId, User.GetUserIdFromClaims())));

        /// <summary>Adds an allergy to the patient record.</summary>
        [Authorize(Roles = "GeneralPractitioner")]
        [HttpPost]
        [ProducesResponseType(StatusCodes.Status201Created)]
        public Task<IActionResult> Add([FromRoute] int patientId, [FromBody] SavePatientAllergyRequest request) =>
            ExecuteAsync(async () =>
            {
                var id = await _service.AddAsync(patientId, request, User.GetUserIdFromClaims());
                return StatusCode(StatusCodes.Status201Created, new { allergyId = id });
            });

        /// <summary>Changes an allergy.</summary>
        [Authorize(Roles = "GeneralPractitioner")]
        [HttpPut("{allergyId:int}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public Task<IActionResult> Update(
            [FromRoute] int patientId, [FromRoute] int allergyId, [FromBody] SavePatientAllergyRequest request) =>
            ExecuteAsync(async () =>
            {
                await _service.UpdateAsync(patientId, allergyId, request, User.GetUserIdFromClaims());
                return NoContent();
            });

        /// <summary>Removes an allergy from the list by deactivating it (the row is kept).</summary>
        [Authorize(Roles = "GeneralPractitioner")]
        [HttpDelete("{allergyId:int}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public Task<IActionResult> Deactivate([FromRoute] int patientId, [FromRoute] int allergyId) =>
            ExecuteAsync(async () =>
            {
                await _service.DeactivateAsync(patientId, allergyId, User.GetUserIdFromClaims());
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