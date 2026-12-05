using System.Data;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using MimeKit;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
public sealed class US_9_6_StaffAccountTests : StorySeleniumTestBase
{
    private const string AccountPath = "/beheer/accounts/aanmaken";
    private const string PatientSearchPath = "/patient/zoeken";
    private const string FirstName = "Test";
    private const string LastName = "Medewerker";

    private static readonly By EmailField = By.Id("account-email");
    private static readonly By RoleField = By.Id("account-role");
    private static readonly By SubmitButton = By.CssSelector(".account-form button[type='submit']");
    private static readonly By InsurerField = By.Id("account-insurer");

    private static readonly RoleChoice GeneralPractitioner = new("GeneralPractitioner", "Huisarts");
    private static readonly RoleChoice Specialist = new("Specialist", "Specialist");
    private static readonly RoleChoice Nurse = new("Nurse", "Verpleegkundige");
    private static readonly RoleChoice AdministrativeStaff = new("AdministrativeStaff", "Administratief medewerker");
    private static readonly RoleChoice HealthInsurer = new("HealthInsurer", "Zorgverzekeraar");

    // Check that an administrative employee can create accounts with the selected roles and entered names.
    [TestMethod]
    public void TC_9_6_1_01_CreatesAccountWithChosenRole()
    {
        OpenAsAdministrativeStaff();
        using var db = OpenConnection();
        var specialty = CreateSpecialty(db);
        var practice = CreatePractice(db);
        var insurer = CreateInsurer(db);

        foreach (var role in new[] { GeneralPractitioner, Specialist, Nurse, AdministrativeStaff, HealthInsurer })
        {
            Open(AccountPath);
            var email = TestEmail();
            FillAccount(email);
            SelectRole(role);

            if (role == GeneralPractitioner)
                SelectOption(By.Id("account-practice"), practice);
            else if (role == Specialist)
                SelectOption(By.Id("account-specialty"), specialty);
            else if (role == HealthInsurer)
                SelectOption(InsurerField, insurer.Name);

            SubmitAndConfirm(email);
            var stored = ReadAccount(db, email);
            Assert.AreEqual(role.Name, stored.Role);
            Assert.AreEqual(FirstName, stored.FirstName);
            Assert.AreEqual(LastName, stored.LastName);
        }
    }

    // Check that existing insurers are selectable and the account is linked to the chosen insurer.
    [TestMethod]
    public void TC_9_6_2_01_LinksSelectedExistingInsurer()
    {
        OpenAsAdministrativeStaff();
        using var db = OpenConnection();
        var firstInsurer = CreateInsurer(db);
        var secondInsurer = CreateInsurer(db);
        var email = TestEmail();

        Open(AccountPath);
        FillAccount(email);
        SelectRole(HealthInsurer);
        SelectOption(InsurerField, firstInsurer.Name, requiredAdditionalOption: secondInsurer.Name);
        SubmitAndConfirm(email);

        var stored = ReadAccount(db, email);
        Assert.AreEqual(HealthInsurer.Name, stored.Role);
        Assert.AreEqual<int?>(firstInsurer.Id, stored.InsurerId);
    }

    // Link two accounts to the same insurer and check that no new insurer record is created.
    [TestMethod]
    public void TC_9_6_3_01_ReusesInsurerForBothAccounts()
    {
        OpenAsAdministrativeStaff();
        using var db = OpenConnection();
        var insurer = CreateInsurer(db);
        var before = CountInsurers(db);

        foreach (var email in new[] { TestEmail(), TestEmail() })
        {
            Open(AccountPath);
            FillAccount(email);
            SelectRole(HealthInsurer);
            SelectOption(InsurerField, insurer.Name);
            SubmitAndConfirm(email);
            var stored = ReadAccount(db, email);
            Assert.AreEqual(HealthInsurer.Name, stored.Role);
            Assert.AreEqual<int?>(insurer.Id, stored.InsurerId);
        }

        Assert.AreEqual(before, CountInsurers(db), "Account creation must reuse the existing insurer.");
    }

    // Check that a missing insurer triggers a warning and prevents account creation.
    [TestMethod]
    public void TC_9_6_4_01_RejectsHealthInsurerAccountWithoutInsurer()
    {
        OpenAsAdministrativeStaff();
        using var db = OpenConnection();
        _ = CreateInsurer(db);
        var email = TestEmail();

        Open(AccountPath);
        FillAccount(email);
        SelectRole(HealthInsurer);
        _ = FindVisible(InsurerField);
        ClickSubmit();

        var warning = ReadWarning();
        StringAssert.Contains(warning.ToLowerInvariant(), "zorgverzekeraar");
        Assert.IsTrue(
            warning.Contains("verplicht", StringComparison.OrdinalIgnoreCase) ||
            warning.Contains("kies", StringComparison.OrdinalIgnoreCase) ||
            warning.Contains("selecteer", StringComparison.OrdinalIgnoreCase),
            "The warning must explain that selecting an insurer is required.");
        Assert.AreEqual(0, CountAccounts(db, email));
    }

