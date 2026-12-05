using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Globalization;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;

namespace GentleHealersApi.Tests.Epic2.US_2_1;

[TestClass]
[TestCategory("Selenium")]
public sealed class US_2_1_ReferralOverviewSeleniumTests : TestBase
{
    private AppointmentSchedulingScenarioFactory _factory = null!;
    private PatientReferralOverviewPage _overview = null!;

    [TestInitialize]
    public void InitializeReferralScenarioFactory()
    {
        string? configuredConnection = TestConfiguration.Configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(configuredConnection))
            Assert.Inconclusive("Configureer ConnectionStrings:DefaultConnection in appsettings.Testing.json.");

        var connection = new SqlConnectionStringBuilder(configuredConnection);
        string host = connection.DataSource.Split(',')[0].Replace("tcp:", "", StringComparison.OrdinalIgnoreCase);
        if (!connection.InitialCatalog.Equals("TestGentleHealers", StringComparison.OrdinalIgnoreCase) ||
            host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
        {
            Assert.Inconclusive(
                "Deze Selenium-tests maken blijvende testrecords aan. Gebruik de lokale database TestGentleHealers.");
        }

        _factory = new AppointmentSchedulingScenarioFactory(connection.ConnectionString);
        _overview = new PatientReferralOverviewPage(_driver);
    }

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    [TestCategory("TC-2.1.1-01-Een-actieve-doorverwijzing")]
    public void PatientZietEenActieveDoorverwijzingInHetOverzicht()
    {
        var scenario = _factory.Create(specialistCount: 0);
        OpenOverview(scenario.PatientAccount);

        Assert.AreEqual("Doorverwijzingen", _overview.WaitForTitle());
        var row = _overview.WaitForRows().Single();
        Assert.AreEqual(scenario.SpecialtyName, row.Department);
        Assert.AreEqual($"Appointment test treatment {scenario.CareCode}", row.Treatment);
        Assert.AreEqual($"{scenario.Practitioner.FirstName} {scenario.Practitioner.LastName}", row.ReferredBy);
        AssertDateIsShown(row.CreatedAt, "afgiftedatum");
        AssertDateIsShown(row.ExpiresAt, "vervaldatum");
    }

    [TestMethod]
    [TestCategory("AC-2.1.2")]
    [TestCategory("TC-2.1.2-01-Standaard-geldigheidsdatum")]
    public void OpenstaandeBehandelingVerlooptVeertienDagenNaDeVerzenddatum()
    {
        var scenario = _factory.Create(specialistCount: 0);
        OpenOverview(scenario.PatientAccount);

        var row = _overview.WaitForRows().Single();
        DateOnly sentDate = ParseDisplayedDate(row.CreatedAt);
        DateOnly expectedExpiry = sentDate.AddDays(14);

        Assert.AreEqual(expectedExpiry, ParseDisplayedDate(row.ExpiresAt),
            "De getoonde geldigheidsdatum hoort veertien kalenderdagen na de verzenddatum te vallen.");
    }

    [TestMethod]
    [TestCategory("AC-2.1.2")]
    [TestCategory("TC-2.1.2-02-Geldigheidsdatum-per-behandeling")]
    public void IedereBehandelingVanEenDoorverwijzingToontDeEigenGeldigheidsdatum()
    {
        var scenario = _factory.Create(specialistCount: 0);
        const string secondTreatment = "Controleconsult 2.1.2";
        _factory.AddOpenTreatmentToSameReferral(scenario, secondTreatment);
        OpenOverview(scenario.PatientAccount);

        var rows = _overview.WaitForRows(minimumCount: 2);
        Assert.AreEqual(2, rows.Count);
        Assert.IsTrue(rows.Any(row => row.Treatment == $"Appointment test treatment {scenario.CareCode}"));
        Assert.IsTrue(rows.Any(row => row.Treatment == secondTreatment));

        foreach (var row in rows)
        {
            Assert.AreEqual(ParseDisplayedDate(row.CreatedAt).AddDays(14), ParseDisplayedDate(row.ExpiresAt),
                $"De geldigheidsdatum klopt niet voor behandeling '{row.Treatment}'.");
        }
    }

