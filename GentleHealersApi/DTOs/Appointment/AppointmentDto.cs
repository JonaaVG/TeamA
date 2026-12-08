using GentleHealersApi.DTOs;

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

    public record ChangeStatusRequest(string Status);

    public record AddTreatmentCodeRequest(int TreatmentCodeId);

    // ---------------------------------------------------------------- US 2.4: patient reschedule and cancel

    // Context for the reschedule page. NoticeHours comes from Setting 'ChangeCancelNoticeHours'.
    public record RescheduleContextDto(
        int AppointmentId,
        string SpecialtyName,
        string TreatmentDescription,
        DateTime CurrentStart,
        DateTime CurrentEnd,
        int DurationQuarters,
        SpecialistListItemDto Specialist,
        bool CanChange,
        int NoticeHours);

    public record RescheduleAppointmentRequest(DateTime StartTime);

    public record CancelAppointmentRequest(bool RevokeAccess);

    public enum CancelStatus
    {
        Cancelled,
        NotFound,
        TooLate,
        NotCancellable
    }

    // Result of a cancellation by the patient themselves (no e-mail is sent, so no contact details needed)
    public record CancelResult(
        CancelStatus Status,
        bool AccessRevoked = false,
        bool TreatmentReopened = false);

    // Used when a specialist or administrative staff member cancels an appointment.
    public record CancelAppointmentResult(
        int PatientId,
        string? PatientEmail,
        string PatientName,
        string SpecialistName,
        string SpecialtyName,
        DateTime StartTime);
}
