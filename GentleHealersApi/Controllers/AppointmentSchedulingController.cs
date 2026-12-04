using Microsoft.AspNetCore.Mvc;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Extensions;
using GentleHealersApi.DTOs;

namespace GentleHealersApi.Controllers
{
    [ApiController]
    [Authorize(Roles = "Patient, Specialist")]
    [Route("api/referral-treatments")]
    public class AppointmentSchedulingController : ControllerBase
    {
        private readonly IAppointmentSchedulingService _scheduling;
        private readonly IEmailService _emailService;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AppointmentSchedulingController> _logger;
        public AppointmentSchedulingController(
    IAppointmentSchedulingService scheduling,
    IEmailService emailService,
    IConfiguration configuration,
    ILogger<AppointmentSchedulingController> logger)
        {
            _scheduling = scheduling;
            _emailService = emailService;
            _configuration = configuration;
            _logger = logger;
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
        [ProducesResponseType(StatusCodes.Status201Created)]
        public async Task<ActionResult> Book(
            int referralTreatmentId, [FromBody] CreateAppointmentRequest request, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.BookReferralAppointmentAsync(userId, referralTreatmentId, request, ct);
            if (result.Status == BookingStatus.ConsentRequired)
            {
                return BadRequest(new
                {
                    message = "Geef eerst akkoord op de dossierinzage voordat u de afspraak bevestigt."
                });
            }

            if (result.Status == BookingStatus.TooSoon)
            {
                return BadRequest(new
                {
                    message = "Online boeken kan niet binnen 24 uur voor de afspraak. " +
                              "Kies een ander tijdslot of neem contact op met de zorgverlener."
                });
            }

            if (result.Status == BookingStatus.SlotUnavailable)
            {
                return Conflict(new
                {
                    message = "Het gekozen tijdslot is niet meer beschikbaar. Kies een ander tijdslot."
                });
            }

            var emailSent = false;
            if (result.Status == BookingStatus.Created && result.Appointment is not null)
            {
                try
                {
                    emailSent = await SendConfirmationMailAsync(userId, result.Appointment.AppointmentId);
                }
                catch
                {
                    emailSent = false;
                }
            }
            return StatusCode(StatusCodes.Status201Created, new
            {
                emailSent
            });
        }

        private async Task<bool> SendConfirmationMailAsync(int userId, int appointmentId)
        {
            try
            {
                // CancellationToken.None: the booking is committed, so the mail should still go out
                // when the client disconnects
                var mail = await _scheduling.GetConfirmationMailAsync(userId, appointmentId, CancellationToken.None);
                if (mail is null) return false;

                var portalBaseUrl = _configuration["AppSettings:PortalBaseUrl"];

                await _emailService.SendAsync(new EmailRequest(
                    EmailType.AppointmentConfirmation,
                    mail.Email,
                    mail.FirstName,
                    $"{portalBaseUrl}/patient/{mail.PatientId}/afspraken",
                    "Patient",
                    Appointment: mail.Details));
                return true;
            }
            catch (Exception ex)
            {
                // A failing mail must never turn a successful booking into an error
                _logger.LogError(ex, "Failed to send confirmation email for appointment {AppointmentId}", appointmentId);
                return false;
            }
        }
    }
}
