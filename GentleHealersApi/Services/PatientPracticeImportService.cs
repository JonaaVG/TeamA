using System.Data;
using System.Net.Mail;
using System.Text.RegularExpressions;
using GentleHealersApi.DTOs;
using GentleHealersApi.DTOs.Admin;
using GentleHealersApi.DTOs.User;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Services;

public sealed class PatientPracticeImportService(
    ISqlConnectionFactory connectionFactory,
    IUserService userService,
    IEmailService emailService,
    ILogger<PatientPracticeImportService> logger) : IPatientPracticeImportService
{
    public const long MaximumFileSize = 10 * 1024 * 1024;
    private static readonly Regex PostalCodePattern = new(@"^[1-9][0-9]{3}[A-Z]{2}$", RegexOptions.Compiled);
    private static readonly Regex AddressPattern = new(@"^(?<street>.+?)[,\s]+(?<number>\d+)\s*(?<addition>[A-Za-z0-9/-]*)$", RegexOptions.Compiled);

    public async Task<PatientPracticeImportResult> ImportAsync(
        IFormFile? file, int administratorUserId, CancellationToken cancellationToken = default)
    {
        var data = await ReadFileAsync(file, cancellationToken);
        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(administratorUserId);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var errors = await ValidateDataAsync(data, connection, transaction, cancellationToken);
        if (errors.Count != 0) throw new PatientPracticeImportValidationException(errors);

        List<UserCreatedDto> createdPatients;
        try
        {
            var practiceId = await InsertPracticeAsync(data, connection, transaction, cancellationToken);
            createdPatients = new List<UserCreatedDto>(data.Patients.Count);
            var insurerIds = await EnsureInsurerIdsAsync(data.Patients, connection, transaction, cancellationToken);

            foreach (var patient in data.Patients)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var user = await userService.CreateUserAsync(new CreateUserDto
                {
                    FirstName = patient.FirstName,
                    LastName = patient.LastName,
                    Email = patient.Email,
                    RoleName = "Patient"
                }, connection, transaction);

                var address = ParseAddress(patient.Address, patient.RowNumber, "Adres", errors);
                if (address is null) throw new PatientPracticeImportValidationException(errors);

                await InsertPatientAsync(patient, address.Value, user.UserId, practiceId,
                    insurerIds[patient.Insurer.Trim()], connection, transaction, cancellationToken);
                createdPatients.Add(user);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            if (transaction.Connection is not null)
                await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        var sent = 0;
        var failed = 0;
        foreach (var patient in createdPatients)
        {
            try
            {
                await emailService.SendAsync(new EmailRequest(
                    EmailType.Activation, patient.Email, patient.FirstName, patient.ActivationLink, "Patient"), cancellationToken);
                sent++;
            }
            catch (Exception exception)
            {
                failed++;
                logger.LogError(exception, "Activation invitation could not be sent for imported patient {UserId}.", patient.UserId);
            }
        }

        var message = failed == 0
            ? "De praktijk en patiëntaccounts zijn aangemaakt. De uitnodigingen zijn verzonden."
            : "De praktijk en patiëntaccounts zijn aangemaakt, maar niet alle uitnodigingen konden worden verzonden.";
        return new PatientPracticeImportResult(createdPatients.Count, sent, failed, message);
    }

    private async Task<PatientPracticeImportData> ReadFileAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null) throw new PatientPracticeImportException("Kies een importbestand.");
        var fileName = Path.GetFileName(file.FileName.Replace('\\', '/'));
        var extension = Path.GetExtension(fileName);
        var isCsv = string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase);
        if (!isCsv && !string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".xls", StringComparison.OrdinalIgnoreCase))
            throw new PatientPracticeImportException("Kies een Excel- of CSV-bestand (.xlsx, .xls of .csv).");
        if (file.Length == 0) throw new PatientPracticeImportException("Het importbestand is leeg.");
        if (file.Length > MaximumFileSize) throw new PatientPracticeImportException("Het importbestand mag maximaal 10 MB groot zijn.");
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = file.OpenReadStream();
        return new PatientPracticeImportFileReader().Read(stream, isCsv);
    }

    private static async Task<List<PatientPracticeImportIssue>> ValidateDataAsync(
        PatientPracticeImportData data, SqlConnection connection, SqlTransaction? transaction, CancellationToken cancellationToken)
    {
        var errors = new List<PatientPracticeImportIssue>();
        ValidateRequired(data.PracticeName, "Praktijknaam", 150, null, errors);
        ValidateEmail(data.PracticeEmail, "Praktijk e-mailadres", null, errors);
        ValidateRequired(data.PracticePhone, "Praktijk telefoonnummer", 30, null, errors);
        ValidatePhone(data.PracticePhone, "Praktijk telefoonnummer", null, errors);
        if (data.PracticeCity.Length is 0 or > 100) errors.Add(new(null, "Praktijk plaats", "De plaats is verplicht en mag maximaal 100 tekens bevatten."));
        if (!PostalCodePattern.IsMatch(data.PracticePostalCode)) errors.Add(new(null, "Praktijk postcode", "Vul een Nederlandse postcode in, bijvoorbeeld 1234AB."));
        if (ParseAddress(data.PracticeAddress, null, "Praktijkadres", errors) is null && data.PracticeAddress.Length > 0) { }

        var duplicateBsns = new HashSet<string>(StringComparer.Ordinal);
        var duplicateEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var firstBsnRows = new HashSet<string>(StringComparer.Ordinal);
        var firstEmailRows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var patient in data.Patients)
        {
            ValidateRequired(patient.FirstName, "Voornaam", 100, patient.RowNumber, errors);
            ValidateRequired(patient.LastName, "Achternaam", 100, patient.RowNumber, errors);
            if (patient.DateOfBirth == default || patient.DateOfBirth > DateOnly.FromDateTime(DateTime.Today)
                || patient.DateOfBirth < DateOnly.FromDateTime(DateTime.Today).AddYears(-150))
                errors.Add(new(patient.RowNumber, "Geboortedatum", "Vul een geldige geboortedatum in die niet in de toekomst ligt."));

            if (!IsValidBsn(patient.Bsn)) errors.Add(new(patient.RowNumber, "BSN", "Het BSN moet uit 9 cijfers bestaan en voldoen aan de elfproef."));
            else if (!firstBsnRows.Add(patient.Bsn)) duplicateBsns.Add(patient.Bsn);

            ValidateEmail(patient.Email, "E-mailadres", patient.RowNumber, errors);
            if (patient.Email.Length > 0 && !firstEmailRows.Add(patient.Email.Trim())) duplicateEmails.Add(patient.Email.Trim());
            ValidateRequired(patient.Phone, "Telefoonnummer", 20, patient.RowNumber, errors);
            ValidatePhone(patient.Phone, "Telefoonnummer", patient.RowNumber, errors);
            if (ParseAddress(patient.Address, patient.RowNumber, "Adres", errors) is null && patient.Address.Length > 0) { }
            if (!PostalCodePattern.IsMatch(patient.PostalCode)) errors.Add(new(patient.RowNumber, "Postcode", "Vul een Nederlandse postcode in, bijvoorbeeld 1234AB."));
            ValidateRequired(patient.City, "Woonplaats", 100, patient.RowNumber, errors);
            ValidateRequired(patient.Insurer, "Zorgverzekeraar", 150, patient.RowNumber, errors);
            ValidateRequired(patient.PolicyNumber, "Polisnummer", 50, patient.RowNumber, errors);
        }

        foreach (var bsn in duplicateBsns)
            foreach (var patient in data.Patients.Where(patient => patient.Bsn == bsn))
                errors.Add(new(patient.RowNumber, "BSN", "Dit BSN komt meerdere keren in het importbestand voor."));
        foreach (var email in duplicateEmails)
            foreach (var patient in data.Patients.Where(patient => string.Equals(patient.Email.Trim(), email, StringComparison.OrdinalIgnoreCase)))
                errors.Add(new(patient.RowNumber, "E-mailadres", "Dit e-mailadres komt meerdere keren in het importbestand voor."));

        if (data.PracticeName.Length > 0)
        {
            if (await ExistsAsync(connection, transaction,
                "SELECT 1 FROM dbo.GeneralPractitionerPractice WHERE PracticeName = @Value", "@Value", data.PracticeName, cancellationToken))
                errors.Add(new(null, "Praktijknaam", "Er bestaat al een praktijk met deze naam."));
        }
        if (data.PracticeEmail.Length > 0 && await ExistsAsync(connection, transaction,
            "SELECT 1 FROM dbo.GeneralPractitionerPractice WHERE Email = @Value", "@Value", data.PracticeEmail.Trim(), cancellationToken))
            errors.Add(new(null, "Praktijk e-mailadres", "Er bestaat al een praktijk met dit e-mailadres."));

        foreach (var patient in data.Patients)
        {
            if (IsValidBsn(patient.Bsn) && await ExistsAsync(connection, transaction,
                "SELECT 1 FROM dbo.Patient WHERE Bsn = @Value", "@Value", patient.Bsn, cancellationToken))
                errors.Add(new(patient.RowNumber, "BSN", "Dit BSN bestaat al in de database."));
            if (patient.Email.Length > 0 && await ExistsAsync(connection, transaction,
                "SELECT 1 FROM dbo.AppUser WHERE Email = @Value", "@Value", patient.Email.Trim().ToLowerInvariant(), cancellationToken))
                errors.Add(new(patient.RowNumber, "E-mailadres", "Er bestaat al een account met dit e-mailadres."));
        }

        return errors;
    }

    private static void ValidateRequired(string value, string field, int maximumLength, int? rowNumber,
        ICollection<PatientPracticeImportIssue> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength)
            errors.Add(new(rowNumber, field, $"{field} is verplicht en mag maximaal {maximumLength} tekens bevatten."));
    }

    private static void ValidateEmail(string value, string field, int? rowNumber,
        ICollection<PatientPracticeImportIssue> errors)
    {
        try
        {
            if (value.Length is 0 or > 256 || !string.Equals(new MailAddress(value).Address, value.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new FormatException();
        }
        catch (FormatException)
        {
            errors.Add(new(rowNumber, field, $"{field} is verplicht en moet een geldig e-mailadres bevatten."));
        }
    }

    private static void ValidatePhone(string value, string field, int? rowNumber,
        ICollection<PatientPracticeImportIssue> errors)
    {
        var digits = value.Count(char.IsAsciiDigit);
        if (value.Length > 0 && (digits is < 7 or > 15
            || value.Any(character => !char.IsAsciiDigit(character) && character is not '+' and not ' ' and not '(' and not ')' and not '-' and not '/')))
            errors.Add(new(rowNumber, field, $"{field} bevat een ongeldig telefoonnummer."));
    }

    private static (string Street, int HouseNumber, string? Addition)? ParseAddress(
        string value, int? rowNumber, string field, ICollection<PatientPracticeImportIssue> errors)
    {
        var match = AddressPattern.Match(value.Trim());
        if (!match.Success || match.Groups["street"].Value.Trim().Length > 150
            || !int.TryParse(match.Groups["number"].Value, out var number) || number <= 0
            || match.Groups["addition"].Value.Length > 10)
        {
            errors.Add(new(rowNumber, field, $"{field} moet een straat en huisnummer bevatten, bijvoorbeeld Dorpsstraat 12A."));
            return null;
        }
        return (match.Groups["street"].Value.Trim().TrimEnd(','), number,
            string.IsNullOrWhiteSpace(match.Groups["addition"].Value) ? null : match.Groups["addition"].Value);
    }

    private static bool IsValidBsn(string bsn)
    {
        if (bsn.Length != 9 || !bsn.All(char.IsAsciiDigit)) return false;
        var sum = 0;
        for (var index = 0; index < 8; index++) sum += (bsn[index] - '0') * (9 - index);
        sum -= bsn[8] - '0';
        return sum > 0 && sum % 11 == 0;
    }

    private static async Task<bool> ExistsAsync(SqlConnection connection, SqlTransaction? transaction,
        string query, string parameter, object value, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(query, connection, transaction);
        command.Parameters.AddWithValue(parameter, value);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private static async Task<Dictionary<string, int>> EnsureInsurerIdsAsync(
        IReadOnlyList<PatientPracticeImportPatient> patients,
        SqlConnection connection,
        SqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        var insurers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in patients
                     .Select(patient => patient.Insurer.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await using var command = new SqlCommand("""
                DECLARE @HealthInsurerId int;

                SELECT @HealthInsurerId = HealthInsurerId
                FROM dbo.HealthInsurer WITH (UPDLOCK, HOLDLOCK)
                WHERE Name = @Name;

                IF @HealthInsurerId IS NULL
                BEGIN
                    INSERT INTO dbo.HealthInsurer (Name) VALUES (@Name);
                    SET @HealthInsurerId = CONVERT(int, SCOPE_IDENTITY());
                END;

                SELECT @HealthInsurerId;
                """, connection, transaction);
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = name;
            var id = await command.ExecuteScalarAsync(cancellationToken);
            if (id is null or DBNull)
                throw new InvalidOperationException("De zorgverzekeraar kon niet worden verwerkt.");

            insurers[name] = Convert.ToInt32(id);
        }

        return insurers;
    }

    private static async Task<int> InsertPracticeAsync(PatientPracticeImportData data,
        SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        var address = ParseAddress(data.PracticeAddress, null, "Praktijkadres", new List<PatientPracticeImportIssue>())!.Value;
        await using var command = new SqlCommand("""
            INSERT INTO dbo.GeneralPractitionerPractice
                (PracticeName, Email, Street, HouseNumber, HouseNumberAddition, PostalCode, City, Phone)
            VALUES (@Name, @Email, @Street, @HouseNumber, @Addition, @PostalCode, @City, @Phone);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """, connection, transaction);
        command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = data.PracticeName.Trim();
        command.Parameters.Add("@Email", SqlDbType.NVarChar, 256).Value = data.PracticeEmail.Trim().ToLowerInvariant();
        command.Parameters.Add("@Street", SqlDbType.NVarChar, 150).Value = address.Street;
        command.Parameters.Add("@HouseNumber", SqlDbType.Int).Value = address.HouseNumber;
        command.Parameters.Add("@Addition", SqlDbType.NVarChar, 10).Value = (object?)address.Addition ?? DBNull.Value;
        command.Parameters.Add("@PostalCode", SqlDbType.Char, 6).Value = data.PracticePostalCode;
        command.Parameters.Add("@City", SqlDbType.NVarChar, 100).Value = data.PracticeCity.Trim();
        command.Parameters.Add("@Phone", SqlDbType.NVarChar, 30).Value = data.PracticePhone.Trim();
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task InsertPatientAsync(PatientPracticeImportPatient patient,
        (string Street, int HouseNumber, string? Addition) address, int userId, int practiceId, int insurerId,
        SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            INSERT INTO dbo.Patient
                (UserId, PracticeId, Bsn, DateOfBirth, Street, HouseNumber, HouseNumberAddition, PostalCode, City, Phone, HealthInsurerId, PolicyNumber)
            VALUES
                (@UserId, @PracticeId, @Bsn, @DateOfBirth, @Street, @HouseNumber, @Addition, @PostalCode, @City, @Phone, @InsurerId, @PolicyNumber);
            """, connection, transaction);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        command.Parameters.Add("@PracticeId", SqlDbType.Int).Value = practiceId;
        command.Parameters.Add("@Bsn", SqlDbType.Char, 9).Value = patient.Bsn;
        command.Parameters.Add("@DateOfBirth", SqlDbType.Date).Value = patient.DateOfBirth.ToDateTime(TimeOnly.MinValue);
        command.Parameters.Add("@Street", SqlDbType.NVarChar, 150).Value = address.Street;
        command.Parameters.Add("@HouseNumber", SqlDbType.Int).Value = address.HouseNumber;
        command.Parameters.Add("@Addition", SqlDbType.NVarChar, 10).Value = (object?)address.Addition ?? DBNull.Value;
        command.Parameters.Add("@PostalCode", SqlDbType.Char, 6).Value = patient.PostalCode;
        command.Parameters.Add("@City", SqlDbType.NVarChar, 100).Value = patient.City.Trim();
        command.Parameters.Add("@Phone", SqlDbType.NVarChar, 20).Value = patient.Phone.Trim();
        command.Parameters.Add("@InsurerId", SqlDbType.Int).Value = insurerId;
        command.Parameters.Add("@PolicyNumber", SqlDbType.NVarChar, 50).Value = patient.PolicyNumber.Trim();
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