    [TestMethod]
    [TestCategory("AC-2.1.2")]
    [TestCategory("TC-2.1.2-03-Oorspronkelijke-verzenddatum")]
    public void GeldigheidsdatumBlijftNaVerversenGebaseerdOpDeOorspronkelijkeVerzenddatum()
    {
        var scenario = _factory.Create(specialistCount: 0);
        DateTime sentAt = DateTime.Today.AddDays(-7);
        _factory.SetReferralCreatedAt(scenario, sentAt);
        OpenOverview(scenario.PatientAccount);

        var firstView = _overview.WaitForRows().Single();
        DateOnly expectedExpiry = DateOnly.FromDateTime(sentAt.AddDays(14));
        Assert.AreEqual(expectedExpiry, ParseDisplayedDate(firstView.ExpiresAt));

        _driver.Navigate().Refresh();
        var refreshedView = _overview.WaitForRows().Single();
        Assert.AreEqual(firstView.ExpiresAt, refreshedView.ExpiresAt,
            "Verversen mag de vervaldatum niet opnieuw vanaf vandaag berekenen.");
        Assert.AreEqual(expectedExpiry, ParseDisplayedDate(refreshedView.ExpiresAt));
    }

    [TestMethod]
    [TestCategory("AC-2.1.3")]
    [TestCategory("TC-2.1.3-01-Verlopen-behandeling-en-melding")]
    public void VerlopenBehandelingVerdwijntEnPatientKrijgtMeldingVoorNieuweVerwijzing()
    {
        var scenario = _factory.Create(specialistCount: 0);
        _factory.SetReferralCreatedAt(scenario, DateTime.Today.AddDays(-15));
        OpenOverview(scenario.PatientAccount);

        string message = _overview.WaitForEmptyMessage();
        Assert.IsEmpty(_overview.ReadRows(), "Een behandeling die langer dan veertien dagen openstaat mag niet meer in de lijst staan.");
        Assert.AreEqual("Er zijn geen openstaande doorverwijzingen.", message,
            "De verlopen behandeling hoort uit het actieve overzicht te verdwijnen en de lege melding te verschijnen.");
    }

