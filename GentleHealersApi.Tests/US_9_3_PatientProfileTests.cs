using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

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

    // Checks that the selected health insurer and updated policy number are saved and shown after reopening the profile.
    [TestMethod]
    public void TC_9_3_2_01_InsurerAndPolicyPersist()
    {
        var patient = OpenFixtureProfile();
        ChangeField("profile-policy-number", "12345002");
        SaveAndReopen();
        Assert.AreEqual("12345002", Value("profile-policy-number"), "The policy number should persist.");

        var insurerSelector = By.CssSelector("section[aria-labelledby='insurance-heading'] select");
        var insurer = Browser.FindElements(insurerSelector).FirstOrDefault(element => element.Displayed && element.Enabled);
        Assert.IsNotNull(insurer, "The policy number can be changed, but the profile has no editable health-insurer selector.");
        var option = insurer.FindElements(By.TagName("option")).FirstOrDefault(item => item.Text == patient.NewInsurerName);
        Assert.IsNotNull(option, "The available health insurers should be selectable.");
        option.Click();
        SaveAndReopen();

        Assert.AreEqual(patient.NewInsurerName, Browser.FindElement(insurerSelector).FindElements(By.TagName("option")).Single(item => item.Selected).Text);
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@id;
            SELECT HealthInsurerId FROM dbo.Patient WHERE UserId=@id;
            """, connection);
        command.Parameters.AddWithValue("@id", patient.UserId);
        Assert.AreEqual(patient.NewInsurerId, Convert.ToInt32(command.ExecuteScalar()));
    }

    // Checks that a patient without a health insurer must select one before saving a policy number.
    [TestMethod]
    public void TC_9_3_2_02_SavingRequiresAnInsurer()
    {
        var patient = OpenFixtureProfile(hasInsurer: false);
        ChangeField("profile-policy-number", "12345002");
        Browser.FindElement(SaveButton).Click();

        var insurer = Field("profile-health-insurer");
        Assert.AreEqual(true, ((IJavaScriptExecutor)Browser)
            .ExecuteScript("return arguments[0].validity.valueMissing;", insurer));

        Open(ProfilePath);
        Assert.AreEqual("12345001", Value("profile-policy-number"));

        Field("profile-health-insurer").FindElements(By.TagName("option"))
            .Single(option => option.Text == patient.NewInsurerName).Click();
        ChangeField("profile-policy-number", "12345002");
        SaveAndReopen();

        Assert.AreEqual("12345002", Value("profile-policy-number"));
        Assert.AreEqual(patient.NewInsurerName, Field("profile-health-insurer").FindElements(By.TagName("option"))
            .Single(option => option.Selected).Text);
    }

    // Checks that a direct request without a health insurer is rejected before profile data is changed.
    [TestMethod]
    public async Task TC_9_3_2_03_ApiRejectsMissingInsurer()
    {
        OpenFixtureProfile(hasInsurer: false);
        var token = ((IJavaScriptExecutor)Browser).ExecuteScript("return localStorage.getItem('token');") as string;
        Assert.IsNotNull(token);

        using var client = new HttpClient { BaseAddress = new Uri(Browser.Url) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        const string apiPath = "/api/patient/profile";
        var profile = await client.GetFromJsonAsync<JsonObject>(apiPath);
        Assert.IsNotNull(profile);
        profile.Remove("healthInsurerId");
        profile["policyNumber"] = "12345002";

        using var result = await client.PutAsJsonAsync(apiPath, profile);
        Assert.AreEqual(HttpStatusCode.BadRequest, result.StatusCode);
        var problem = await result.Content.ReadFromJsonAsync<JsonObject>();
        Assert.AreEqual("Kies een zorgverzekeraar uit de lijst.",
            problem?["errors"]?["HealthInsurerId"]?[0]?.GetValue<string>());

        var after = await client.GetFromJsonAsync<JsonObject>(apiPath);
        Assert.AreEqual("12345001", after?["policyNumber"]?.GetValue<string>());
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

    private PatientFixture OpenFixtureProfile(bool hasInsurer = true)
    {
        var suffix = RandomSuffix();
        var email = $"profile-{suffix}@example.invalid";
        var firstInsurer = $"Testverzekeraar A {suffix}";
        var newInsurer = $"Testverzekeraar B {suffix}";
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

            INSERT dbo.HealthInsurer(Name) VALUES (@firstInsurer);
            DECLARE @firstInsurerId int=CONVERT(int,SCOPE_IDENTITY());
            INSERT dbo.HealthInsurer(Name) VALUES (@newInsurer);
            DECLARE @newInsurerId int=CONVERT(int,SCOPE_IDENTITY());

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
                    CASE WHEN @hasInsurer=1 THEN @firstInsurerId END,'12345001');

            COMMIT TRANSACTION;
            SELECT @patientUser,@bsn,@newInsurerId;
            """, connection);
        command.Parameters.AddWithValue("@practiceName", $"Profieltest {suffix}");
        command.Parameters.AddWithValue("@gpEmail", $"profile-gp-{suffix}@example.invalid");
        command.Parameters.AddWithValue("@bsnLookupEmail", $"profile-bsn-lookup-{suffix}@example.invalid");
        command.Parameters.AddWithValue("@bsnCandidates", FixtureBsns);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@hash", BCrypt.Net.BCrypt.HashPassword(TestPassword));
        command.Parameters.AddWithValue("@hasInsurer", hasInsurer);
        command.Parameters.AddWithValue("@firstInsurer", firstInsurer);
        command.Parameters.AddWithValue("@newInsurer", newInsurer);
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read(), "Could not create a synthetic patient.");
        var fixture = new PatientFixture(reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), newInsurer);

        Login(email, TestPassword);
        Open(ProfilePath);
        _ = Field("profile-email");
        return fixture;
    }

    private sealed record PatientFixture(int UserId, string Bsn, int NewInsurerId, string NewInsurerName);
}
