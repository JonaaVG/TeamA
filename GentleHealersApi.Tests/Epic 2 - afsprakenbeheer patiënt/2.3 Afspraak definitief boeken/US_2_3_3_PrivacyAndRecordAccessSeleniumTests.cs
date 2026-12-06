using System.Data;
using System.Globalization;
using System.Text.Json;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests.Epic2.US_2_3;

[TestClass]
[TestCategory("Selenium")]
public sealed class US_2_3_3_PrivacyAndRecordAccessSeleniumTests : TestBase
{
    private AppointmentSchedulingScenarioFactory _factory = null!;
    private PatientAppointmentSchedulePage _schedule = null!;
    private DateOnly _bookableMonday;

    [TestInitialize]
    public void InitializeFactory()
    {
        string? configuredConnection = TestConfiguration.Configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(configuredConnection))
            Assert.Inconclusive("Configureer ConnectionStrings:DefaultConnection in appsettings.Testing.json.");

        var connection = new SqlConnectionStringBuilder(configuredConnection);
        string host = connection.DataSource.Split(',')[0].Replace("tcp:", "", StringComparison.OrdinalIgnoreCase);
        if (!connection.InitialCatalog.Equals("TestGentleHealers", StringComparison.OrdinalIgnoreCase) ||
            host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
        {
            Assert.Inconclusive("Deze tests maken blijvende records aan. Gebruik de lokale database TestGentleHealers.");
        }

        _factory = new AppointmentSchedulingScenarioFactory(connection.ConnectionString);
        _schedule = new PatientAppointmentSchedulePage(_driver);
        _bookableMonday = AppointmentSchedulingTestDates.NextBookableMonday();
    }

