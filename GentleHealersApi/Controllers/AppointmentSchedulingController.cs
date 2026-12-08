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
                    code = nameof(BookingStatus.ConsentRequired),
                    message = "Geef eerst akkoord op de dossierinzage voordat u de afspraak bevestigt."
                });
            }

            if (result.Status == BookingStatus.TooSoon)
            {
                return BadRequest(new
                {
                    code = nameof(BookingStatus.TooSoon),
                    message = "Online boeken kan niet binnen 24 uur voor de afspraak. " +
                              "Kies een ander tijdslot of neem contact op met de zorgverlener."
                });
            }

            if (result.Status != BookingStatus.Created || result.Appointment is null)
                return MapBookingFailure(result.Status);

            var emailSent = await SendConfirmationMailAsync(userId, result.Appointment.AppointmentId);
            return StatusCode(StatusCodes.Status201Created, new { emailSent });
        }

        // ------------------------------------------------------------ US 2.4: reschedule and cancel
        // These routes start with "~/" so they ignore the "api/referral-treatments" prefix of this controller.
        // Check that they do not clash with routes in another appointments controller.

        /// <summary>Context for the reschedule page: current appointment, fixed specialist and whether changing is still allowed</summary>
        [HttpGet("~/api/appointments/{appointmentId:int}/reschedule")]
        [Authorize(Roles = "Patient")]
        public async Task<ActionResult<RescheduleContextDto>> GetRescheduleContext(
            int appointmentId, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.GetRescheduleContextAsync(userId, appointmentId, ct);
            return result is null ? NotFound() : Ok(result);
        }

        /// <summary>Weekly schedule of the specialist of this appointment; the appointment itself counts as free time</summary>
        [HttpGet("~/api/appointments/{appointmentId:int}/reschedule/availability")]
        [Authorize(Roles = "Patient")]
        public async Task<ActionResult<WeekScheduleDto>> GetRescheduleAvailability(
            int appointmentId, [FromQuery] DateTime? weekStart, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.GetRescheduleWeekScheduleAsync(userId, appointmentId, weekStart, ct);
            return result is null ? NotFound() : Ok(result);
        }

        /// <summary>AC 2.4.2 / 2.4.3: move the appointment to a new slot (outside the notice period)</summary>
        [HttpPut("~/api/appointments/{appointmentId:int}/reschedule")]
        [Authorize(Roles = "Patient")]
        public async Task<ActionResult> Reschedule(
            int appointmentId, [FromBody] RescheduleAppointmentRequest request, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.RescheduleAppointmentAsync(userId, appointmentId, request.StartTime, ct);

            if (result.Status == BookingStatus.TooLate) return await TooLateAsync(userId, ct);
            if (result.Status != BookingStatus.Created || result.Appointment is null)
                return MapBookingFailure(result.Status);

            // The reschedule is committed; a failing mail must not turn it into an error
            var emailSent = await SendConfirmationMailAsync(userId, appointmentId);
            return Ok(new { emailSent });
        }

        /// <summary>AC 2.4.1 / 2.4.3 / 2.4.4 / 2.4.5: cancel the appointment (outside the notice period)</summary>
        // Separate route: the existing cancel endpoint for specialists and administrative staff stays as it is
        [HttpPost("~/api/appointments/{appointmentId:int}/cancel-own")]
        [Authorize(Roles = "Patient")]
        public async Task<ActionResult> CancelOwn(
            int appointmentId, [FromBody] CancelAppointmentRequest request, CancellationToken ct)
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _scheduling.CancelOwnAppointmentAsync(userId, appointmentId, request.RevokeAccess, ct);

            if (result.Status == CancelStatus.TooLate) return await TooLateAsync(userId, ct);

            return result.Status switch
            {
                CancelStatus.Cancelled => Ok(new
                {
                    accessRevoked = result.AccessRevoked,
                    treatmentReopened = result.TreatmentReopened
                }),
                CancelStatus.NotCancellable => Conflict(new { code = "NotCancellable" }),
                // Always return a code, so the client never has to fall back to the generic message
                _ => NotFound(new { code = "NotFound" })
            };
        }

        // The notice period comes from the Setting table, so the client can show the real number of hours
        private async Task<ActionResult> TooLateAsync(int userId, CancellationToken ct)
        {
            var hours = await _scheduling.GetChangeCancelNoticeHoursAsync(userId, ct);
            return Conflict(new { code = "TooLate", noticeHours = hours });
        }

        private ActionResult MapBookingFailure(BookingStatus status) => status switch
        {
            BookingStatus.NotFound => NotFound(),
            BookingStatus.ConsentRequired => StatusCode(StatusCodes.Status403Forbidden, new { code = "ConsentRequired" }),
            BookingStatus.TooLate => Conflict(new { code = "TooLate" }),
            BookingStatus.TooSoon => Conflict(new { code = "TooSoon" }),
            BookingStatus.SlotUnavailable => Conflict(new
            {
                code = nameof(BookingStatus.SlotUnavailable),
                message = "Het gekozen tijdslot is niet meer beschikbaar. Kies een ander tijdslot."
            }),
            BookingStatus.AlreadyScheduled => Conflict(new { code = "AlreadyScheduled" }),
            _ => BadRequest(new { code = status.ToString() })
        };

        /// <summary>Returns true when the mail was sent. Never throws.</summary>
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
