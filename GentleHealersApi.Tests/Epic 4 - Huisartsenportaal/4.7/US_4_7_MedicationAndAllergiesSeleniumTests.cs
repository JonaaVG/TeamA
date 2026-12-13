using System.Data;
using System.Globalization;
using System.Text.Json;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Infrastructure;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
public sealed class US_4_7_MedicationAndAllergiesSeleniumTests : StorySeleniumTestBase
{
    private const string MedicationHeading = "Medicijnen";
    private const string AllergiesHeading = "Allergieën";
    private const string TestMedication = "Testmedicatie A";
    private const string TestAllergy = "Testallergie A";
    private static readonly By DossierSectionHeading = By.CssSelector("#medication-heading, #allergy-heading");

    private static readonly string FixtureBsns = JsonSerializer.Serialize(Enumerable.Range(999_984_000, 1_000)
        .Select(number => number.ToString(CultureInfo.InvariantCulture))
        .Where(PassesElfproef));

    // Controleert of een huisarts medicatie kan opslaan en of de patiënt en de specialist die terugzien.
    [TestMethod]
    [TestCategory("TC-4.7.1-01")]
    public void TC_4_7_1_01_MedicatieVastleggenEnInzien()
    {
        var scenario = CreateScenario();
        OpenCareProviderRecord(scenario.Practitioner, scenario.Patient);
        OpenAddForm(MedicationHeading);
        FillField("medication-name", TestMedication);
        FillField("medication-dosage", "Testdosering");
        FillField("medication-frequency", "Testfrequentie");
        SaveRegistration();
        AssertVisibleRegistration(MedicationHeading, TestMedication);

        AssertRegistrationForReaders(scenario, MedicationHeading, TestMedication);
    }

    // Controleert of een huisarts een allergie kan opslaan en of de patiënt en de specialist die terugzien.
    [TestMethod]
    [TestCategory("TC-4.7.1-02")]
    public void TC_4_7_1_02_AllergieVastleggenEnInzien()
    {
        var scenario = CreateScenario();
        OpenCareProviderRecord(scenario.Practitioner, scenario.Patient);
        OpenAddForm(AllergiesHeading);
        FillField("allergy-substance", TestAllergy);
        Wait.Until(driver => driver.FindElement(By.CssSelector("#allergy-severity option[value='Mild']"))).Click();
        SaveRegistration();
        AssertVisibleRegistration(AllergiesHeading, TestAllergy);

        AssertRegistrationForReaders(scenario, AllergiesHeading, TestAllergy);
    }

    // Controleert of de patiënt de rubrieken kan inzien zonder een nieuwe registratie te kunnen toevoegen.
    [TestMethod]
    [TestCategory("TC-4.7.2-01")]
    public void TC_4_7_2_01_PatientKanGeenRegistratieToevoegen()
    {
        var scenario = CreateScenario(seedRegistrations: true);
        var original = ReadRegistrations(scenario);

        OpenOwnRecord(scenario.PatientAccount);
        AssertVisiblePatientRegistrations();
        foreach (var heading in new[] { MedicationHeading, AllergiesHeading })
        {
            Assert.IsFalse(FindSection(heading).FindElements(By.CssSelector("button, a, [role='button']"))
                .Any(element => element.Displayed && HasActionLabel(element, "toevoegen", "nieuw", "voeg")),
                $"De patiënt kan een registratie toevoegen in {heading}.");
        }

        OpenOwnRecord(scenario.PatientAccount);
        AssertVisiblePatientRegistrations();
        Assert.AreEqual(original, ReadRegistrations(scenario));
    }

