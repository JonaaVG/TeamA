namespace GentleHealersApi.DTOs.Appointment;

public record SpecialistListItemDto(int SpecialistId, string FullName);

public record SchedulingContextDto(
    int ReferralTreatmentId,
    string SpecialtyName,
    string TreatmentDescription,
    string ReferredBy,
    DateTime ReferredAt,
    int DurationQuarters,
    List<SpecialistListItemDto> Specialists);

public record DayScheduleDto(DateTime Date, List<DateTime> Slots);

public record WeekScheduleDto(
    DateTime WeekStart,
    DateTime WeekEnd,
    int DurationQuarters,
    bool CalendarChecked,
    List<DayScheduleDto> Days,
    bool CalendarUnavailable = false);
