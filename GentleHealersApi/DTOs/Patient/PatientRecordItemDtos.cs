namespace GentleHealersApi.DTOs.Patient;

public sealed record SavePatientRecordItemRequest(string? Type, string? Title, string? Content);

public sealed record PatientRecordItemDto(
    int RecordItemId,
    int PatientId,
    string Type,
    string Title,
    string? Content,
    string AuthorName,
    string AuthorRole,
    DateTime CreatedAt,
    string? FileName = null);

public sealed record PatientTreatmentHistoryDto(
    int AppointmentTreatmentId,
    DateTime StartTime,
    string Description);

public sealed record PatientRecordPatientDto(
    int PatientId,
    string FirstName,
    string LastName,
    string Email);

public sealed record SavePatientRecordItemFormRequest(
    string? Type,
    string? Title,
    string? Content,
    IFormFile? File);