    // Controleert of de patiënt bestaande registraties kan lezen, terwijl de opgeslagen waarden gelijk blijven.
    [TestMethod]
    [TestCategory("TC-4.7.2-02")]
    public void TC_4_7_2_02_PatientKanBestaandeRegistratiesNietWijzigen()
    {
        var scenario = CreateScenario(seedRegistrations: true);
        var original = ReadRegistrations(scenario);

        OpenOwnRecord(scenario.PatientAccount);
        AssertVisiblePatientRegistrations();
        foreach (var heading in new[] { MedicationHeading, AllergiesHeading })
        {
            var section = FindSection(heading);
            Assert.IsFalse(section.FindElements(By.CssSelector("button, a, [role='button']"))
                .Any(element => element.Displayed && HasActionLabel(element, "wijzig", "bewerk")),
                $"De patiënt ziet een wijzigoptie in {heading}.");
            Assert.IsFalse(section.FindElements(By.CssSelector("input:not([type='hidden']), textarea, select, [contenteditable='true']"))
                .Any(element => element.Displayed && element.Enabled
                    && (element.GetDomProperty("value") is TestMedication or TestAllergy
                        || element.Text is TestMedication or TestAllergy)
                    && element.GetDomProperty("readOnly") != "true"),
                $"De patiënt kan een bestaande registratie bewerken in {heading}.");
        }

        OpenOwnRecord(scenario.PatientAccount);
        AssertVisiblePatientRegistrations();
        Assert.AreEqual(original, ReadRegistrations(scenario));
    }

    private void AssertRegistrationForReaders(DossierScenario scenario, string heading, string registration)
    {
        OpenCareProviderRecord(scenario.Practitioner, scenario.Patient);
        AssertVisibleRegistration(heading, registration);
        TestContext.WriteLine($"De huisarts ziet de registratie bij {heading} na opnieuw openen.");

        OpenOwnRecord(scenario.PatientAccount);
        AssertVisibleRegistration(heading, registration);
        TestContext.WriteLine($"De patiënt ziet dezelfde registratie bij {heading}.");

        OpenCareProviderRecord(scenario.Specialist, scenario.Patient);
        AssertVisibleRegistration(heading, registration);
        TestContext.WriteLine($"De specialist met leestoegang ziet dezelfde registratie bij {heading}.");
    }

    private void AssertVisiblePatientRegistrations()
    {
        AssertVisibleRegistration(MedicationHeading, TestMedication);
        AssertVisibleRegistration(AllergiesHeading, TestAllergy);
    }

    private void OpenCareProviderRecord(TestUserAccount account, CreatedTestPatient patient)
    {
        Login(account.Email, account.Password);
        Open("/patient/zoeken");
        var search = new PatientSearchPage(Browser);
        search.SearchFor(patient.Bsn);
        search.WaitForPatientByBsn(patient.Bsn);

        // #24 en #25 gebruiken verschillende linkteksten en dossierroutes voor dezelfde patiënt.
        var link = By.CssSelector($"li a[href='/patienten/{patient.PatientId}/dossier'], " +
                                  $"li a[href='/patienten/{patient.PatientId}/dossierdummy']");
        Wait.Message = $"De dossierlink ontbreekt voor de rol {account.RoleName}.";
        Wait.Until(d => d.FindElements(link).FirstOrDefault(e => e.Displayed && e.Enabled))!.Click();
        Wait.Until(d => d.Url.Contains("/access-denied") || d.FindElements(DossierSectionHeading).Any(e => e.Displayed));
        Assert.IsFalse(Browser.Url.Contains("/access-denied"),
            $"Het dossier weigert {account.RoleName} ondanks de vastgelegde leestoegang.");
    }

    private void OpenOwnRecord(TestUserAccount patientAccount)
    {
        Login(patientAccount.Email, patientAccount.Password);
        var menu = Wait.Until(browser => browser.FindElements(By.CssSelector("button[aria-controls='navigation-drawer']"))
            .FirstOrDefault(element => element.Displayed));
        Assert.IsNotNull(menu, "Het patiëntenmenu moet zichtbaar zijn na inloggen.");
        menu.Click();

        Wait.Message = "Het patiëntenmenu moet een link naar het eigen medisch dossier tonen.";
        const string ownRecordPath = "/patient/medisch-dossier";
        var dossierLink = By.CssSelector($"#navigation-drawer a[href='{ownRecordPath}']");
        Wait.Until(d => d.FindElements(dossierLink).FirstOrDefault(e => e.Displayed && e.Enabled))!.Click();
        Wait.Message = "De patiënt komt niet bij het eigen medisch dossier.";
        Wait.Until(d => new Uri(d.Url).AbsolutePath == ownRecordPath);
    }

