using GentleHealersApi.Exceptions;
using GentleHealersApi.Extensions;
using GentleHealersApi.DTOs.SystemAdministrator;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GentleHealersApi.Controllers
{
    [ApiController]
    [Route("api/admin/locations")]
    [Authorize(Roles = "SystemAdministrator")]
    public class LocationsAdminController : ControllerBase
    {
        private readonly ILocationAdminService _locationAdminService;

        public LocationsAdminController(ILocationAdminService locationAdminService)
        {
            _locationAdminService = locationAdminService;
        }

        /// <summary>
        /// Returns all locations with their opening hours.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var userId = User.GetUserIdFromClaims();
            return Ok(await _locationAdminService.GetAllAsync(userId));
        }

        /// <summary>
        /// Updates the details and opening hours of one location.
        /// </summary>
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateLocationRequest request)
        {
            var userId = User.GetUserIdFromClaims();

            try
            {
                var result = await _locationAdminService.UpdateAsync(userId, id, request);
                return result == null ? NotFound() : Ok(result);
            }
            catch (LocationValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }
    }
}