    // Check that switching to Specialist hides the insurer field and saves the account without an insurer link.
    [TestMethod]
    public void TC_9_6_5_01_ClearsInsurerWhenSwitchingToSpecialist()
    {
        OpenAsAdministrativeStaff();
        using var db = OpenConnection();
        var insurer = CreateInsurer(db);
        var specialty = CreateSpecialty(db);
        var email = TestEmail();

        Open(AccountPath);
        FillAccount(email);
        SelectRole(HealthInsurer);
        SelectOption(InsurerField, insurer.Name);
        SelectRole(Specialist);
        Wait.Until(driver => !driver.FindElements(InsurerField).Any(element => element.Displayed));
        SelectOption(By.Id("account-specialty"), specialty);
        SubmitAndConfirm(email);

        var stored = ReadAccount(db, email);
        Assert.AreEqual(Specialist.Name, stored.Role);
        Assert.IsNull(stored.InsurerId);
    }

    // Check that an existing email triggers a warning and leaves the original account and role intact.
    [TestMethod]
    public void TC_9_6_6_01_RejectsDuplicateEmail()
    {
        OpenAsAdministrativeStaff();
        using var db = OpenConnection();
        var email = TestEmail();
        var specialty = CreateSpecialty(db);
        CreateActiveAccount(db, Nurse.Name, email, TestPassword());

        Open(AccountPath);
        FillAccount(email);
        SelectRole(Specialist);
        SelectOption(By.Id("account-specialty"), specialty);
        ClickSubmit();

        StringAssert.Contains(ReadWarning().ToLowerInvariant(), "e-mailadres is al in gebruik");
        Assert.AreEqual(1, CountAccounts(db, email));
        Assert.AreEqual(Nurse.Name, ReadAccount(db, email).Role);
    }

    // Activate an invited GP account, set its password, and verify that it can sign in and open patient search.
    [TestMethod]
    public void TC_9_6_7_01_ActivatesInvitationAndUsesAssignedRole()
    {
        OpenAsAdministrativeStaff();
        using var db = OpenConnection();
        var practice = CreatePractice(db);
        var email = TestEmail();

        Open(AccountPath);
        FillAccount(email);
        SelectRole(GeneralPractitioner);
        SelectOption(By.Id("account-practice"), practice);
        SubmitAndConfirm(email);

        var invitation = ReadActivationLink(email);
        Assert.AreEqual(new Uri(Browser.Url).GetLeftPart(UriPartial.Authority),
            invitation.GetLeftPart(UriPartial.Authority),
            "The invitation should use the local patient portal.");
        Assert.AreEqual("/activeer", invitation.AbsolutePath);

        var password = TestPassword();
        FindVisible(By.CssSelector("button[aria-label='Uitloggen']")).Click();
        Wait.Until(driver => new Uri(driver.Url).AbsolutePath == "/login");

        Open(invitation.PathAndQuery);
        FindVisible(By.Id("password")).SendKeys(password);
        FindVisible(By.Id("confirmPassword")).SendKeys(password);
        FindVisible(By.CssSelector("form button[type='submit']")).Click();
        Wait.Until(driver => driver.FindElements(By.CssSelector("[role='status']"))
            .Any(element => element.Displayed && element.Text.Contains("wachtwoord is succesvol ingesteld")));

        Login(email, password);
        Open(PatientSearchPath);
        _ = FindVisible(By.CssSelector("form input[type='text']"));
        Assert.AreEqual(PatientSearchPath, new Uri(Browser.Url).AbsolutePath);
        Assert.AreEqual(GeneralPractitioner.Name, ReadAccount(db, email).Role);
    }

    private void OpenAsAdministrativeStaff()
    {
        var email = TestEmail();
        var password = TestPassword();
        using (var db = OpenConnection())
            CreateActiveAccount(db, AdministrativeStaff.Name, email, password);

        Login(email, password);
        Open(AccountPath);
        Wait.Until(driver => new Uri(driver.Url).AbsolutePath == "/access-denied" ||
            driver.FindElements(EmailField).Any(element => element.Displayed));
        Assert.AreEqual(AccountPath, new Uri(Browser.Url).AbsolutePath,
            "An administrative employee must be allowed to open the staff account form.");
        _ = FindVisible(RoleField, requireEnabled: true);
    }