    private static IWebElement? VisibleSection(IWebDriver browser, string heading) =>
        browser.FindElements(DossierSectionHeading)
            .Where(element => element.Displayed && element.Text.Trim() == heading)
            .SelectMany(element => element.FindElements(By.XPath("./ancestor::*[self::section or @role='region'][1]")))
            .FirstOrDefault(element => element.Displayed);

    private IWebElement FindSection(string heading)
    {
        Wait.Message = $"De rubriek {heading} is niet zichtbaar in het medisch dossier.";
        return Wait.Until(browser => VisibleSection(browser, heading))!;
    }

    private void AssertVisibleRegistration(string heading, string registration)
    {
        Wait.Message = $"De registratie {registration} ontbreekt in {heading}.";
        Wait.Until(browser =>
        {
            // Vue kan de rubriek tijdens het laden of na het opslaan vervangen.
            var section = VisibleSection(browser, heading);
            if (section is null) return false;
            Assert.IsFalse(section.FindElements(By.CssSelector("[role='alert']")).Any(e => e.Displayed),
                $"De rubriek {heading} meldt een fout bij het ophalen van de registratie.");
            return section.Text.Contains(registration, StringComparison.Ordinal);
        });
    }

    private void OpenAddForm(string heading)
    {
        var section = FindSection(heading);
        var add = section.FindElements(By.CssSelector("button, a, [role='button']"))
            .FirstOrDefault(element => element.Displayed && element.Enabled
                && HasActionLabel(element, "toevoegen", "nieuw", "voeg"));
        Assert.IsNotNull(add, $"De huisarts moet een registratie kunnen toevoegen in {heading}.");
        add.Click();
    }

    private void FillField(string id, string value)
    {
        Wait.Message = $"Het invoerveld {id} ontbreekt in het dossierformulier.";
        var input = Wait.Until(browser => browser.FindElements(By.Id(id))
            .FirstOrDefault(element => element.Displayed && element.Enabled));
        input!.SendKeys(value);
    }

    private void SaveRegistration()
    {
        Wait.Message = "De huisarts moet de registratie kunnen opslaan.";
        var save = Wait.Until(browser => browser.FindElements(By.CssSelector("#main-content form button[type='submit']"))
            .FirstOrDefault(element => element.Displayed && element.Enabled));
        save!.Click();
    }

