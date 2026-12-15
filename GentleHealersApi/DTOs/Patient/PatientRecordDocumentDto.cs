namespace GentleHealersApi.DTOs.Patient;

public sealed record PatientRecordDocumentDto(
    int RecordItemId,
    string Title,
    DateTime CreatedAt,
    string? FileName,
    string? Content = null,
    string AuthorName = "",
    string AuthorRole = "");

public sealed record PatientRecordDocumentContent(byte[] Content, string? FileType, string FileName);

public sealed record PatientRecordDocumentUploadDto(
    int RecordItemId,
    string Title,
    string FileName,
    long FileSizeBytes,
    DateTime CreatedAt);