    private void FillAccount(string email)
    {
        FindVisible(By.Id("account-first-name"), requireEnabled: true).SendKeys(FirstName);
        FindVisible(By.Id("account-last-name")).SendKeys(LastName);
        FindVisible(EmailField).SendKeys(email);
    }

    private void SelectRole(RoleChoice role)
    {
        SelectOption(RoleField, role.Label, alternativeLabel: role.Name);
    }

    private void SelectOption(By selector, string label, string? requiredAdditionalOption = null,
        string? alternativeLabel = null)
    {
        var field = FindVisible(selector, requireEnabled: true);
        if (field.TagName == "select")
        {
            var nativeOptions = field.FindElements(By.TagName("option"));
            if (requiredAdditionalOption is not null)
                Assert.IsTrue(nativeOptions.Any(option => option.Text.Trim() == requiredAdditionalOption),
                    $"The list must include {requiredAdditionalOption}.");
            var option = nativeOptions.FirstOrDefault(option =>
                option.Text.Trim() == label || option.Text.Trim() == alternativeLabel);
            Assert.IsNotNull(option, $"The list must include {label}.");
            option.Click();
            return;
        }

        var listId = field.GetDomAttribute("aria-controls");
        Assert.IsFalse(string.IsNullOrWhiteSpace(listId), "The dropdown must identify its options.");
        field.Click();
        var options = FindVisible(By.Id(listId)).FindElements(By.CssSelector("[role='option']"));
        if (requiredAdditionalOption is not null)
            Assert.IsTrue(options.Any(option => option.Displayed && option.Text.Trim() == requiredAdditionalOption),
                $"The list must include {requiredAdditionalOption}.");
        var selected = options.FirstOrDefault(option => option.Displayed &&
            (option.Text.Trim() == label || option.Text.Trim() == alternativeLabel));
        Assert.IsNotNull(selected, $"The list must include {label}.");
        selected.Click();
        Wait.Until(driver => driver.FindElements(selector).Any(element =>
            element.GetDomAttribute("aria-expanded") == "false"));
    }

    private IWebElement FindVisible(By selector, bool requireEnabled = false) =>
        Wait.Until(driver => driver.FindElements(selector)
            .FirstOrDefault(element => element.Displayed && (!requireEnabled || element.Enabled)))!;

    private void ClickSubmit() => FindVisible(SubmitButton, requireEnabled: true).Click();

    private string ReadWarning() => Wait.Until(driver => driver.FindElements(By.CssSelector(".account-card [role='alert']"))
        .Where(element => element.Displayed)
        .Select(element => element.Text.Trim())
        .FirstOrDefault(text => text.Length > 0))!;

    private void SubmitAndConfirm(string email)
    {
        ClickSubmit();
        try
        {
            var feedback = Wait.Until(driver => driver
                .FindElements(By.CssSelector(".account-card [role='status'], .account-card [role='alert']"))
                .FirstOrDefault(element => element.Displayed && element.Text.Trim().Length > 0))!;
            Assert.AreEqual("status", feedback.GetDomAttribute("role"), $"Account submission returned: {feedback.Text}");
            StringAssert.Contains(feedback.Text.ToLowerInvariant(), email.ToLowerInvariant());
        }
        catch (WebDriverTimeoutException)
        {
            var invalidFields = Browser.FindElements(By.CssSelector(".account-form input:invalid"))
                .Select(element => element.GetDomAttribute("id")).ToArray();
            var detail = invalidFields.Length > 0
                ? $" Browser validation failed for: {string.Join(", ", invalidFields)}."
                : " There was no visible error message.";
            Assert.Fail($"The account submission did not show a confirmation.{detail}");
        }
    }

    private Uri ReadActivationLink(string email)
    {
        var directory = Environment.GetEnvironmentVariable("GH_STORY_MAIL_DIRECTORY");
        Assert.IsTrue(Directory.Exists(directory), "The isolated test mail capture directory must exist.");
        var link = Wait.Until(_ => Directory.EnumerateFiles(directory!, "*.eml")
            .Select(path => ReadRecipientLink(path, email)).FirstOrDefault(uri => uri is not null));
        return link!;
    }

    private static Uri? ReadRecipientLink(string path, string email)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var mail = MimeMessage.Load(file);
        if (!mail.To.Mailboxes.Any(address => address.Address.Equals(email, StringComparison.OrdinalIgnoreCase)))
            return null;

