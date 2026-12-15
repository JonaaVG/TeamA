using GentleHealersApi.DTOs.Patient;

namespace GentleHealersApi.Services.Interfaces.Patient;

public interface IPatientRecordAccessService
{
    Task<List<RecordAccessEntryDto>> GetAccessAsync(int userId);
    Task<List<ProviderSearchResultDto>> SearchProvidersAsync(int userId, string search);
    Task GrantAsync(int userId, int providerUserId);
    Task<RevokeAccessResult> RevokeAsync(int userId, int providerUserId);
}