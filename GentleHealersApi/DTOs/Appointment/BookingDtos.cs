// DTOs/Appointment/BookingDtos.cs
namespace GentleHealersApi.DTOs.Appointment;

// Patient books via a referral. Duration/location/treatment come from the referral itself.
public sealed record CreateAppointmentRequest(int SpecialistId, DateTime StartTime, bool AcceptsRecordAccess);

// Specialist books a follow-up. Specialist is always the logged-in specialist.
public sealed record CreateFollowUpAppointmentRequest(
    int PatientId, int PreviousAppointmentId, int TreatmentCodeId, DateTime StartTime);

public sealed record TreatmentCodeListItemDto(
    int TreatmentCodeId, string Code, string Description, int DurationQuarters);

public sealed record FollowUpContextDto(
    int PatientId, string PatientName, int PreviousAppointmentId, DateTime PreviousAppointmentAt,
    string SpecialtyName, SpecialistListItemDto Specialist,
    IReadOnlyList<TreatmentCodeListItemDto> TreatmentCodes);

public sealed record AppointmentCreatedDto(
    int AppointmentId, DateTime StartTime, DateTime EndTime, int SpecialistId, string SpecialistName);

public enum BookingStatus
{
    Created, NotFound, ConsentRequired, InvalidTreatmentCode, TooSoon, SlotUnavailable, AlreadyScheduled, TooLate
}

public sealed record BookingResult(BookingStatus Status, AppointmentCreatedDto? Appointment = null);