    private static bool HasActionLabel(IWebElement element, params string[] expectedWords)
    {
        var label = element.GetDomAttribute("aria-label") ?? element.Text;
        return expectedWords.Any(word => label.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private DossierScenario CreateScenario(bool seedRegistrations = false)
    {
        using var connection = OpenConnection();
        var connectionString = Environment.GetEnvironmentVariable("GH_STORY_SQL")!;
        var roles = new RoleSeeder(connectionString);
        roles.EnsureAllRolesExist();

        var userFactory = new TestUserFactory(connectionString);
        var practitioner = userFactory.CreateGeneralPractitioner();
        var patientAccount = userFactory.CreateUser(RoleType.Patient, "dossier47_patient");
        var specialist = userFactory.CreateUser(RoleType.Specialist, "dossier47_specialist");
        var fixtureLookup = userFactory.CreateUser(RoleType.SystemAdministrator, "dossier47_fixture", status: "Inactive");
        var practice = new TestPracticeFactory(connectionString).CreatePractice();

        using var prepare = new SqlCommand("""
            INSERT dbo.GeneralPractitioner (UserId, PracticeId) VALUES (@PractitionerId, @PracticeId);
            INSERT dbo.Specialist (UserId) VALUES (@SpecialistId);
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@FixtureLookupId;
            SELECT TOP (1) candidates.Bsn
            FROM OPENJSON(@Bsns) WITH (Bsn char(9) '$') candidates
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Patient p WHERE p.Bsn = candidates.Bsn)
            ORDER BY candidates.Bsn;
            """, connection);
        prepare.Parameters.Add("@PractitionerId", SqlDbType.Int).Value = practitioner.UserId;
        prepare.Parameters.Add("@PracticeId", SqlDbType.Int).Value = practice.PracticeId;
        prepare.Parameters.Add("@SpecialistId", SqlDbType.Int).Value = specialist.UserId;
        prepare.Parameters.Add("@FixtureLookupId", SqlDbType.Int).Value = fixtureLookup.UserId;
        prepare.Parameters.Add("@Bsns", SqlDbType.NVarChar, -1).Value = FixtureBsns;
        var bsn = prepare.ExecuteScalar() as string;
        Assert.IsNotNull(bsn, "Geen vrij fictief BSN voor de medicatie- en allergietests.");

        var patient = new TestPatientFactory(connectionString)
            .CreateAsync(patientAccount.UserId, practice.PracticeId, practitioner.UserId, bsn: bsn)
            .GetAwaiter().GetResult();

        using var seed = new SqlCommand("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@PatientUserId;
            INSERT dbo.RecordAccess (PatientId, UserId, GrantedVia)
            VALUES (@PatientId, @SpecialistId, N'Patient');

            IF @SeedRegistrations = 1
            BEGIN
                EXEC sys.sp_set_session_context @key=N'UserId', @value=@PractitionerId;
                INSERT dbo.PatientMedication (PatientId, MedicationName, Dosage, Frequency, CreatedByUserId)
                VALUES (@PatientId, @Medication, N'Testdosering', N'Testfrequentie', @PractitionerId);
                INSERT dbo.PatientAllergy (PatientId, Substance, Severity, CreatedByUserId)
                VALUES (@PatientId, @Allergy, N'Mild', @PractitionerId);
            END;
            COMMIT TRANSACTION;
            """, connection);
        seed.Parameters.Add("@PatientId", SqlDbType.Int).Value = patient.PatientId;
        seed.Parameters.Add("@PatientUserId", SqlDbType.Int).Value = patientAccount.UserId;
        seed.Parameters.Add("@SpecialistId", SqlDbType.Int).Value = specialist.UserId;
        seed.Parameters.Add("@PractitionerId", SqlDbType.Int).Value = practitioner.UserId;
        seed.Parameters.Add("@SeedRegistrations", SqlDbType.Bit).Value = seedRegistrations;
        seed.Parameters.Add("@Medication", SqlDbType.NVarChar, 150).Value = TestMedication;
        seed.Parameters.Add("@Allergy", SqlDbType.NVarChar, 150).Value = TestAllergy;
        seed.ExecuteNonQuery();

        return new DossierScenario(practitioner, patientAccount, specialist, patient);
    }

    private (string Medications, string Allergies) ReadRegistrations(DossierScenario scenario)
    {
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@PractitionerId;
            SELECT
                COALESCE((
                    SELECT MedicationId, MedicationName, Dosage, Frequency, IsActive,
                           PrescribedAt, StoppedAt, CreatedByUserId, StoppedByUserId
                    FROM dbo.PatientMedication WHERE PatientId = @PatientId
                    ORDER BY MedicationId FOR JSON PATH, INCLUDE_NULL_VALUES
                ), N'[]'),
                COALESCE((
                    SELECT a.*
                    FROM dbo.PatientAllergy AS a WHERE PatientId = @PatientId
                    ORDER BY AllergyId FOR JSON PATH, INCLUDE_NULL_VALUES
                ), N'[]');
            """, connection);
        command.Parameters.Add("@PractitionerId", SqlDbType.Int).Value = scenario.Practitioner.UserId;
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = scenario.Patient.PatientId;
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read(), "De testregistraties konden niet worden gelezen.");
        return (reader.GetString(0), reader.GetString(1));
    }

    private sealed record DossierScenario(
        TestUserAccount Practitioner,
        TestUserAccount PatientAccount,
        TestUserAccount Specialist,
        CreatedTestPatient Patient);
}
