using System.Data;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Controllers;

[ApiController]
[Authorize(Roles = "Specialist")]
[Route("api/specialists/me/profile")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SpecialistProfileController(ISqlConnectionFactory connectionFactory) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SpecialistProfileDto>> Get(CancellationToken cancellationToken)
    {
        int userId;
        try
        {
            userId = User.GetUserIdFromClaims();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }

        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            SELECT u.FirstName, u.LastName, sp.Name
            FROM dbo.Specialist AS s
            INNER JOIN dbo.AppUser AS u ON u.UserId = s.UserId
            LEFT JOIN dbo.SpecialistSpecialty AS ss ON ss.SpecialistId = s.SpecialistId
            LEFT JOIN dbo.Specialty AS sp ON sp.SpecialtyId = ss.SpecialtyId
            WHERE s.UserId = @UserId
            ORDER BY sp.Name;
            """, connection);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return NotFound();
        var name = $"{reader.GetString(0)} {reader.GetString(1)}";
        var specialties = new List<string>();
        do
        {
            if (!reader.IsDBNull(2)) specialties.Add(reader.GetString(2));
        } while (await reader.ReadAsync(cancellationToken));

        return Ok(new SpecialistProfileDto(name, specialties));
    }

    public sealed record SpecialistProfileDto(string Name, IReadOnlyList<string> Specialties);
}
