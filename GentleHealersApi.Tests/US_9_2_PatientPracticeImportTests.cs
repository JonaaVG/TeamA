using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using MimeKit;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
public sealed class US_9_2_PatientPracticeImportTests : StorySeleniumTestBase
{
    private const string ImportRoute = "/beheer/praktijk-patienten/importeren";
    private const string AdminPassword = "Import-Smoke!2026";

    private static readonly string[] PracticeFields =
    [
        "Praktijknaam", "Praktijk e-mailadres", "Praktijkadres",
        "Praktijk postcode", "Praktijk plaats", "Praktijk telefoonnummer"
    ];

    private static readonly string[] PatientFields =
    [
        "Voornaam", "Achternaam", "Geboortedatum", "BSN", "E-mailadres",
        "Telefoonnummer", "Adres", "Postcode", "Woonplaats", "Zorgverzekeraar", "Polisnummer"
    ];

    private int _administratorId;

    [TestInitialize]
    public void OpenImportAsAdministrator()
    {
        var email = $"import-admin-{RandomSuffix()}@example.invalid";
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            INSERT INTO dbo.AppUser (RoleId, Email, PasswordHash, FirstName, LastName, Status)
            SELECT RoleId, @Email, @Hash, N'Import', N'Testbeheerder', N'Active'
            FROM dbo.Role WHERE Name = N'SystemAdministrator';
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """, connection);
        command.Parameters.AddWithValue("@Email", email);
        command.Parameters.AddWithValue("@Hash", BCrypt.Net.BCrypt.HashPassword(AdminPassword));
        _administratorId = Convert.ToInt32(command.ExecuteScalar());
        Assert.IsGreaterThan(0, _administratorId, "The synthetic administrator could not be created.");
        Login(email, AdminPassword);
        Open(ImportRoute);
        Wait.Until(driver => driver.FindElements(By.Id("patient-practice-import-file")).Count == 1);
    }

    // Check that each missing practice field is reported and prevents the import.
    [TestMethod]
    public void TC_9_2_1_01_RequiredPracticeFields()
    {
        var failures = new List<string>();
        foreach (var field in PracticeFields)
        {
            var file = CreateFile(1);
            var practiceEmail = file.Practice["Praktijk e-mailadres"];
            var practiceName = file.Practice["Praktijknaam"];
            file.Practice[field] = string.Empty;

            var outcome = Import(file);
            if (!outcome.Errors.Any(error => error.StartsWith(field + ":", StringComparison.OrdinalIgnoreCase)))
                failures.Add($"{field}: no field-specific validation message.");
            if (CountPractices(practiceEmail, practiceName) != 0 || CountAccounts(file.Patients[0]["E-mailadres"]) != 0)
                failures.Add($"{field}: records were created despite the missing practice field.");
        }
        Assert.IsEmpty(failures, string.Join(Environment.NewLine, failures));
    }

    // Check that each missing field on the second patient row is reported and prevents the import.
    [TestMethod]
    public void TC_9_2_1_02_RequiredPatientFields()
    {
        var failures = new List<string>();
        foreach (var field in PatientFields)
        {
            var file = CreateFile(2);
            var secondBsn = file.Patients[1]["BSN"];
            file.Patients[1][field] = string.Empty;

            var outcome = Import(file);
            if (!outcome.Errors.Any(error =>
                error.StartsWith($"Rij 3 · {field}:", StringComparison.OrdinalIgnoreCase)))
            {
                failures.Add($"{field}: no field-specific validation message for the second patient.");
            }
            if (CountPatientsWithBsn(secondBsn) != 0 || CountPractices(file.Practice["Praktijk e-mailadres"]) != 0)
                failures.Add($"{field}: records were created despite the missing patient field.");
        }
        Assert.IsEmpty(failures, string.Join(Environment.NewLine, failures));
    }

    // Reject an invalid patient email before creating any patient or practice records.
    [TestMethod]
    public void TC_9_2_2_01_InvalidPatientEmail()
    {
        var file = CreateFile(1);
        file.Patients[0]["E-mailadres"] = "patient-zonder-apenstaart.example.invalid";

        var outcome = Import(file);

        AssertValidation(outcome, "E-mailadres", "geldig e-mailadres");
        Assert.AreEqual(0, CountPatientsWithBsn(file.Patients[0]["BSN"]));
        Assert.AreEqual(0, CountPractices(file.Practice["Praktijk e-mailadres"]));
    }

    // Reject a BSN that fails its checksum validation before creating accounts or practices.
    [TestMethod]
    public void TC_9_2_2_02_InvalidBsn()
    {
        var file = CreateFile(1);
        file.Patients[0]["BSN"] = "999999991";

        var outcome = Import(file);

        AssertValidation(outcome, "BSN", "elfproef");
        Assert.AreEqual(0, CountAccounts(file.Patients[0]["E-mailadres"]));
        Assert.AreEqual(0, CountPractices(file.Practice["Praktijk e-mailadres"]));
    }

    // Reject an already registered BSN and keep the original patient as the only match.
    [TestMethod]
    public void TC_9_2_2_03_ExistingBsn()
    {
        var file = CreateFile(1);
        var bsn = file.Patients[0]["BSN"];
        CreateExistingPatient(bsn);

        var outcome = Import(file);

        AssertValidation(outcome, "BSN", "bestaat al");
        Assert.AreEqual(1, CountPatientsWithBsn(bsn));
        Assert.AreEqual(0, CountAccounts(file.Patients[0]["E-mailadres"]));
        Assert.AreEqual(0, CountPractices(file.Practice["Praktijk e-mailadres"]));
    }

    // Import both patients with their practice and insurance details, then send distinct activation links.
    [TestMethod]
    public void TC_9_2_3_01_CreateLinkedAccountsAndSendInvitations()
    {
        var mailDirectory = Environment.GetEnvironmentVariable("GH_STORY_MAIL_DIRECTORY");
        if (string.IsNullOrWhiteSpace(mailDirectory) || !Directory.Exists(mailDirectory))
            Assert.Inconclusive("The isolated SMTP inbox path GH_STORY_MAIL_DIRECTORY is unavailable.");

        var file = CreateFile(2);
        var outcome = Import(file);

        Assert.IsTrue(outcome.Success, $"The import did not succeed: {string.Join("; ", outcome.Errors)}");
        Assert.AreEqual("2", Browser.FindElement(By.CssSelector("#result-counts div:nth-of-type(1) dd")).Text);
        Assert.AreEqual(1, CountPractices(file.Practice["Praktijk e-mailadres"]));
        foreach (var patient in file.Patients)
        {
            var linkedCount = Count("""
                SELECT COUNT(*) FROM dbo.AppUser AS account
                JOIN dbo.Role AS role ON role.RoleId = account.RoleId
                JOIN dbo.Patient AS patient ON patient.UserId = account.UserId
                JOIN dbo.GeneralPractitionerPractice AS practice ON practice.PracticeId = patient.PracticeId
                JOIN dbo.HealthInsurer AS insurer ON insurer.HealthInsurerId = patient.HealthInsurerId
                WHERE account.Email = @Email AND account.Status = N'Invited' AND role.Name = N'Patient'
                    AND practice.Email = @PracticeEmail AND patient.Bsn = @Bsn
                    AND insurer.Name = @Insurer AND patient.PolicyNumber = @PolicyNumber;
                """, ("@Email", patient["E-mailadres"]), ("@PracticeEmail", file.Practice["Praktijk e-mailadres"]),
                ("@Bsn", patient["BSN"]), ("@Insurer", patient["Zorgverzekeraar"]), ("@PolicyNumber", patient["Polisnummer"]));
            Assert.AreEqual(1, linkedCount, "Each imported patient must have the imported practice, insurer and policy number.");
        }

        Assert.AreEqual("2", Browser.FindElement(By.CssSelector("#result-counts div:nth-of-type(2) dd")).Text);
        var invitations = file.Patients.Select(patient => ReadSingleInvitationToken(mailDirectory!, patient["E-mailadres"])).ToArray();
        Assert.AreNotEqual(invitations[0], invitations[1], "Each recipient must get a unique activation link.");
    }

    private ImportFile CreateFile(int numberOfPatients)
    {
        var id = RandomSuffix();
        var practice = new Dictionary<string, string>
        {
            ["Praktijknaam"] = $"Testpraktijk Lindelaan {id}",
            ["Praktijk e-mailadres"] = $"praktijk-{id}@example.invalid",
            ["Praktijkadres"] = "Testlaan 101",
            ["Praktijk postcode"] = "1234AB",
            ["Praktijk plaats"] = "Breda",
            ["Praktijk telefoonnummer"] = "0612345678"
        };

        using var connection = OpenWithAdministratorContext();
        using var existing = new SqlCommand("SELECT Bsn FROM dbo.Patient;", connection);
        using var reader = existing.ExecuteReader();
        var assignedBsns = new HashSet<string>();
        while (reader.Read())
            assignedBsns.Add(reader.GetString(0));

        var bsns = Enumerable.Range(999990000, 10_000)
            .Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Where(bsn => PassesElfproef(bsn) && !assignedBsns.Contains(bsn))
            .Take(numberOfPatients).ToArray();
        Assert.AreEqual(numberOfPatients, bsns.Length, "Not enough synthetic test BSNs are free.");

        var patients = new List<Dictionary<string, string>>();
        for (var index = 0; index < numberOfPatients; index++)
        {
            patients.Add(new Dictionary<string, string>
            {
                ["Voornaam"] = "Test",
                ["Achternaam"] = "Importpatiënt",
                ["Geboortedatum"] = "1990-05-14",
                ["BSN"] = bsns[index],
                ["E-mailadres"] = $"patient-{index}-{id}@example.invalid",
                ["Telefoonnummer"] = "0612345678",
                ["Adres"] = "Teststraat 12",
                ["Postcode"] = "1234AB",
                ["Woonplaats"] = "Breda",
                ["Zorgverzekeraar"] = "Testverzekeraar A",
                ["Polisnummer"] = $"TEST-{index}-{id}"
            });
        }
        return new ImportFile(practice, patients);
    }

    private static bool PassesElfproef(string bsn) =>
        bsn.Take(8).Select((digit, index) => (digit - '0') * (9 - index)).Sum() % 11 == bsn[8] - '0';

    private ImportOutcome Import(ImportFile file)
    {
        var path = Path.Combine(Path.GetTempPath(), $"practice-import-{Guid.NewGuid():N}.csv");
        try
        {
            var header = string.Join(';', PracticeFields.Concat(PatientFields));
            var rows = file.Patients.Select(patient => string.Join(';',
                PracticeFields.Select(field => CsvCell(file.Practice[field]))
                    .Concat(PatientFields.Select(field => CsvCell(patient[field])))));
            File.WriteAllLines(path, rows.Prepend(header), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            Browser.FindElement(By.Id("patient-practice-import-file")).SendKeys(path);
            var button = Wait.Until(driver =>
            {
                var submit = driver.FindElement(By.CssSelector(".patient-practice-import-page button.primary-button"));
                return submit.Enabled ? submit : null;
            });
            button!.Click();

            return Wait.Until(driver =>
            {
                if (driver.FindElements(By.Id("result-heading")).Any(result => result.Displayed))
                    return new ImportOutcome(true, []);

                var alert = driver.FindElements(By.CssSelector(".patient-practice-import-page .error-card"))
                    .FirstOrDefault(element => element.Displayed);
                if (alert is null)
                    return null;
                var errors = alert.FindElements(By.CssSelector(".error-list li")).Select(issue => issue.Text).ToArray();
                return new ImportOutcome(false, errors.Length > 0 ? errors : [alert.Text]);
            })!;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string CsvCell(string value) =>
        value.IndexOfAny([';', '"', '\r', '\n']) < 0 ? value : '"' + value.Replace("\"", "\"\"") + '"';

    private static void AssertValidation(ImportOutcome outcome, string field, string message)
    {
        Assert.IsFalse(outcome.Success, "Invalid data was accepted and imported.");
        Assert.IsTrue(outcome.Errors.Any(issue =>
            issue.Contains($"{field}:", StringComparison.OrdinalIgnoreCase) &&
            issue.Contains(message, StringComparison.OrdinalIgnoreCase)),
            $"Expected a {field} validation error. Actual: {string.Join("; ", outcome.Errors)}");
    }

    private int CountPractices(string email, string? name = null) =>
        Count("SELECT COUNT(*) FROM dbo.GeneralPractitionerPractice WHERE Email = @Email OR PracticeName = @Name;",
            ("@Email", email), ("@Name", (object?)name ?? DBNull.Value));

    private int CountAccounts(string email) =>
        Count("SELECT COUNT(*) FROM dbo.AppUser WHERE Email = @Email;", ("@Email", email));

    private int CountPatientsWithBsn(string bsn) =>
        Count("SELECT COUNT(*) FROM dbo.Patient WHERE Bsn = @Bsn;", ("@Bsn", bsn));

    private int Count(string query, params (string Name, object Value)[] parameters)
    {
        using var connection = OpenWithAdministratorContext();
        using var command = new SqlCommand(query, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private SqlConnection OpenWithAdministratorContext()
    {
        var connection = OpenConnection();
        try
        {
            using var context = new SqlCommand("EXEC sys.sp_set_session_context @key=N'UserId', @value=@AdministratorId;", connection);
            context.Parameters.AddWithValue("@AdministratorId", _administratorId);
            context.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void CreateExistingPatient(string bsn)
    {
        var id = RandomSuffix();
        using var connection = OpenWithAdministratorContext();
        using var command = new SqlCommand("""
            INSERT INTO dbo.GeneralPractitionerPractice (PracticeName, Email, Street, HouseNumber, PostalCode, City)
            VALUES (@PracticeName, @PracticeEmail, N'Testlaan', 102, '1234AB', N'Breda');
            DECLARE @PracticeId int = CONVERT(int, SCOPE_IDENTITY());

            INSERT INTO dbo.AppUser (RoleId, Email, FirstName, LastName, Status)
            SELECT RoleId, @PatientEmail, N'Test', N'Bestaand', N'Invited' FROM dbo.Role WHERE Name = N'Patient';
            DECLARE @PatientUserId int = CONVERT(int, SCOPE_IDENTITY());
            INSERT INTO dbo.Patient (UserId, PracticeId, Bsn, DateOfBirth)
            VALUES (@PatientUserId, @PracticeId, @Bsn, '19900514');
            """, connection);
        command.Parameters.AddWithValue("@PracticeName", $"Bestaande testpraktijk {id}");
        command.Parameters.AddWithValue("@PracticeEmail", $"bestaande-praktijk-{id}@example.invalid");
        command.Parameters.AddWithValue("@PatientEmail", $"bestaande-patient-{id}@example.invalid");
        command.Parameters.AddWithValue("@Bsn", bsn);
        command.ExecuteNonQuery();
    }

    private static string ReadSingleInvitationToken(string directory, string recipient)
    {
        var messages = Directory.EnumerateFiles(directory, "*.eml")
            .Select(file => MimeMessage.Load(file))
            .Where(mail => mail.To.Mailboxes.Any(address => address.Address.Equals(recipient, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        Assert.AreEqual(1, messages.Length, "The expected test recipient should receive exactly one invitation.");
        var plainText = messages[0].TextBody ?? string.Empty;
        var activationUri = Regex.Matches(plainText, @"https?://[^\s<>]+")
            .Select(match => Uri.TryCreate(match.Value, UriKind.Absolute, out var address) ? address : null)
            .FirstOrDefault(address => address?.AbsolutePath == "/activeer");
        Assert.IsNotNull(activationUri, "The invitation has no activation link.");
        var fields = activationUri!.Query.TrimStart('?').Split('&')
            .Select(part => part.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
        Assert.IsTrue(fields.GetValueOrDefault("email") == recipient, "The activation link must point to its own recipient.");
        Assert.IsTrue(fields.TryGetValue("token", out var token) && !string.IsNullOrWhiteSpace(token),
            "The activation link must contain a token.");
        return token!;
    }

    private sealed record ImportFile(Dictionary<string, string> Practice, List<Dictionary<string, string>> Patients);
    private sealed record ImportOutcome(bool Success, string[] Errors);
}
