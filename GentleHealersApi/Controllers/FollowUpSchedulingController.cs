using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GentleHealersApi.Controllers
{
    [ApiController]
    [Authorize(Roles = "Specialist")]
    [Route("api/appointments/follow-up")]
    public class FollowUpSchedulingController : ControllerBase
    {
        private readonly IAppointmentSchedulingService _scheduling;

        public FollowUpSchedulingController(IAppointmentSchedulingService scheduling)
        {
            _scheduling = scheduling;
        }

        [HttpGet("context")]
        public async Task<ActionResult<FollowUpContextDto>> GetContext(
            [FromQuery] int patientId, [FromQuery] int previousAppointmentId, CancellationToken ct)
        {
            var result = await _scheduling.GetFollowUpContextAsync(
                User.GetUserIdFromClaims(), patientId, previousAppointmentId, ct);
            return result is null ? NotFound() : Ok(result);
        }

        [HttpGet("availability")]
        public async Task<ActionResult<WeekScheduleDto>> GetAvailability(
            [FromQuery] int patientId, [FromQuery] int previousAppointmentId,
            [FromQuery] int treatmentCodeId, [FromQuery] DateTime? weekStart, CancellationToken ct)
        {
            var result = await _scheduling.GetFollowUpWeekScheduleAsync(
                User.GetUserIdFromClaims(), patientId, previousAppointmentId, treatmentCodeId, weekStart, ct);
            return result is null ? NotFound() : Ok(result);
        }

        [HttpPost]
        public async Task<ActionResult> Book(
            [FromBody] CreateFollowUpAppointmentRequest request, CancellationToken ct)
        {
            var result = await _scheduling.BookFollowUpAppointmentAsync(
                User.GetUserIdFromClaims(), request, ct);
            return this.ToActionResult(result);
        }
    }
}