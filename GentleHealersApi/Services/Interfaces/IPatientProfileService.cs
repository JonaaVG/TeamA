using GentleHealersApi.DTOs.Patient;

namespace GentleHealersApi.Services.Interfaces;

public interface IPatientProfileService
{
    Task<IReadOnlyList<PatientProfileHealthInsurerDto>> GetHealthInsurersAsync(
        int userId, CancellationToken cancellationToken = default);
    Task<PatientProfileDto> GetProfileAsync(int userId, CancellationToken cancellationToken = default);
    Task<PatientProfileDto> UpdateProfileAsync(int userId, UpdatePatientProfileDto profile, CancellationToken cancellationToken = default);
}
