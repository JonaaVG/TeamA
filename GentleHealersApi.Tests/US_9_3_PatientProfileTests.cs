using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
public sealed class US_9_3_PatientProfileTests : StorySeleniumTestBase
{
    private const string ProfilePath = "/patient/profiel";
    private const string TestPassword = "ProfileTest!2026";
    private static readonly By SaveButton = By.CssSelector(".profile-form button[type='submit']");
    // Reserve a separate synthetic BSN range for profile fixtures so practice imports cannot consume it.
    private static readonly string FixtureBsns = JsonSerializer.Serialize(Enumerable.Range(999_992_000, 1_000)
        .Select(bsn => bsn.ToString(CultureInfo.InvariantCulture))
        .Where(PassesElfproef));

    // Checks that changes to the address, phone number and email persist after reopening the patient profile.
    [TestMethod]
    public void TC_9_3_1_01_ContactDetailsPersist()
    {
        var patient = OpenFixtureProfile();
        var email = $"profile-updated-{RandomSuffix()}@example.invalid";
        ChangeField("profile-street", "Testlaan");
        ChangeField("profile-house-number", "24");
        ChangeField("profile-postal-code", "2345CD");
        ChangeField("profile-city", "Teststad");
        ChangeField("profile-phone", "0612345678");
        ChangeField("profile-email", email);
        SaveAndReopen();

        Assert.AreEqual("Testlaan", Value("profile-street"));
        Assert.AreEqual("24", Value("profile-house-number"));
        Assert.AreEqual("2345CD", Value("profile-postal-code"));
        Assert.AreEqual("Teststad", Value("profile-city"));
        Assert.AreEqual("0612345678", Value("profile-phone"));
        Assert.AreEqual(email, Value("profile-email"));

        using var connection = OpenConnection();
        using var command = new SqlCommand("SELECT Email FROM dbo.AppUser WHERE UserId=@id;", connection);
        command.Parameters.AddWithValue("@id", patient.UserId);
        Assert.AreEqual(email, command.ExecuteScalar() as string);
    }

    // Checks that a patient can change the policy number while the existing insurer stays linked.
    [TestMethod]
    public void TC_9_3_2_01_PolicyNumberPersistsWithoutChangingInsurer()
    {
        var patient = OpenFixtureProfile();
        Assert.AreEqual(0, Browser.FindElements(By.CssSelector(".insurance-section select")).Count,
            "The patient profile should not offer an insurer selection.");
        ChangeField("profile-policy-number", "12345002");
        SaveAndReopen();

        Assert.AreEqual("12345002", Value("profile-policy-number"));
        Assert.AreEqual(patient.HealthInsurerId, ReadHealthInsurerId(patient.UserId));
    }

    // Checks that a patient without a linked insurer can still save a policy number.
    [TestMethod]
    public void TC_9_3_2_02_SavingDoesNotRequireAnInsurer()
    {
        var patient = OpenFixtureProfile(hasInsurer: false);
        ChangeField("profile-policy-number", "12345002");
        SaveAndReopen();

        Assert.AreEqual("12345002", Value("profile-policy-number"));
        Assert.IsNull(ReadHealthInsurerId(patient.UserId));
    }