        var content = WebUtility.HtmlDecode(mail.TextBody ?? mail.HtmlBody ?? "");
        const string pattern = """https?://[^\s"<>]+/activeer\?[^\s"<>]+""";
        var match = Regex.Match(content, pattern);
        return Uri.TryCreate(match.Value, UriKind.Absolute, out var uri) ? uri : null;
    }

    private static void CreateActiveAccount(SqlConnection db, string role, string email, string password)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO dbo.AppUser (RoleId, Email, PasswordHash, FirstName, LastName, Status)
            SELECT RoleId, @email, @hash, @firstName, @lastName, 'Active'
            FROM dbo.Role WHERE Name = @role;
            """;
        command.Parameters.Add("@email", SqlDbType.NVarChar, 255).Value = email;
        command.Parameters.Add("@hash", SqlDbType.NVarChar, 255).Value = BCrypt.Net.BCrypt.HashPassword(password);
        command.Parameters.Add("@firstName", SqlDbType.NVarChar, 100).Value = FirstName;
        command.Parameters.Add("@lastName", SqlDbType.NVarChar, 100).Value = LastName;
        command.Parameters.Add("@role", SqlDbType.NVarChar, 50).Value = role;
        Assert.AreEqual(1, command.ExecuteNonQuery(), $"The test role {role} must exist.");
    }

    private static (int Id, string Name) CreateInsurer(SqlConnection db)
    {
        var name = $"Testverzekeraar {RandomSuffix()}";
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO dbo.HealthInsurer (Name) VALUES (@name);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """;
        command.Parameters.Add("@name", SqlDbType.NVarChar, 150).Value = name;
        return ((int)command.ExecuteScalar()!, name);
    }

    private static string CreateSpecialty(SqlConnection db)
    {
        var name = $"Testspecialisme {RandomSuffix()}";
        using var command = db.CreateCommand();
        command.CommandText = """
            IF COL_LENGTH('dbo.Specialty', 'LocationId') IS NULL
                INSERT INTO dbo.Specialty (Name) VALUES (@name);
            ELSE
            BEGIN
                INSERT INTO dbo.Location (Name, Street, HouseNumber, PostalCode, City)
                VALUES (@name, N'Teststraat', 1, '1234AB', N'Teststad');
                DECLARE @locationId int = CONVERT(int, SCOPE_IDENTITY());
                EXEC sys.sp_executesql
                    N'INSERT INTO dbo.Specialty (Name, LocationId) VALUES (@name, @locationId);',
                    N'@name nvarchar(100), @locationId int', @name, @locationId;
            END;
            """;
        command.Parameters.Add("@name", SqlDbType.NVarChar, 100).Value = name;
        command.ExecuteNonQuery();
        return name;
    }

    private static string CreatePractice(SqlConnection db)
    {
        var name = $"Testpraktijk {RandomSuffix()}";
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO dbo.GeneralPractitionerPractice
                (PracticeName, Email, Street, HouseNumber, PostalCode, City)
            VALUES (@name, @email, N'Teststraat', 1, '1234AB', N'Teststad');
            """;
        command.Parameters.Add("@name", SqlDbType.NVarChar, 150).Value = name;
        command.Parameters.Add("@email", SqlDbType.NVarChar, 255).Value = TestEmail();
        command.ExecuteNonQuery();
        return name;
    }

    private static int CountInsurers(SqlConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.HealthInsurer;";
        return (int)command.ExecuteScalar()!;
    }

    private static int CountAccounts(SqlConnection db, string email)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.AppUser WHERE Email = @email;";
        command.Parameters.Add("@email", SqlDbType.NVarChar, 255).Value = email;
        return (int)command.ExecuteScalar()!;
    }

    private static StaffAccount ReadAccount(SqlConnection db, string email)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT role.Name, u.FirstName, u.LastName, link.HealthInsurerId
            FROM dbo.AppUser AS u
            JOIN dbo.Role AS role ON role.RoleId = u.RoleId
            LEFT JOIN dbo.HealthInsurerUser AS link ON link.UserId = u.UserId
            WHERE u.Email = @email;
            """;
        command.Parameters.Add("@email", SqlDbType.NVarChar, 255).Value = email;
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read(), "The submitted staff account should exist in the test database.");
        return new StaffAccount(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetInt32(3));
    }

    private static string TestEmail() => $"staff-96-{RandomSuffix()}@example.invalid";

    private static string TestPassword() => $"Selenium-Test!{RandomSuffix()}";

    private sealed record RoleChoice(string Name, string Label);

    private sealed record StaffAccount(string Role, string FirstName, string LastName, int? InsurerId);
}
