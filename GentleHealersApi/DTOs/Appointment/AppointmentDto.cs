namespace GentleHealersApi.DTOs.Appointment
{
    // A treatment code that is part of an appointment;

    public record AppointmentTreatmentDto(
        int TreatmentCodeId,
        string Code,
        string Name,
        bool IsExtra,
        string? AddedByName,
        DateTime? AddedAt);

    // What the logged-in user may do with one appointment; computed on the server
    public record AppointmentActionsDto(
        bool CanCancel,
        string? CancelBlockedReason,
        bool CanReschedule,
        bool CanChangeStatus,
        bool CanAddTreatmentCode,
        bool CanPlanFollowUp,
        bool AsksRevokeAccess,
        bool RevokesAutomatically);

    public record AppointmentDto(
        int Id,
        int? ReferralTreatmentId,
        DateTime StartTime,
        DateTime EndTime,
        string Status,
        string PatientName,
        string SpecialistName,
        string SpecialtyName,
        string LocationName,
        string? ReferrerNote,
        IReadOnlyList<AppointmentTreatmentDto> Treatments,
        AppointmentActionsDto Actions);

    public record UnavailabilityDto(int Id, DateTime FromTime, DateTime ToTime, string? Reason);

    public record AgendaDto(
        IReadOnlyList<AppointmentDto> Appointments,
        IReadOnlyList<UnavailabilityDto> Unavailability);

    public record CancelAppointmentRequest(bool RevokeAccess);

    public record ChangeStatusRequest(string Status);

    public record AddTreatmentCodeRequest(int TreatmentCodeId);

    // Returned to the controller so it can send the cancellation e-mail
    public record CancelAppointmentResult(
        int PatientId,
        string? PatientEmail,
        string PatientName,
        string SpecialistName,
        string SpecialtyName,
        DateTime StartTime);
}