    [TestMethod]
    [TestCategory("AC-2.1.3")]
    [TestCategory("TC-2.1.3-02-Actief-op-de-veertiende-dag")]
    public void BehandelingBlijftActiefOpDeVeertiendeKalenderdag()
    {
        var scenario = _factory.Create(specialistCount: 0);
        // Keep the computed expiry near the end of today so it remains active for the
        // whole fourteenth calendar day, matching the date-based acceptance criterion.
        DateTime createdAt = DateTime.Today.AddDays(-14).AddHours(23).AddMinutes(59);
        _factory.SetReferralCreatedAt(scenario, createdAt);
        OpenOverview(scenario.PatientAccount);

        var row = _overview.WaitForRows().Single();
        Assert.AreEqual($"Appointment test treatment {scenario.CareCode}", row.Treatment);
        Assert.AreEqual(DateOnly.FromDateTime(DateTime.Today), ParseDisplayedDate(row.ExpiresAt));
        Assert.IsFalse(_driver.FindElements(By.CssSelector("#main-content [role='status']"))
            .Any(element => element.Displayed && element.Text.Contains("nieuwe doorverwijzing", StringComparison.OrdinalIgnoreCase)),
            "De melding voor een nieuwe verwijzing mag nog niet verschijnen zolang de behandeling actief is.");
    }

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    [TestCategory("TC-2.1.1-02-Meerdere-actieve-doorverwijzingen")]
    public void PatientZietMeerdereActieveDoorverwijzingenZonderVerwisselingVanBehandelingen()
    {
        var scenario = _factory.Create(specialistCount: 0);
        const string secondTreatment = "Extra testbehandeling voor overzicht";
        _factory.AddOpenReferralTreatment(scenario, secondTreatment);
        OpenOverview(scenario.PatientAccount);

        var rows = _overview.WaitForRows(minimumCount: 2);
        Assert.AreEqual(2, rows.Count);
        Assert.IsTrue(rows.Any(row => row.Treatment == $"Appointment test treatment {scenario.CareCode}"));
        Assert.IsTrue(rows.Any(row => row.Treatment == secondTreatment));
        Assert.IsTrue(rows.All(row => row.Department == scenario.SpecialtyName));
        Assert.IsTrue(rows.All(row => row.ReferredBy ==
            $"{scenario.Practitioner.FirstName} {scenario.Practitioner.LastName}"));
    }

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    [TestCategory("TC-2.1.1-03-Gegevens-per-doorverwijzing")]
    public void PatientZietSpecialismeVerwijzerEnDatumVanAfgifte()
    {
        var scenario = _factory.Create(specialistCount: 0);
        OpenOverview(scenario.PatientAccount);

        var row = _overview.WaitForRows().Single();
        Assert.AreEqual(scenario.SpecialtyName, row.Department);
        Assert.AreEqual($"{scenario.Practitioner.FirstName} {scenario.Practitioner.LastName}", row.ReferredBy);
        AssertDateIsShown(row.CreatedAt, "afgiftedatum");
    }

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    [TestCategory("TC-2.1.1-04-Geen-actieve-doorverwijzingen")]
    public void PatientZonderActieveDoorverwijzingenKrijgtEenLegeToestandMetVervolgadvies()
    {
        var scenario = _factory.Create(specialistCount: 0);
        var patientWithoutReferrals = _factory.CreatePatientWithoutReferral(scenario);
        OpenOverview(patientWithoutReferrals);

        string message = _overview.WaitForEmptyMessage();
        Assert.AreEqual("Er zijn geen openstaande doorverwijzingen.", message);
        Assert.IsEmpty(_overview.ReadRows());
    }

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    [TestCategory("TC-2.1.1-05-Foutmelding-en-herstel")]
    public void FoutBijOphalenWordtOnderscheidenVanLegeLijstEnHersteltNaHerladen()
    {
        var scenario = _factory.Create(specialistCount: 0);
        OpenOverview(scenario.PatientAccount);

        var chrome = (ChromeDriver)_driver;
        chrome.ExecuteCdpCommand("Network.enable", new Dictionary<string, object?>());
        chrome.ExecuteCdpCommand("Network.setBlockedURLs", new Dictionary<string, object?>
        {
            // Match the exact same-origin /api route format used by the other Selenium suites.
            ["urls"] = new[] { "*/api/referral/patient/referrals*" }
        });
        _driver.Navigate().Refresh();

        Assert.AreEqual(
            "Doorverwijzingen konden niet worden opgehaald.",
            _overview.WaitForErrorOrLoadedState());
        Assert.IsEmpty(_overview.ReadRows());
        Assert.IsEmpty(_driver.FindElements(By.CssSelector("#main-content table tbody [role='status']"))
            .Where(element => element.Displayed && element.Text.Contains("geen openstaande", StringComparison.OrdinalIgnoreCase)));

        chrome.ExecuteCdpCommand("Network.setBlockedURLs", new Dictionary<string, object?>
        {
            ["urls"] = Array.Empty<string>()
        });
        _driver.Navigate().Refresh();
        Assert.AreEqual(1, _overview.WaitForRows().Count);
    }

    private void OpenOverview(TestUserAccount patient)
    {
        _driver.Navigate().GoToUrl(BaseUrl);
        ((IJavaScriptExecutor)_driver).ExecuteScript(
            "window.localStorage.removeItem('token'); window.localStorage.removeItem('userRole');");
        _driver.Navigate().GoToUrl($"{BaseUrl}/login");
        var login = new LoginPage(_driver);
        login.Login(patient.Email, patient.Password);
        Assert.IsFalse(login.HasErrorMessage(), login.GetErrorMessage());
        _driver.Navigate().GoToUrl($"{BaseUrl}/patient/doorverwijzingen");
        Assert.AreEqual("Doorverwijzingen", _overview.WaitForTitle());
    }

    private static void AssertDateIsShown(string value, string label)
    {
        Assert.IsTrue(DateOnly.TryParseExact(
                value,
                "dd-MM-yyyy",
                CultureInfo.GetCultureInfo("nl-NL"),
                DateTimeStyles.None,
                out _),
            $"De {label} hoort als datum zichtbaar te zijn, maar was '{value}'.");
    }

    private static DateOnly ParseDisplayedDate(string value) =>
        DateOnly.ParseExact(value, "dd-MM-yyyy", CultureInfo.GetCultureInfo("nl-NL"));
}
