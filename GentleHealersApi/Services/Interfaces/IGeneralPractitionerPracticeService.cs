using GentleHealersApi.DTOs;

namespace GentleHealersApi.Services.Interfaces
{
    /// <summary>Provides existing GP practices for account assignment.</summary>
    public interface IGeneralPractitionerPracticeService
    {
        Task<List<GeneralPractitionerPracticeDto>> GetAvailablePracticesAsync(int userId);
    }
}
