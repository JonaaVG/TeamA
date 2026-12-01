using GentleHealersApi.DTOs.Admin;

namespace GentleHealersApi.Services.Interfaces;

public interface IPatientPracticeImportService
{
    Task<PatientPracticeImportResult> ImportAsync(IFormFile? file, int administratorUserId, CancellationToken cancellationToken = default);
}
