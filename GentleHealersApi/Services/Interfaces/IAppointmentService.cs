using GentleHealersApi.DTOs.Appointment;

namespace GentleHealersApi.Services.Interfaces;

public interface IAppointmentService
{
    Task<IReadOnlyList<AppointmentDto>> GetMineAsync(int userId);

    Task<IReadOnlyList<AppointmentDto>> GetForPatientAsync(int userId, int patientId);

    Task<AgendaDto> GetAgendaAsync(int userId, int? specialistId, DateTimeOffset from, DateTimeOffset to);

    Task<CancelAppointmentResult> CancelAsync(int userId, int appointmentId, bool revokeAccess);

    Task ChangeStatusAsync(int userId, int appointmentId, string status);

    Task AddTreatmentCodeAsync(int userId, int appointmentId, int treatmentCodeId);
}