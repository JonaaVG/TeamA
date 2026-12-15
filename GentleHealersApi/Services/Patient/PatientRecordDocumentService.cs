using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.StaticFiles;
using System.Data;

namespace GentleHealersApi.Services.Patient;

public sealed class PatientRecordDocumentService(ISqlConnectionFactory connectionFactory) : IPatientRecordDocumentService
{
    public const long MaximumFileSizeBytes = 10 * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp",
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx"
    };

    public async Task<IReadOnlyList<PatientRecordDocumentDto>> GetDocumentsAsync(
        int patientId, int userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            SELECT ri.RecordItemId, ri.Title, ri.CreatedAt, ri.FileName, ri.Content,
                   CONCAT(u.FirstName, N' ', u.LastName) AS AuthorName, r.Name AS AuthorRole
            FROM dbo.RecordItem AS ri
            INNER JOIN dbo.AppUser AS u ON u.UserId = ri.CreatedByUserId
            INNER JOIN dbo.Role AS r ON r.RoleId = u.RoleId
            WHERE ri.PatientId = @PatientId
              AND ri.Type = N'Document'
            ORDER BY ri.CreatedAt DESC, ri.RecordItemId DESC;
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
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6)));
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

    public async Task<PatientRecordDocumentUploadDto> UploadAsync(
        int patientId, int userId, string? title, IFormFile? file, CancellationToken cancellationToken = default)
    {
        if (file is null || file.Length == 0)
            throw new ArgumentException("Selecteer een document om te uploaden.");
        if (file.Length > MaximumFileSizeBytes)
            throw new ArgumentException("Het bestand is te groot. De maximale bestandsgrootte is 10 MB.");

        var safeFileName = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (safeFileName.Length is 0 or > 255)
            throw new ArgumentException("De bestandsnaam moet maximaal 255 tekens bevatten.");

        var cleanTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(safeFileName).Trim()
            : title.Trim();
        if (cleanTitle.Length is 0 or > 200)
            throw new ArgumentException("De titel moet maximaal 200 tekens bevatten.");

        var extension = Path.GetExtension(safeFileName);
        if (!AllowedExtensions.Contains(extension))
            throw new ArgumentException("Bestandstype niet toegestaan. Toegestaan: pdf, jpg, jpeg, png, gif, bmp, webp, doc, docx, xls, xlsx, ppt en pptx.");

        var contentTypeProvider = new FileExtensionContentTypeProvider();
        var detectedContentType = contentTypeProvider.TryGetContentType(safeFileName, out var mappedContentType)
            ? mappedContentType
            : "application/octet-stream";
        // RecordItem.FileType is NVARCHAR(50); long Office MIME types are stored as an extension.
        var storedFileType = detectedContentType.Length <= 50 ? detectedContentType : extension.ToLowerInvariant();

        await using var memoryStream = new MemoryStream((int)file.Length);
        await file.CopyToAsync(memoryStream, cancellationToken);
        var content = memoryStream.ToArray();

        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            DECLARE @Inserted TABLE (RecordItemId INT, Title NVARCHAR(200), FileName NVARCHAR(255), FileSizeBytes BIGINT, CreatedAt DATETIME2);

            INSERT INTO dbo.RecordItem
                (PatientId, Type, Title, FileName, FileType, FileSizeBytes, FileContent, CreatedByUserId)
            OUTPUT INSERTED.RecordItemId, INSERTED.Title, INSERTED.FileName, INSERTED.FileSizeBytes, INSERTED.CreatedAt
                INTO @Inserted
            VALUES
                (@PatientId, N'Document', @Title, @FileName, @FileType, @FileSizeBytes, @FileContent, @UserId);

            SELECT RecordItemId, Title, FileName, FileSizeBytes, CreatedAt FROM @Inserted;
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;
        command.Parameters.Add("@Title", SqlDbType.NVarChar, 200).Value = cleanTitle;
        command.Parameters.Add("@FileName", SqlDbType.NVarChar, 255).Value = safeFileName;
        command.Parameters.Add("@FileType", SqlDbType.NVarChar, 50).Value = storedFileType;
        command.Parameters.Add("@FileSizeBytes", SqlDbType.BigInt).Value = content.LongLength;
        command.Parameters.Add("@FileContent", SqlDbType.VarBinary, -1).Value = content;
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("Het document kon niet worden opgeslagen.");

        return new PatientRecordDocumentUploadDto(
            reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetDateTime(4));
    }
}
