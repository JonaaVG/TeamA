using GentleHealersApi.DTOs.SystemAdministrator;

namespace GentleHealersApi.Services.Interfaces
{
    public interface ILocationAdminService
    {
        /// <summary>Returns all locations including their weekly opening hours.</summary>
        Task<List<LocationAdminDto>> GetAllAsync(int userId);

        /// <summary>
        /// Updates a location and its opening hours.
        /// Returns null when the location does not exist.
        /// Throws LocationValidationException when the request is invalid.
        /// </summary>
        Task<LocationAdminDto?> UpdateAsync(int userId, int locationId, UpdateLocationRequest request);
    }
}