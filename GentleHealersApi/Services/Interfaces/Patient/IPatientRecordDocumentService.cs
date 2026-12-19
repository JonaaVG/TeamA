using GentleHealersApi.DTOs.Patient;

namespace GentleHealersApi.Services.Interfaces.Patient;

public interface IPatientRecordDocumentService
{
    Task<IReadOnlyList<PatientRecordDocumentDto>> GetDocumentsAsync(
        int patientId, int userId, CancellationToken cancellationToken = default);

    Task<PatientRecordDocumentContent?> GetContentAsync(
        int patientId, int userId, int recordItemId, CancellationToken cancellationToken = default);

    Task<PatientRecordDocumentUploadDto> UploadAsync(
        int patientId, int userId, string? title, IFormFile? file, CancellationToken cancellationToken = default);
}
