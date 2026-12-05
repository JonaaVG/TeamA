using System.Globalization;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;

namespace GentleHealersApi.Tests.Epic2.US_2_6;

[TestClass]
[TestCategory("Selenium")]
public sealed class US_2_6_PatientAppointmentsSeleniumTests : TestBase
{
    private static string ConnectionString => TestConfiguration.Configuration
        .GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection ontbreekt in Testing-configuratie.");

    [TestMethod]
    [TestCategory("AC-2.6.1")]
    [TestCategory("TC-2.6.1-01")]
    public void PatientKanToekomstigeEnHistorischeAfspraakdetailsBekijken()
    {
        var scenario = CreatePatient("Mila", "de Vries");
        var appointments = CreateDataFactory().CreateAppointments(scenario,
        [
            new AppointmentOverviewSeed(DateTime.Today.AddDays(10).AddHours(10), "Not completed"),
            new AppointmentOverviewSeed(DateTime.Today.AddDays(-7).AddHours(14).AddMinutes(15), "Completed")
        ]);

        SignIn(scenario.PatientUser!);
        var page = OpenAppointments();

        var upcoming = page.WaitForCards(1).Single();
        AssertAppointmentFields(appointments[0], upcoming);

        page.SelectTab("Verleden");
        var historical = page.WaitForCards(1).Single();
        AssertAppointmentFields(appointments[1], historical);
        var upcomingDate = appointments[0].StartTime.ToString("dddd d MMMM yyyy", CultureInfo.GetCultureInfo("nl-NL"));
        Assert.IsFalse(historical.Contains(upcomingDate, StringComparison.OrdinalIgnoreCase),
            "De toekomstige afspraak hoort niet in het historische overzicht te staan.");
    }

    [TestMethod]
    [TestCategory("AC-2.6.1")]
    [TestCategory("TC-2.6.1-02")]
    public void PatientKanMeerdereToekomstigeEnHistorischeAfsprakenBekijken()
    {
        var scenario = CreatePatient("Mila", "de Vries");
        var seeds = new List<AppointmentOverviewSeed>
        {
            new(DateTime.Today.AddDays(7).AddHours(9), "Not completed"),
            new(DateTime.Today.AddDays(8).AddHours(10), "Not completed"),
            new(DateTime.Today.AddDays(9).AddHours(11), "Not completed"),
            new(DateTime.Today.AddDays(-10).AddHours(14).AddMinutes(15), "Completed"),
            new(DateTime.Today.AddDays(-11).AddHours(15).AddMinutes(30), "Completed")
        };
        var appointments = CreateDataFactory().CreateAppointments(scenario, seeds, specialistCount: 2);

        SignIn(scenario.PatientUser!);
        var page = OpenAppointments();
        AssertAllAppointmentsShown(appointments.Where(a => a.StartTime >= DateTime.Now), page.WaitForCards(3));

        page.SelectTab("Verleden");
        AssertAllAppointmentsShown(appointments.Where(a => a.StartTime < DateTime.Now), page.WaitForCards(2));
    }

    [TestMethod]
    [TestCategory("AC-2.6.1")]
    [TestCategory("TC-2.6.1-03")]
    public void PatientZonderAfsprakenZietDuidelijkeLegeToestand()
    {
        var scenario = CreatePatient("Mila", "de Vries");
        SignIn(scenario.PatientUser!);
        var page = OpenAppointments();

        Assert.AreEqual("Je hebt geen geplande afspraken.", page.WaitForEmptyMessage("Je hebt geen geplande afspraken."));
        Assert.IsEmpty(page.ReadVisibleCards(), "Er horen geen lege of onvolledige afspraakkaarten te staan.");

        page.SelectTab("Verleden");
        Assert.AreEqual("Er zijn nog geen eerdere afspraken.", page.WaitForEmptyMessage("Er zijn nog geen eerdere afspraken."));
        Assert.IsEmpty(page.ReadVisibleCards());
    }

    [TestMethod]
    [TestCategory("AC-2.6.1")]
    [TestCategory("TC-2.6.1-04")]
    public void PatientZietAlleenEigenAfspraken()
    {
        var patientA = CreatePatient("Mila", "de Vries");
        var appointmentA = CreateDataFactory().CreateAppointments(patientA,
        [new AppointmentOverviewSeed(DateTime.Today.AddDays(10).AddHours(10), "Not completed")]).Single();

        var patientB = CreatePatient("Sam", "de Boer");
        var appointmentB = CreateDataFactory().CreateAppointments(patientB,
        [new AppointmentOverviewSeed(DateTime.Today.AddDays(11).AddHours(11), "Not completed")]).Single();

        SignIn(patientA.PatientUser!);
        var page = OpenAppointments();
        var patientACards = page.WaitForCards(1);
        AssertAppointmentFields(appointmentA, patientACards.Single());
        Assert.IsFalse(patientACards.Any(card => card.Contains(appointmentB.SpecialistName, StringComparison.Ordinal)),
            "Patiënt A mag geen afspraakgegevens van patiënt B zien.");

        ((IJavaScriptExecutor)_driver).ExecuteScript("window.localStorage.clear();");
        _driver.Navigate().GoToUrl($"{BaseUrl}/login");
        SignIn(patientB.PatientUser!);

        page = OpenAppointments();
        var patientBCards = page.WaitForCards(1);
        AssertAppointmentFields(appointmentB, patientBCards.Single());
        Assert.IsFalse(patientBCards.Any(card => card.Contains(appointmentA.SpecialistName, StringComparison.Ordinal)),
            "Patiënt B mag geen afspraakgegevens van patiënt A zien.");
    }

