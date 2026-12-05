using GentleHealersApi.DTOs;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services
{
    /// <summary>Loads practices that already exist in the database.</summary>
    public sealed class GeneralPractitionerPracticeService : IGeneralPractitionerPracticeService
    {
        private readonly ISqlConnectionFactory _connectionFactory;

        public GeneralPractitionerPracticeService(ISqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<List<GeneralPractitionerPracticeDto>> GetAvailablePracticesAsync(int userId)
        {
            var practices = new List<GeneralPractitionerPracticeDto>();

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            await using var command = new SqlCommand("""
                SELECT PracticeId, PracticeName
                FROM dbo.GeneralPractitionerPractice
                ORDER BY PracticeName;
                """, connection);
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                practices.Add(new GeneralPractitionerPracticeDto
                {
                    PracticeId = reader.GetInt32(reader.GetOrdinal("PracticeId")),
                    PracticeName = reader.GetString(reader.GetOrdinal("PracticeName"))
                });
            }

            return practices;
        }
    }
}
