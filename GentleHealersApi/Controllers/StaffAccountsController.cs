using GentleHealersApi.DTOs;
using GentleHealersApi.DTOs.User;
using GentleHealersApi.Exceptions;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GentleHealersApi.Controllers
{
    /// <summary>Provides authorized operations for creating staff accounts.</summary>
    [ApiController]
    [Route("api/admin/accounts")]
    [Authorize(Roles = "SystemAdministrator,AdministrativeStaff")]
    public sealed class StaffAccountsController : ControllerBase
    {
        private readonly IUserService _userService;
        private readonly IRoleService _roleService;
        private readonly ISpecialtyService _specialtyService;
        private readonly IGeneralPractitionerPracticeService _practiceService;
        private readonly IEmailService _emailService;
        private readonly ILogger<StaffAccountsController> _logger;

        public StaffAccountsController(
            IUserService userService,
            IRoleService roleService,
            ISpecialtyService specialtyService,
            IGeneralPractitionerPracticeService practiceService,
            IEmailService emailService,
            ILogger<StaffAccountsController> logger)
        {
            _userService = userService;
            _roleService = roleService;
            _specialtyService = specialtyService;
            _practiceService = practiceService;
            _emailService = emailService;
            _logger = logger;
        }

        /// <summary>Returns staff roles that the caller may assign.</summary>
        [HttpGet("roles")]
        [ProducesResponseType(typeof(List<RoleDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<RoleDto>>> GetAvailableRoles()
        {
            return Ok(await GetAssignableRolesAsync());
        }

        /// <summary>Returns the existing specialties that can be linked to a Specialist account.</summary>
        [HttpGet("specialties")]
        [ProducesResponseType(typeof(IEnumerable<SpecialtyDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<SpecialtyDto>>> GetAvailableSpecialties()
        {
            int administratorUserId = User.GetUserIdFromClaims();
            return Ok(await _specialtyService.GetSpecialtiesAsync(administratorUserId));
        }

        /// <summary>Returns existing GP practices for assigning a GeneralPractitioner account.</summary>
        [HttpGet("practices")]
        [ProducesResponseType(typeof(List<GeneralPractitionerPracticeDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<GeneralPractitionerPracticeDto>>> GetAvailablePractices()
        {
            int administratorUserId = User.GetUserIdFromClaims();
            return Ok(await _practiceService.GetAvailablePracticesAsync(administratorUserId));
        }

        /// <summary>Returns existing insurers for assigning a HealthInsurer account.</summary>
        [HttpGet("health-insurers")]
        [ProducesResponseType(typeof(List<HealthInsurerOptionDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<HealthInsurerOptionDto>>> GetAvailableHealthInsurers()
        {
            return Ok(await _userService.GetAvailableHealthInsurersAsync(User.GetUserIdFromClaims()));
        }

        private async Task<List<RoleDto>> GetAssignableRolesAsync()
        {
            var roles = await _roleService.GetAccountCreationRolesAsync();
            if (!User.IsInRole("SystemAdministrator"))
            {
                roles.RemoveAll(role => string.Equals(role.Name, "SystemAdministrator", StringComparison.OrdinalIgnoreCase));
            }

            return roles;
        }

        /// <summary>Creates an invited staff account with one of the selectable roles.</summary>
        [HttpPost]
        [ProducesResponseType(typeof(UserCreatedDto), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<UserCreatedDto>> CreateAccount([FromBody] CreateStaffAccountDto dto)
        {
            var availableRoles = await GetAssignableRolesAsync();
            var selectedRole = availableRoles.FirstOrDefault(role =>
                string.Equals(role.Name, dto.RoleName?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (selectedRole is null)
            {
                return BadRequest(new
                {
                    message = "Kies een geldige rol voor een medewerkersaccount."
                });
            }

            // Use the canonical role name returned by the database.
            bool isSpecialist = string.Equals(
                selectedRole.Name, "Specialist", StringComparison.OrdinalIgnoreCase);
            bool isGeneralPractitioner = string.Equals(
                selectedRole.Name, "GeneralPractitioner", StringComparison.OrdinalIgnoreCase);
            bool isHealthInsurer = string.Equals(
                selectedRole.Name, "HealthInsurer", StringComparison.OrdinalIgnoreCase);

            if (isSpecialist && dto.SpecialtyId is null)
            {
                return BadRequest(new { message = "Kies een specialisme voor het Specialist-account." });
            }

            if (!isSpecialist && dto.SpecialtyId is not null)
            {
                return BadRequest(new { message = "Een specialisme kan alleen aan een Specialist-account worden gekoppeld." });
            }

            if (isGeneralPractitioner && dto.PracticeId is null)
            {
                return BadRequest(new { message = "Kies een huisartsenpraktijk voor het GeneralPractitioner-account." });
            }

            if (!isGeneralPractitioner && dto.PracticeId is not null)
            {
                return BadRequest(new { message = "Een huisartsenpraktijk kan alleen aan een GeneralPractitioner-account worden gekoppeld." });
            }

            if (isHealthInsurer && dto.HealthInsurerId is null)
            {
                return BadRequest(new { message = "Kies een zorgverzekeraar voor het zorgverzekeraarsaccount." });
            }

            if (!isHealthInsurer && dto.HealthInsurerId is not null)
            {
                return BadRequest(new { message = "Een zorgverzekeraar kan alleen aan een zorgverzekeraarsaccount worden gekoppeld." });
            }

            try
            {
                int creatorUserId = User.GetUserIdFromClaims();
                var userDto = new CreateUserDto
                {
                    FirstName = dto.FirstName,
                    LastName = dto.LastName,
                    Email = dto.Email,
                    RoleName = selectedRole.Name
                };

                var created = selectedRole.Name.ToUpperInvariant() switch
                {
                    "SPECIALIST" => await _userService.CreateSpecialistAccountAsync(
                        userDto, creatorUserId, dto.SpecialtyId!.Value),
                    "GENERALPRACTITIONER" => await _userService.CreateGeneralPractitionerAccountAsync(
                        userDto, creatorUserId, dto.PracticeId!.Value),
                    "HEALTHINSURER" => await _userService.CreateHealthInsurerAccountAsync(
                        userDto, creatorUserId, dto.HealthInsurerId!.Value),
                    _ => await _userService.CreateUserAsync(userDto, creatorUserId)
                };

                try
                {
                    await _emailService.SendAsync(new EmailRequest(
                        EmailType.Activation,
                        created.Email,
                        created.FirstName,
                        created.ActivationLink,
                        selectedRole.Name));
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception,
                        "Failed to send activation email for staff account {UserId}.", created.UserId);
                }

                if (!User.IsInRole("SystemAdministrator"))
                {
                    // Staff may invite a user. Only the recipient may use the emailed activation link.
                    created.ActivationLink = string.Empty;
                }

                return StatusCode(StatusCodes.Status201Created, created);
            }
            catch (ArgumentException exception)
            {
                return BadRequest(new { message = exception.Message });
            }
            catch (InvalidOperationException exception)
            {
                return Conflict(new { message = exception.Message });
            }
            catch (EmailDeliveryException exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable,
                    new { message = exception.Message });
            }
        }
    }
}
