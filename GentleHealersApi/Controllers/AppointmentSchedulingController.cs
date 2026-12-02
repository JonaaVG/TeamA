using Microsoft.AspNetCore.Mvc;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Extensions;

namespace GentleHealersApi.Controllers
{
    [ApiController]
    [Authorize(Roles = "Patient")]
    [Route("api/referral-treatments")]
    public class AppointmentSchedulingController : ControllerBase
    {
        private readonly IAppointmentSchedulingService _scheduling;

        public AppointmentSchedulingController(IAppointmentSchedulingService scheduling)
        {
            _scheduling = scheduling;
        }

        /// <summary>Referral info, required duration and list of specialists</summary>
        [HttpGet("{referralTreatmentId:int}/scheduling")]
        public async Task<ActionResult<SchedulingContextDto>> GetContext(
            int referralTreatmentId, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.GetContextAsync(userId, referralTreatmentId, ct);
            return result is null ? NotFound() : Ok(result);
        }

        /// <summary>Specialists eligible for this referral treatment</summary>
        [HttpGet("{referralTreatmentId:int}/specialists")]
        public async Task<ActionResult<IReadOnlyList<SpecialistListItemDto>>> GetSpecialists(
            int referralTreatmentId, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.GetContextAsync(userId, referralTreatmentId, ct);
            return result is null ? NotFound() : Ok(result.Specialists);
        }

        /// <summary>Weekly schedule with available time slots for a single specialist</summary>
        [HttpGet("{referralTreatmentId:int}/availability")]
        public async Task<ActionResult<WeekScheduleDto>> GetAvailability(
            int referralTreatmentId,
            [FromQuery] int specialistId,
            [FromQuery] DateTime? weekStart,
            CancellationToken ct)
        {
            if (specialistId <= 0) return BadRequest("SpecialistId is required.");

            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.GetWeekScheduleAsync(
                userId, referralTreatmentId, specialistId, weekStart, ct);
            return result is null ? NotFound() : Ok(result);
        }

        /// <summary>Weekly schedule with available time slots of a specialist</summary>
        [HttpGet("{referralTreatmentId:int}/specialists/{specialistId:int}/schedule")]
        public async Task<ActionResult<WeekScheduleDto>> GetWeekSchedule(
            int referralTreatmentId, int specialistId, [FromQuery] DateTime? weekStart, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.GetWeekScheduleAsync(
                userId, referralTreatmentId, specialistId, weekStart, ct);
            return result is null ? NotFound() : Ok(result);
        }

        /// <summary>Confirm a slot: creates the appointment and marks the referral treatment as scheduled</summary>
        [HttpPost("{referralTreatmentId:int}/appointments")]
        public async Task<ActionResult> Book(
            int referralTreatmentId, [FromBody] CreateAppointmentRequest request, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.BookReferralAppointmentAsync(userId, referralTreatmentId, request, ct);
            return this.ToActionResult(result);
        }
    }
}