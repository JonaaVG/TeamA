using GentleHealersApi.DTOs.Appointment;

namespace GentleHealersApi.Services.Interfaces;

public interface IAppointmentSchedulingService
{
    /// <summary>
    /// Specialist referral info, required duration and list of specialists
    /// Gives null if the referral does not exist, is not for this patient, or is no longer open
    /// </summary>
    Task<SchedulingContextDto?> GetContextAsync(int userId, int referralTreatmentId, CancellationToken ct);

    /// <summary>
    /// Weekschedule with available time slots for a specialist
    /// Gives null if the referral does not exist, is not for this patient, or is no longer open
    /// </summary>
    Task<WeekScheduleDto?> GetWeekScheduleAsync(
        int userId, int referralTreatmentId, int specialistId, DateTime? weekStart, CancellationToken ct);

    // Add to IAppointmentSchedulingService
Task<BookingResult> BookReferralAppointmentAsync(
    int userId, int referralTreatmentId, CreateAppointmentRequest request, CancellationToken ct);

Task<FollowUpContextDto?> GetFollowUpContextAsync(
    int userId, int patientId, int previousAppointmentId, CancellationToken ct);

Task<WeekScheduleDto?> GetFollowUpWeekScheduleAsync(
    int userId, int patientId, int previousAppointmentId, int treatmentCodeId,
    DateTime? weekStart, CancellationToken ct);

Task<BookingResult> BookFollowUpAppointmentAsync(
    int userId, CreateFollowUpAppointmentRequest request, CancellationToken ct);
    Task<AppointmentConfirmationMailDto?> GetConfirmationMailAsync(
    int userId, int appointmentId, CancellationToken ct);

    Task<RescheduleContextDto?> GetRescheduleContextAsync(int userId, int appointmentId, CancellationToken ct);
  Task<WeekScheduleDto?> GetRescheduleWeekScheduleAsync(int userId, int appointmentId, DateTime? weekStart, CancellationToken ct);
  Task<BookingResult> RescheduleAppointmentAsync(int userId, int appointmentId, DateTime startTime, CancellationToken ct);
  Task<CancelResult> CancelOwnAppointmentAsync(int userId, int appointmentId, bool revokeAccess, CancellationToken ct);
  Task<int> GetChangeCancelNoticeHoursAsync(int userId, CancellationToken ct);
}