    // Checks that the patient profile API accepts an update without an insurer field.
    [TestMethod]
    public async Task TC_9_3_2_03_ApiSavesWithoutInsurerField()
    {
        var patient = OpenFixtureProfile();
        var token = ((IJavaScriptExecutor)Browser).ExecuteScript("return localStorage.getItem('token');") as string;
        Assert.IsNotNull(token);

        using var client = new HttpClient { BaseAddress = new Uri(Browser.Url) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        const string apiPath = "/api/patient/profile";
        var profile = await client.GetFromJsonAsync<JsonObject>(apiPath);
        Assert.IsNotNull(profile);
        Assert.IsFalse(profile.ContainsKey("healthInsurerId"));
        var patientId = profile["patientId"]!.GetValue<int>();
        Assert.IsTrue(patientId > 0, "The medical record needs the patient's ID.");
        profile["policyNumber"] = "12345002";

        using var result = await client.PutAsJsonAsync(apiPath, profile);
        Assert.AreEqual(HttpStatusCode.OK, result.StatusCode);

        var after = await client.GetFromJsonAsync<JsonObject>(apiPath);
        Assert.AreEqual("12345002", after?["policyNumber"]?.GetValue<string>());
        Assert.AreEqual(patientId, after!["patientId"]!.GetValue<int>());
        Assert.AreEqual(patient.HealthInsurerId, ReadHealthInsurerId(patient.UserId));

        // A stale client must not clear an existing link by sending the old field.
        profile["healthInsurerId"] = null;
        using var legacy = await client.PutAsJsonAsync(apiPath, profile);
        Assert.AreEqual(HttpStatusCode.OK, legacy.StatusCode);
        Assert.AreEqual(patient.HealthInsurerId, ReadHealthInsurerId(patient.UserId));
    }

    // Checks that the BSN and date of birth are read-only and stay the same when other profile changes are saved.
    [TestMethod]
    public void TC_9_3_3_01_BsnAndBirthDateRemainReadOnly()
    {
        var patient = OpenFixtureProfile();
        var bsn = Field("profile-bsn");
        var dateOfBirth = Field("profile-date-of-birth");
        Assert.IsTrue(IsReadOnly(bsn), "The patient must not be able to edit their BSN.");
        Assert.IsTrue(IsReadOnly(dateOfBirth), "The patient must not be able to edit their date of birth.");

        ChangeField("profile-phone", "0687654321");
        SaveAndReopen();

        Assert.AreEqual("0687654321", Value("profile-phone"));
        Assert.AreEqual(patient.Bsn, Value("profile-bsn"));
        Assert.AreEqual("12-05-1990", Value("profile-date-of-birth"));
    }

    private static bool IsReadOnly(IWebElement element) =>
        !element.Enabled || element.GetDomProperty("readOnly") == "true";

    private IWebElement Field(string id) =>
        Wait.Until(browser => browser.FindElements(By.Id(id)).FirstOrDefault(element => element.Displayed))!;

    private string? Value(string id) => Field(id).GetDomProperty("value");

    private void ChangeField(string id, string value)
    {
        var field = Field(id);
        field.SendKeys(Keys.Control + "a");
        field.SendKeys(value);
        field.SendKeys(Keys.Tab);
    }

    private void SaveAndReopen()
    {
        Browser.FindElement(SaveButton).Click();
        var notice = Wait.Until(browser => browser.FindElements(By.CssSelector(".profile-form .notice"))
            .FirstOrDefault(element => element.Displayed && !string.IsNullOrWhiteSpace(element.Text)));
        Assert.IsNotNull(notice);
        Assert.IsTrue(notice.GetDomAttribute("class")!.Contains("success-message", StringComparison.Ordinal),
            $"The profile was not saved: {notice.Text}");
        Open(ProfilePath);
        _ = Field("profile-email");
    }

    private int? ReadHealthInsurerId(int userId)
    {
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@id;
            SELECT HealthInsurerId FROM dbo.Patient WHERE UserId=@id;
            """, connection);
        command.Parameters.AddWithValue("@id", userId);
        var insurerId = command.ExecuteScalar();
        Assert.IsNotNull(insurerId, "The fixture patient should exist.");
        return insurerId is DBNull ? null : (int)insurerId;
    }

    private PatientFixture OpenFixtureProfile(bool hasInsurer = true)
    {
        var suffix = RandomSuffix();
        var email = $"profile-{suffix}@example.invalid";
        var insurer = $"Testverzekeraar {suffix}";
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;

            INSERT dbo.AppUser(RoleId,Email,FirstName,LastName,Status)
            SELECT RoleId,@gpEmail,N'Test',N'Huisarts',N'Active' FROM dbo.Role WHERE Name=N'GeneralPractitioner';
            DECLARE @gpUser int=CONVERT(int,SCOPE_IDENTITY());
            INSERT dbo.AppUser(RoleId,Email,PasswordHash,FirstName,LastName,Status)
            SELECT RoleId,@email,@hash,N'Test',N'Patiënt',N'Active' FROM dbo.Role WHERE Name=N'Patient';
            DECLARE @patientUser int=CONVERT(int,SCOPE_IDENTITY());

            EXEC sys.sp_set_session_context @key=N'UserId', @value=@gpUser;
            INSERT dbo.GeneralPractitionerPractice(PracticeName,Email,Street,HouseNumber,PostalCode,City)
            VALUES (@practiceName,@gpEmail,N'Teststraat',1,'1234AB',N'Teststad');
            DECLARE @practice int=CONVERT(int,SCOPE_IDENTITY());
            INSERT dbo.GeneralPractitioner(UserId,PracticeId) VALUES (@gpUser,@practice);

            DECLARE @insurerId int;
            IF @hasInsurer=1
            BEGIN
                INSERT dbo.HealthInsurer(Name) VALUES (@insurer);
                SET @insurerId=CONVERT(int,SCOPE_IDENTITY());
            END;

            -- BSNs are unique across practices, so the fixture lookup must see all patients.
            INSERT dbo.AppUser(RoleId,Email,FirstName,LastName,Status)
            SELECT RoleId,@bsnLookupEmail,N'Test',N'BSN fixture',N'Inactive' FROM dbo.Role WHERE Name=N'SystemAdministrator';
            IF @@ROWCOUNT <> 1 THROW 51000, 'The fixture needs a system administrator role for the BSN lookup.', 1;
            DECLARE @bsnLookupUser int=CONVERT(int,SCOPE_IDENTITY());
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@bsnLookupUser;

            DECLARE @bsn char(9);
            SELECT TOP (1) @bsn=options.Bsn
            FROM OPENJSON(@bsnCandidates) WITH (Bsn char(9) '$') options
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.Patient existing WITH (UPDLOCK, HOLDLOCK) WHERE existing.Bsn=options.Bsn
            )
            ORDER BY options.Bsn DESC;
            IF @bsn IS NULL THROW 51000, 'No synthetic BSN is available.', 1;

            EXEC sys.sp_set_session_context @key=N'UserId', @value=@gpUser;
            INSERT dbo.Patient(UserId,PracticeId,Bsn,DateOfBirth,Street,HouseNumber,PostalCode,City,Phone,HealthInsurerId,PolicyNumber)
            VALUES (@patientUser,@practice,@bsn,'19900512',N'Teststraat',1,'1234AB',N'Teststad','0611122233',
                    @insurerId,'12345001');

            COMMIT TRANSACTION;
            SELECT @patientUser,@bsn,@insurerId;
            """, connection);
        command.Parameters.AddWithValue("@practiceName", $"Profieltest {suffix}");
        command.Parameters.AddWithValue("@gpEmail", $"profile-gp-{suffix}@example.invalid");
        command.Parameters.AddWithValue("@bsnLookupEmail", $"profile-bsn-lookup-{suffix}@example.invalid");
        command.Parameters.AddWithValue("@bsnCandidates", FixtureBsns);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@hash", BCrypt.Net.BCrypt.HashPassword(TestPassword));
        command.Parameters.AddWithValue("@hasInsurer", hasInsurer);
        command.Parameters.AddWithValue("@insurer", insurer);
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read(), "Could not create a synthetic patient.");
        var fixture = new PatientFixture(reader.GetInt32(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetInt32(2));

        Login(email, TestPassword);
        Open(ProfilePath);
        _ = Field("profile-email");
        return fixture;
    }

    private sealed record PatientFixture(int UserId, string Bsn, int? HealthInsurerId);
}
