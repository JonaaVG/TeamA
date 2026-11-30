using GentleHealersApi.DTOs;

namespace GentleHealersApi.Services.Interfaces
{
    public interface ITreatmentCodeService
    {
        Task<IEnumerable<GetTreatmentCodeDto>> GetActiveTreatmentCodesAsync(int userId);
    }
}