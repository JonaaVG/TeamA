using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.StaticFiles;
using System.Data;

namespace GentleHealersApi.Services.Patient;

public sealed class PatientRecordItemService(ISqlConnectionFactory connectionFactory) : IPatientRecordItemService
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "Document", "TreatmentReport", "TestResult", "Diagnosis"
    };
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp",
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx"
    };
    private const long MaximumFileSizeBytes = 10 * 1024 * 1024;

    public async Task<IReadOnlyList<PatientRecordItemDto>> GetItemsAsync(
        int patientId, int userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            SELECT ri.RecordItemId, ri.PatientId, ri.Type, ri.Title, ri.Content,
                   CONCAT(u.FirstName, N' ', u.LastName) AS AuthorName, r.Name AS AuthorRole, ri.CreatedAt, ri.FileName
            FROM dbo.RecordItem AS ri
            INNER JOIN dbo.AppUser AS u ON u.UserId = ri.CreatedByUserId
            INNER JOIN dbo.Role AS r ON r.RoleId = u.RoleId
            WHERE ri.PatientId = @PatientId
              AND (ri.Content IS NOT NULL OR ri.FileName IS NOT NULL)
            ORDER BY ri.CreatedAt DESC, ri.RecordItemId DESC;
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;

        var items = new List<PatientRecordItemDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            items.Add(Map(reader) with { FileName = reader.IsDBNull(8) ? null : reader.GetString(8) });
        return items;
    }

    public async Task<IReadOnlyList<PatientTreatmentHistoryDto>> GetTreatmentHistoryAsync(
        int patientId, int userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        // Appointment is not covered by the RecordItem security policy.
        await using var command = new SqlCommand("""
            SELECT att.AppointmentTreatmentId, a.StartTime, tc.Description
            FROM dbo.Appointment AS a
            INNER JOIN dbo.AppointmentTreatment AS att ON att.AppointmentId = a.AppointmentId
            INNER JOIN dbo.TreatmentCode AS tc ON tc.TreatmentCodeId = att.TreatmentCodeId
            WHERE a.PatientId = @PatientId
              AND a.Status = N'Completed'
              AND a.CancelledAt IS NULL
              AND EXISTS (SELECT 1 FROM Security.fn_RecordItemPredicate(@PatientId))
            ORDER BY a.StartTime DESC, att.AppointmentTreatmentId DESC;
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;

        var treatments = new List<PatientTreatmentHistoryDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            treatments.Add(new PatientTreatmentHistoryDto(
                reader.GetInt32(0), reader.GetDateTime(1), reader.GetString(2)));
        return treatments;
    }

    public async Task<PatientRecordItemDto> AddAsync(
        int patientId, SavePatientRecordItemRequest request, int userId, CancellationToken cancellationToken = default)
    {
        var type = request.Type?.Trim() ?? string.Empty;
        var title = request.Title?.Trim() ?? string.Empty;
        var content = request.Content?.Trim() ?? string.Empty;

        if (!AllowedTypes.Contains(type))
            throw new ArgumentException("Kies een geldig type: TreatmentReport, TestResult of Diagnosis.");
        if (title.Length is 0 or > 200)
            throw new ArgumentException("Vul een titel in van maximaal 200 tekens.");
        if (content.Length > 500)
            throw new ArgumentException("De notitie mag maximaal 500 tekens bevatten.");
        if (content.Length == 0)
            throw new ArgumentException("Vul de inhoud van het dossieritem in.");

        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            DECLARE @Inserted TABLE (RecordItemId INT, PatientId INT, Type NVARCHAR(30), Title NVARCHAR(200), Content NVARCHAR(MAX), CreatedAt DATETIME2);

            INSERT INTO dbo.RecordItem (PatientId, Type, Title, Content, CreatedByUserId)
            OUTPUT INSERTED.RecordItemId, INSERTED.PatientId, INSERTED.Type, INSERTED.Title, INSERTED.Content, INSERTED.CreatedAt
                INTO @Inserted
            VALUES (@PatientId, @Type, @Title, @Content, @UserId);

            SELECT i.RecordItemId, i.PatientId, i.Type, i.Title, i.Content,
                   CONCAT(u.FirstName, N' ', u.LastName) AS AuthorName, r.Name AS AuthorRole, i.CreatedAt
            FROM @Inserted AS i
            INNER JOIN dbo.AppUser AS u ON u.UserId = @UserId
            INNER JOIN dbo.Role AS r ON r.RoleId = u.RoleId;
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;
        command.Parameters.Add("@Type", SqlDbType.NVarChar, 30).Value = type;
        command.Parameters.Add("@Title", SqlDbType.NVarChar, 200).Value = title;
        command.Parameters.Add("@Content", SqlDbType.NVarChar, -1).Value = content;
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("Het dossieritem kon niet worden opgeslagen.");
        return Map(reader);
    }

    public async Task<PatientRecordItemDto> AddFormAsync(
        int patientId, SavePatientRecordItemFormRequest request, int userId, CancellationToken cancellationToken = default)
    {
        var type = request.Type?.Trim() ?? string.Empty;
        var title = request.Title?.Trim() ?? string.Empty;
        var contentText = string.IsNullOrWhiteSpace(request.Content) ? null : request.Content.Trim();
        var file = request.File;

        if (!AllowedTypes.Contains(type))
            throw new ArgumentException("Kies Verslag, Uitslag, Diagnose of Document.");
        if (title.Length is 0 or > 200)
            throw new ArgumentException("Vul een titel in van maximaal 200 tekens.");
        if (contentText is { Length: > 500 })
            throw new ArgumentException("De notitie mag maximaal 500 tekens bevatten.");
        if (type != "Document" && contentText is null)
            throw new ArgumentException("Vul de notitie in.");
        if (type == "Document" && contentText is null && (file is null || file.Length == 0))
            throw new ArgumentException("Voeg een notitie of een bestand toe.");
        if (file is not null)
        {
            if (file.Length == 0)
                throw new ArgumentException("Het gekozen bestand is leeg.");
            if (file.Length > MaximumFileSizeBytes)
                throw new ArgumentException("Het bestand is te groot. De maximale bestandsgrootte is 10 MB.");
        }

        string? safeFileName = null;
        string? storedFileType = null;
        byte[]? fileContent = null;
        if (file is not null)
        {
            safeFileName = Path.GetFileName(file.FileName.Replace('\\', '/'));
            if (safeFileName.Length is 0 or > 255)
                throw new ArgumentException("De bestandsnaam moet maximaal 255 tekens bevatten.");
            var extension = Path.GetExtension(safeFileName);
            if (!AllowedExtensions.Contains(extension))
                throw new ArgumentException("Bestandstype niet toegestaan. Toegestaan: pdf, jpg, jpeg, png, gif, bmp, webp, doc, docx, xls, xlsx, ppt en pptx.");

            var provider = new FileExtensionContentTypeProvider();
            var detectedType = provider.TryGetContentType(safeFileName, out var mappedType)
                ? mappedType
                : "application/octet-stream";
            storedFileType = detectedType.Length <= 50 ? detectedType : extension.ToLowerInvariant();
            await using var memoryStream = new MemoryStream((int)file.Length);
            await file.CopyToAsync(memoryStream, cancellationToken);
            fileContent = memoryStream.ToArray();
        }

        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(userId);
        await using var command = new SqlCommand("""
            DECLARE @Inserted TABLE (RecordItemId INT, PatientId INT, Type NVARCHAR(30), Title NVARCHAR(200), Content NVARCHAR(MAX), CreatedAt DATETIME2);

            INSERT INTO dbo.RecordItem
                (PatientId, Type, Title, Content, FileName, FileType, FileSizeBytes, FileContent, CreatedByUserId)
            OUTPUT INSERTED.RecordItemId, INSERTED.PatientId, INSERTED.Type, INSERTED.Title, INSERTED.Content, INSERTED.CreatedAt
                INTO @Inserted
            VALUES
                (@PatientId, @Type, @Title, @Content, @FileName, @FileType, @FileSizeBytes, @FileContent, @UserId);

            SELECT i.RecordItemId, i.PatientId, i.Type, i.Title, i.Content,
                   CONCAT(u.FirstName, N' ', u.LastName) AS AuthorName, r.Name AS AuthorRole, i.CreatedAt
            FROM @Inserted AS i
            INNER JOIN dbo.AppUser AS u ON u.UserId = @UserId
            INNER JOIN dbo.Role AS r ON r.RoleId = u.RoleId;
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;
        command.Parameters.Add("@Type", SqlDbType.NVarChar, 30).Value = type;
        command.Parameters.Add("@Title", SqlDbType.NVarChar, 200).Value = title;
        command.Parameters.Add("@Content", SqlDbType.NVarChar, -1).Value = (object?)contentText ?? DBNull.Value;
        command.Parameters.Add("@FileName", SqlDbType.NVarChar, 255).Value = (object?)safeFileName ?? DBNull.Value;
        command.Parameters.Add("@FileType", SqlDbType.NVarChar, 50).Value = (object?)storedFileType ?? DBNull.Value;
        command.Parameters.Add("@FileSizeBytes", SqlDbType.BigInt).Value = fileContent?.LongLength is long size ? size : DBNull.Value;
        command.Parameters.Add("@FileContent", SqlDbType.VarBinary, -1).Value = (object?)fileContent ?? DBNull.Value;
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("Het dossieritem kon niet worden opgeslagen.");
        return Map(reader);
    }

    private static PatientRecordItemDto Map(SqlDataReader reader) => new(
        reader.GetInt32(0),
        reader.GetInt32(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetString(5),
        reader.GetString(6),
        reader.GetDateTime(7));
}
