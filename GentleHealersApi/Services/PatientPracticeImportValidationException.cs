namespace GentleHealersApi.Services;

public sealed class PatientPracticeImportValidationException(
    IReadOnlyList<GentleHealersApi.DTOs.Admin.PatientPracticeImportIssue> errors)
    : Exception("Het bestand bevat gegevens die niet geïmporteerd kunnen worden.")
{
    public IReadOnlyList<GentleHealersApi.DTOs.Admin.PatientPracticeImportIssue> Errors { get; } = errors;
}
