namespace GentleHealersApi.DTOs.Patient;

public sealed record PatientRecordDocumentDto(
    int RecordItemId,
    string Title,
    DateTime CreatedAt,
    string FileName);

public sealed record PatientRecordDocumentContent(byte[] Content, string? FileType, string FileName);