    [TestMethod]
    [TestCategory("AC-2.6.1")]
    [TestCategory("TC-2.6.1-05")]
    public void LaadfoutWordtOnderscheidenVanLegeLijstEnHersteltNaOpnieuwProberen()
    {
        var scenario = CreatePatient("Mila", "de Vries");
        var appointment = CreateDataFactory().CreateAppointments(scenario,
        [new AppointmentOverviewSeed(DateTime.Today.AddDays(10).AddHours(10), "Not completed")]).Single();
        SignIn(scenario.PatientUser!);

        var chrome = (ChromeDriver)_driver;
        chrome.ExecuteCdpCommand("Network.enable", new Dictionary<string, object?>());
        SetAppointmentsEndpointBlocked(chrome, blocked: true);

        var page = OpenAppointments();
        Assert.AreEqual("De afspraken konden niet worden geladen. Probeer het opnieuw.", page.WaitForLoadError());
        Assert.IsEmpty(page.ReadVisibleCards(), "Bij een laadfout mogen geen onvolledige afspraakkaarten verschijnen.");
        Assert.IsFalse(_driver.PageSource.Contains("Je hebt geen geplande afspraken.", StringComparison.Ordinal),
            "Een laadfout mag niet als een lege afsprakenlijst worden gepresenteerd.");

        SetAppointmentsEndpointBlocked(chrome, blocked: false);
        page.ClickRetry();
        AssertAppointmentFields(appointment, page.WaitForCards(1).Single());
    }

    private ReferralTestScenario CreatePatient(string firstName, string lastName)
    {
        var connection = new SqlConnectionStringBuilder(ConnectionString);
        if (!connection.InitialCatalog.StartsWith("Test", StringComparison.OrdinalIgnoreCase))
            Assert.Inconclusive($"De testdatafactory mag alleen in een testdatabase schrijven, niet in '{connection.InitialCatalog}'.");

        return new ReferralTestScenarioFactory(ConnectionString).Create(
            firstName,
            lastName,
            new DateOnly(1990, 4, 29));
    }

    private AppointmentOverviewScenarioFactory CreateDataFactory() => new(ConnectionString);

    private void SignIn(TestUserAccount patient)
    {
        var loginPage = new LoginPage(_driver);
        loginPage.Login(patient.Email, patient.Password);
        Assert.IsFalse(loginPage.HasErrorMessage(), loginPage.GetErrorMessage());
    }

    private PatientAppointmentsPage OpenAppointments()
    {
        var page = new PatientAppointmentsPage(_driver);
        _driver.Navigate().GoToUrl($"{BaseUrl}/patient/afspraken");
        Assert.AreEqual("Afsprakenoverzicht", page.WaitForTitle());
        return page;
    }

    private static void AssertAllAppointmentsShown(
        IEnumerable<CreatedOverviewAppointment> expectedAppointments,
        IReadOnlyList<string> cards)
    {
        foreach (var appointment in expectedAppointments)
        {
            var dateMarker = appointment.StartTime.ToString("dddd d MMMM yyyy", CultureInfo.GetCultureInfo("nl-NL"));
            var matchingCard = cards.SingleOrDefault(card => card.Contains(dateMarker, StringComparison.OrdinalIgnoreCase));
            Assert.IsNotNull(matchingCard, $"Afspraak op {dateMarker} ontbreekt in het overzicht.");
            AssertAppointmentFields(appointment, matchingCard!);
        }
    }

    private static void AssertAppointmentFields(CreatedOverviewAppointment expected, string card)
    {
        var nl = CultureInfo.GetCultureInfo("nl-NL");
        var date = expected.StartTime.ToString("dddd d MMMM yyyy", nl);
        var timeRange = $"{expected.StartTime:HH\\:mm}–{expected.EndTime:HH\\:mm}";
        var requiredFields = new[]
        {
            date,
            timeRange,
            expected.LocationName,
            expected.SpecialtyName,
            expected.TreatmentName,
            expected.SpecialistName
        };

        foreach (var value in requiredFields)
        {
            Assert.IsTrue(card.Contains(value, StringComparison.OrdinalIgnoreCase),
                $"De afspraak hoort '{value}' te tonen. Kaartinhoud: {card}");
        }
    }

    private static void SetAppointmentsEndpointBlocked(ChromeDriver chrome, bool blocked)
    {
        chrome.ExecuteCdpCommand("Network.setBlockedURLs", new Dictionary<string, object?>
        {
            ["urls"] = blocked ? new[] { "*appointments/mine*" } : Array.Empty<string>()
        });
    }
}
