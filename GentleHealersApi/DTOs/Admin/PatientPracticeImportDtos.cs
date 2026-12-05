namespace GentleHealersApi.DTOs.Admin;

public sealed record PatientPracticeImportIssue(int? RowNumber, string Field, string Message);

public sealed record PatientPracticeImportValidationError(
    string Message,
    IReadOnlyList<PatientPracticeImportIssue> Errors);

public sealed record PatientPracticeImportResult(
    int ImportedCount,
    int InvitationEmailsSent,
    int InvitationEmailsFailed,
    string Message);

public sealed record PatientPracticeImportError(string Message);

internal sealed record PatientPracticeImportData(
    string PracticeName,
    string PracticeEmail,
    string PracticeAddress,
    string PracticePostalCode,
    string PracticeCity,
    string PracticePhone,
    IReadOnlyList<PatientPracticeImportPatient> Patients);

internal sealed record PatientPracticeImportPatient(
    int RowNumber,
    string FirstName,
    string LastName,
    DateOnly DateOfBirth,
    string Bsn,
    string Email,
    string Phone,
    string Address,
    string PostalCode,
    string City,
    string Insurer,
    string PolicyNumber);
