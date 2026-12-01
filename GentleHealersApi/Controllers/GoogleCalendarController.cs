using GentleHealersApi.DTOs.GoogleCalendar;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace GentleHealersApi.Controllers;

[ApiController]
public class GoogleCalendarController : ControllerBase
{
    private readonly IGoogleCalendarService _googleCalendarService;
    private readonly GoogleCalendarOptions _options;

    public GoogleCalendarController(
        IGoogleCalendarService googleCalendarService,
        IOptions<GoogleCalendarOptions> options)
    {
        _googleCalendarService = googleCalendarService;
        _options = options.Value;
    }

    // Status voor de instellingenpagina van de specialist
    [HttpGet("api/specialists/me/google-calendar")]
    [Authorize(Roles = "Specialist")]
    public async Task<ActionResult<GoogleCalendarStatusDto>> GetStatus()
    {
        var userId = User.GetUserIdFromClaims();
        return Ok(await _googleCalendarService.GetStatusAsync(userId));
    }

    // AC 5.9.1: frontend stuurt de browser door naar de teruggegeven url
    [HttpPost("api/specialists/me/google-calendar/connect")]
    [Authorize(Roles = "Specialist")]
    public ActionResult<GoogleCalendarConnectDto> Connect()
    {
        var userId = User.GetUserIdFromClaims();
        return Ok(new GoogleCalendarConnectDto(_googleCalendarService.CreateAuthorizationUrl(userId)));
    }

    // Google stuurt de browser hierheen (geen JWT mogelijk, de gebruiker wordt herkend via de beveiligde "state")
    [HttpGet("api/google-calendar/callback")]
    [AllowAnonymous]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
    {
        var result = await _googleCalendarService.HandleCallbackAsync(code, state, error);
        return Redirect($"{_options.FrontendSettingsUrl}?googleCalendar={result}");
    }
}