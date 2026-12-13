using GentleHealersApi.DTOs.Patient;

namespace GentleHealersApi.Services.Interfaces;

public interface IPatientProfileService
{
    Task<PatientProfileDto> GetProfileAsync(int userId, CancellationToken cancellationToken = default);
    Task<PatientProfileDto> UpdateProfileAsync(int userId, UpdatePatientProfileDto profile, CancellationToken cancellationToken = default);
}
