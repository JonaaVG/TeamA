using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services.Patient;

public sealed class PatientRecordDocumentService(ISqlConnectionFactory connectionFactory) : IPatientRecordDocumentService
{
    public async Task<IReadOnlyList<PatientRecordDocumentDto>> GetDocumentsAsync(
        int patientId, int userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            SELECT RecordItemId, Title, CreatedAt, FileName
            FROM dbo.RecordItem
            WHERE PatientId = @PatientId
              AND FileName IS NOT NULL AND FileContent IS NOT NULL
            ORDER BY CreatedAt DESC, RecordItemId DESC;
            """, connection);
        command.Parameters.AddWithValue("@PatientId", patientId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var documents = new List<PatientRecordDocumentDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            documents.Add(new PatientRecordDocumentDto(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetDateTime(2),
                reader.GetString(3)));
        }

        return documents;
    }

    public async Task<PatientRecordDocumentContent?> GetContentAsync(
        int patientId, int userId, int recordItemId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            SELECT FileContent, FileType, FileName
            FROM dbo.RecordItem
            WHERE RecordItemId = @RecordItemId
              AND PatientId = @PatientId
              AND FileName IS NOT NULL
              AND FileContent IS NOT NULL;
            """, connection);
        command.Parameters.AddWithValue("@RecordItemId", recordItemId);
        command.Parameters.AddWithValue("@PatientId", patientId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        return new PatientRecordDocumentContent(
            (byte[])reader[0],
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.GetString(2));
    }
}