    [TestMethod]
    [TestCategory("AC-2.3.3")]
    [TestCategory("TC-2.3.3-01-Akkoord-en-toegang")]
    public void AkkoordToontWaarschuwingEnGeeftDeGekozenSpecialistToegang()
    {
        var scenario = CreateScenario(specialistCount: 1);
        string recordTitle = _factory.AddTestRecordItem(scenario);
        OpenBooking(scenario);
        var slot = ChooseMondaySlot();
        _schedule.SelectSlot(slot.Date, slot.StartTime);
        _schedule.OpenPrivacyConfirmation();

        string warning = _schedule.ReadPrivacyDialogText();
        var beforeConsent = _factory.ReadBookingState(scenario);
        Assert.AreEqual(0, beforeConsent.AppointmentCount,
            "De popup moet verschijnen voordat de afspraak wordt opgeslagen.");
        Assert.AreEqual("Open", beforeConsent.ReferralTreatmentStatus);
        Assert.IsTrue(warning.Contains("Toestemming inzage medisch dossier", StringComparison.Ordinal));
        Assert.IsTrue(warning.Contains(scenario.Specialists[0].FullName, StringComparison.Ordinal));
        Assert.IsTrue(warning.Contains("relevante medische gegevens", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(warning.Contains("mag inzien", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(warning.Contains("Zonder deze bevestiging wordt de afspraak niet vastgelegd.",
            StringComparison.Ordinal));
        Assert.AreEqual(0, _factory.CountVisibleTestRecordItems(
            scenario.Specialists[0].Account.UserId, scenario.Patient.PatientId, recordTitle),
            "Voor akkoord mag de specialist het testdossier nog niet kunnen lezen.");

        _schedule.ConfirmPrivacyConfirmation();
        WaitForReferralOverview();

        AssertBookingSavedAndAccessGranted(scenario, scenario.Specialists[0], recordTitle);
    }

    [TestMethod]
    [TestCategory("AC-2.3.3")]
    [TestCategory("TC-2.3.3-02-Weigeren")]
    public void WeigerenSlaatGeenAfspraakOpEnVerleentGeenDossierinzage()
    {
        var scenario = CreateScenario(specialistCount: 1);
        string recordTitle = _factory.AddTestRecordItem(scenario);
        OpenBooking(scenario);
        var slot = ChooseMondaySlot();
        _schedule.SelectSlot(slot.Date, slot.StartTime);
        _schedule.OpenPrivacyConfirmation();

        string warning = _schedule.ReadPrivacyDialogText();
        Assert.IsTrue(warning.Contains("Zonder deze bevestiging wordt de afspraak niet vastgelegd.",
            StringComparison.Ordinal));
        _schedule.CancelPrivacyConfirmation();

        var noConsentResponse = PostBookingFromBrowser(
            _driver,
            scenario.ReferralTreatmentId,
            scenario.Specialists[0].SpecialistId,
            slot.Date.ToDateTime(slot.StartTime),
            acceptsRecordAccess: false);
        Assert.IsTrue(noConsentResponse.Status is < 200 or >= 300,
            "De API mag een boekingsverzoek zonder akkoord niet accepteren.");
        Assert.IsTrue(noConsentResponse.Body.Contains("akkoord", StringComparison.OrdinalIgnoreCase));

        var state = _factory.ReadBookingState(scenario);
        Assert.AreEqual(0, state.AppointmentCount);
        Assert.AreEqual("Open", state.ReferralTreatmentStatus);
        Assert.IsEmpty(_factory.ReadActiveRecordAccessUsers(
            scenario.PatientAccount.UserId, scenario.Patient.PatientId));
        Assert.AreEqual(0, _factory.CountVisibleTestRecordItems(
            scenario.Specialists[0].Account.UserId, scenario.Patient.PatientId, recordTitle));
        Assert.IsTrue(_schedule.ReadSlots().Contains(slot),
            "Na het weigeren moet het tijdslot beschikbaar blijven zolang niemand anders het boekt.");
    }

    [TestMethod]
    [TestCategory("AC-2.3.3")]
    [TestCategory("TC-2.3.3-03-Gekozen-specialist-in-popup")]
    public void PopupNoemtDeGekozenSpecialistEnGrantGaatNaarDieSpecialist()
    {
        var scenario = CreateScenario(specialistCount: 2);
        string recordTitle = _factory.AddTestRecordItem(scenario);
        OpenBooking(scenario);
        _schedule.SelectSpecialist(scenario.Specialists[0].SpecialistId.ToString());
        var slot = ChooseMondaySlot();
        _schedule.SelectSlot(slot.Date, slot.StartTime);
        _schedule.OpenPrivacyConfirmation();

        string warning = _schedule.ReadPrivacyDialogText();
        Assert.AreEqual(0, _factory.ReadBookingState(scenario).AppointmentCount,
            "De afspraak mag pas na akkoord worden opgeslagen.");
        Assert.IsTrue(warning.Contains(scenario.Specialists[0].FullName, StringComparison.Ordinal));
        Assert.IsFalse(warning.Contains(scenario.Specialists[1].FullName, StringComparison.Ordinal));
        _schedule.ConfirmPrivacyConfirmation();
        WaitForReferralOverview();

        CollectionAssert.AreEqual(
            new[] { scenario.Specialists[0].Account.UserId },
            _factory.ReadActiveRecordAccessUsers(scenario.PatientAccount.UserId, scenario.Patient.PatientId).ToArray());
        Assert.AreEqual(1, _factory.CountVisibleTestRecordItems(
            scenario.Specialists[0].Account.UserId, scenario.Patient.PatientId, recordTitle));
        Assert.AreEqual(0, _factory.CountVisibleTestRecordItems(
            scenario.Specialists[1].Account.UserId, scenario.Patient.PatientId, recordTitle),
            "Een specialist die niet voor de afspraak is gekozen mag het testdossier niet lezen.");
    }

    [TestMethod]
    [TestCategory("AC-2.3.3")]
    [TestCategory("TC-2.3.3-04-Opslaan-mislukt")]
    public void MislukteBoekingNaAkkoordGeeftGeenDossierinzage()
    {
        var scenario = CreateScenario(specialistCount: 1);
        string recordTitle = _factory.AddTestRecordItem(scenario);
        OpenBooking(scenario);
        var slot = ChooseMondaySlot();
        _schedule.SelectSlot(slot.Date, slot.StartTime);
        _schedule.OpenPrivacyConfirmation();

        // Simulate a save rejection after the patient agrees: the slot becomes unavailable
        // before the final request reaches the booking service.
        var starts = slot.Date.ToDateTime(slot.StartTime);
        _factory.AddSpecialistUnavailability(
            scenario.Specialists[0].SpecialistId,
            starts,
            starts.AddMinutes(scenario.ReferralDurationQuarters * 15));
        _schedule.ConfirmPrivacyConfirmation();

        string error = _schedule.WaitForSubmitError("Het gekozen tijdslot is niet meer beschikbaar");
        Assert.IsTrue(error.Contains("Kies een ander tijdslot", StringComparison.Ordinal));
        var state = _factory.ReadBookingState(scenario);
        Assert.AreEqual(0, state.AppointmentCount);
        Assert.AreEqual("Open", state.ReferralTreatmentStatus);
        Assert.IsEmpty(_factory.ReadActiveRecordAccessUsers(
            scenario.PatientAccount.UserId, scenario.Patient.PatientId));
        Assert.AreEqual(0, _factory.CountVisibleTestRecordItems(
            scenario.Specialists[0].Account.UserId, scenario.Patient.PatientId, recordTitle));
    }

    [TestMethod]
    [TestCategory("AC-2.3.3")]
    [TestCategory("TC-2.3.3-05-Alleen-gekozen-specialist")]
    public void AlleenGekozenSpecialistKanHetTestdossierLezen()
    {
        var scenario = CreateScenario(specialistCount: 2);
        string recordTitle = _factory.AddTestRecordItem(scenario);
        OpenBooking(scenario);
        var selected = scenario.Specialists[1];
        var notSelected = scenario.Specialists[0];
        _schedule.SelectSpecialist(selected.SpecialistId.ToString());
        var slot = ChooseMondaySlot();
        _schedule.SelectSlot(slot.Date, slot.StartTime);
        _schedule.OpenPrivacyConfirmation();
        _schedule.ConfirmPrivacyConfirmation();
        WaitForReferralOverview();

        CollectionAssert.AreEqual(
            new[] { selected.Account.UserId },
            _factory.ReadActiveRecordAccessUsers(scenario.PatientAccount.UserId, scenario.Patient.PatientId).ToArray());
        Assert.AreEqual(1, _factory.CountVisibleTestRecordItems(
            selected.Account.UserId, scenario.Patient.PatientId, recordTitle));
        Assert.AreEqual(0, _factory.CountVisibleTestRecordItems(
            notSelected.Account.UserId, scenario.Patient.PatientId, recordTitle));
    }

    private AppointmentSchedulingScenario CreateScenario(int specialistCount) =>
        _factory.Create(specialistCount: specialistCount);

    private void OpenBooking(AppointmentSchedulingScenario scenario)
    {
        _driver.Navigate().GoToUrl(BaseUrl);
        ((IJavaScriptExecutor)_driver).ExecuteScript(
            "window.localStorage.removeItem('token'); window.localStorage.removeItem('userRole');");
        _driver.Navigate().GoToUrl($"{BaseUrl}/login");
        var login = new LoginPage(_driver);
        login.Login(scenario.PatientAccount.Email, scenario.PatientAccount.Password);
        Assert.IsFalse(login.HasErrorMessage(), login.GetErrorMessage());
        _driver.Navigate().GoToUrl(
            $"{BaseUrl}/patient/verwijzingen/{scenario.ReferralTreatmentId}/afspraak-plannen");
        Assert.AreEqual("Afspraak inplannen", _schedule.WaitForTitle());
        _schedule.WaitForSpecialists();
        _schedule.WaitForSlots();
    }

    private DisplayedScheduleSlot ChooseMondaySlot()
    {
        _schedule.AdvanceFromCurrentWeekTo(_bookableMonday);
        return _schedule.WaitForSlots().First(slot => slot.Date == _bookableMonday);
    }

    private void AssertBookingSavedAndAccessGranted(
        AppointmentSchedulingScenario scenario,
        AppointmentSchedulingSpecialist specialist,
        string recordTitle)
    {
        var state = _factory.ReadBookingState(scenario);
        Assert.AreEqual(1, state.AppointmentCount);
        Assert.AreEqual("Scheduled", state.ReferralTreatmentStatus);
        CollectionAssert.AreEqual(
            new[] { specialist.Account.UserId },
            _factory.ReadActiveRecordAccessUsers(scenario.PatientAccount.UserId, scenario.Patient.PatientId).ToArray());
        Assert.AreEqual(1, _factory.CountVisibleTestRecordItems(
            specialist.Account.UserId, scenario.Patient.PatientId, recordTitle),
            "Na succesvol opslaan moet de gekozen specialist het testdossier direct kunnen lezen.");
    }

    private static (int Status, string Body) PostBookingFromBrowser(
        IWebDriver driver, int referralTreatmentId, int specialistId, DateTime start, bool acceptsRecordAccess)
    {
        const string script = """
            const done = arguments[arguments.length - 1];
            const [referralTreatmentId, specialistId, startTime, acceptsRecordAccess] = arguments;
            fetch(`/api/referral-treatments/${referralTreatmentId}/appointments`, {
              method: 'POST',
              headers: {
                'Content-Type': 'application/json',
                'Authorization': `Bearer ${localStorage.getItem('token')}`
              },
              body: JSON.stringify({ specialistId, startTime, acceptsRecordAccess })
            }).then(async response => {
              done(JSON.stringify({ status: response.status, body: await response.text() }));
            }).catch(error => done(JSON.stringify({ status: 0, body: error.message })));
            """;
        string json = ((IJavaScriptExecutor)driver).ExecuteAsyncScript(
            script,
            referralTreatmentId,
            specialistId,
            start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            acceptsRecordAccess) as string
            ?? throw new InvalidOperationException("De browser gaf geen resultaat terug van het boekingsverzoek.");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return (root.GetProperty("status").GetInt32(), root.GetProperty("body").GetString() ?? string.Empty);
    }

    private void WaitForReferralOverview() => new OpenQA.Selenium.Support.UI.WebDriverWait(_driver, TimeSpan.FromSeconds(15))
        .Until(driver => driver.Url.Contains("/patient/doorverwijzingen", StringComparison.Ordinal));
}
