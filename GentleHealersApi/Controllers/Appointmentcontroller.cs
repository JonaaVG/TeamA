using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Exceptions;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GentleHealersApi.Controllers;

/// <summary>
/// Controller for viewing, cancelling, updating status, and managing treatment codes on appointments.
/// </summary>
[ApiController]
[Authorize]
[Route("api/[controller]")]
public class AppointmentsController : ControllerBase
{
    private readonly IAppointmentService _appointmentService;

    public AppointmentsController(IAppointmentService appointmentService)
    {
        _appointmentService = appointmentService;
    }

    // GET api/appointments/mine
    [HttpGet("mine")]
    [Authorize(Roles = "Patient")]
    [ProducesResponseType(typeof(IReadOnlyList<AppointmentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMine()
    {
        try
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _appointmentService.GetMineAsync(userId);
            return Ok(result);
        }
        catch (AppointmentForbiddenException) { return Forbid(); }
    }

    // GET api/appointments/patient/{patientId}
    [HttpGet("patient/{patientId:int}")]
    [Authorize(Roles = "Patient, AdministrativeStaff")]
    [ProducesResponseType(typeof(IReadOnlyList<AppointmentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetForPatient([FromRoute] int patientId)
    {
        try
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _appointmentService.GetForPatientAsync(userId, patientId);
            return Ok(result);
        }
        catch (AppointmentForbiddenException) { return Forbid(); }
    }

    // GET api/appointments/agenda?specialistId=...&from=...&to=...
    [HttpGet("agenda")]
    [Authorize(Roles = "Specialist")]
    [ProducesResponseType(typeof(AgendaDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAgenda(
        [FromQuery] int? specialistId,
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to)
    {
        try
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _appointmentService.GetAgendaAsync(userId, specialistId, from, to);
            return Ok(result);
        }
        catch (AppointmentForbiddenException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    // POST api/appointments/{appointmentId}/cancel
    [HttpPost("{appointmentId:int}/cancel")]
    [ProducesResponseType(typeof(CancelAppointmentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(
        [FromRoute] int appointmentId,
        [FromBody] CancelAppointmentRequest request)
    {
        try
        {
            var userId = User.GetUserIdFromClaims();
            var result = await _appointmentService.CancelAsync(userId, appointmentId, request.RevokeAccess);
            return Ok(result);
        }
        catch (AppointmentNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (AppointmentRuleException ex) { return BadRequest(new { message = ex.Message }); }
        catch (AppointmentForbiddenException) { return Forbid(); }
    }

    // PATCH api/appointments/{appointmentId}/status
    [HttpPatch("{appointmentId:int}/status")]
    [Authorize(Roles = "Specialist, AdministrativeStaff")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangeStatus(
        [FromRoute] int appointmentId,
        [FromBody] ChangeAppointmentStatusRequest request)
    {
        try
        {
            var userId = User.GetUserIdFromClaims();
            await _appointmentService.ChangeStatusAsync(userId, appointmentId, request.Status);
            return NoContent();
        }
        catch (AppointmentNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (AppointmentRuleException ex) { return BadRequest(new { message = ex.Message }); }
        catch (AppointmentForbiddenException) { return Forbid(); }
    }

    // POST api/appointments/{appointmentId}/treatments
    [HttpPost("{appointmentId:int}/treatments")]
    [Authorize(Roles = "Specialist")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> AddTreatmentCode(
        [FromRoute] int appointmentId,
        [FromBody] AddTreatmentCodeRequest request)
    {
        try
        {
            var userId = User.GetUserIdFromClaims();
            await _appointmentService.AddTreatmentCodeAsync(userId, appointmentId, request.TreatmentCodeId);
            return NoContent();
        }
        catch (AppointmentNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (AppointmentRuleException ex) { return BadRequest(new { message = ex.Message }); }
        catch (AppointmentForbiddenException) { return Forbid(); }
    }
}

public sealed record CancelAppointmentRequest(bool RevokeAccess);

public sealed record ChangeAppointmentStatusRequest(string Status);

public sealed record AddTreatmentCodeRequest(int TreatmentCodeId);