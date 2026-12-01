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
}
