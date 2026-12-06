using System.Data;
using System.Globalization;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Support.UI;
using System.Text.Json;

namespace GentleHealersApi.Tests.Epic2.US_2_3;

[TestClass]
[TestCategory("Selenium")]
public sealed class US_2_3_AppointmentBookingSeleniumTests : TestBase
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
    [TestCategory("AC-2.3.1")]
    [TestCategory("TC-2.3.1-01-Definitief-boeken")]
    public void DefinitieveBoekingWordtEenmaalOpgeslagenEnInSpecialistenagendaGetoond()
    {
        var scenario = CreateScenario();
        var observer = _factory.CreateAdditionalPatientReferral(scenario);
        var slot = ChooseFirstMondaySlot(scenario, _schedule);

        _schedule.SubmitBookingAndAcceptPrivacy();
        WaitForReferralOverview(_driver);

        var booking = _factory.ReadAppointmentsForReferral(scenario.PatientAccount.UserId, scenario.ReferralTreatmentId);
        Assert.AreEqual(1, booking.Count, "De bevestiging hoort precies één afspraak op te slaan.");
        AssertBookingMatches(scenario, booking[0], slot);
        Assert.AreEqual("Scheduled", _factory.ReadBookingState(scenario).ReferralTreatmentStatus);

        var observerSchedule = new PatientAppointmentSchedulePage(_driver);
        OpenSchedulingPage(_driver, observer.Account, observer.ReferralTreatmentId, observerSchedule);
        observerSchedule.AdvanceFromCurrentWeekTo(slot.Date);
        Assert.IsFalse(observerSchedule.WaitForSlots().Contains(slot),
            "Na bevestiging mag het tijdslot niet meer beschikbaar zijn voor een andere patiënt.");

        OpenSpecialistAgenda(_driver, scenario.Specialists[0].Account);
        SelectSpecialistAgendaDay(_driver, slot.Date);
        var patientName = _factory.ReadPatientName(scenario.PatientAccount.UserId);
        var appointment = WaitForPatientAppointments(_driver, patientName).Single();
        AssertDisplayedAppointmentTime(appointment, slot);
    }

    [TestMethod]
    [TestCategory("AC-2.3.1")]
    [TestCategory("TC-2.3.1-02-Details-na-heropenen")]
    public void AfspraakdetailsBlijvenNaVerversenBeschikbaar()
    {
        var scenario = CreateScenario();
        var slot = ChooseFirstMondaySlot(scenario, _schedule);
        _schedule.SubmitBookingAndAcceptPrivacy();
        WaitForReferralOverview(_driver);

        var booking = _factory.ReadAppointmentsForReferral(scenario.PatientAccount.UserId, scenario.ReferralTreatmentId);
        Assert.AreEqual(1, booking.Count);
        AssertBookingMatches(scenario, booking[0], slot);

        OpenSpecialistAgenda(_driver, scenario.Specialists[0].Account);
        SelectSpecialistAgendaDay(_driver, slot.Date);
        _driver.Navigate().Refresh();
        SelectSpecialistAgendaDay(_driver, slot.Date);

        var patientName = _factory.ReadPatientName(scenario.PatientAccount.UserId);
        var appointments = WaitForPatientAppointments(_driver, patientName);
        Assert.AreEqual(1, appointments.Count, "Na verversen hoort de afspraak één keer zichtbaar te zijn.");
        AssertDisplayedAppointmentTime(appointments[0], slot);

        var state = _factory.ReadBookingState(scenario);
        Assert.AreEqual(1, state.AppointmentCount);
        Assert.AreEqual("Scheduled", state.ReferralTreatmentStatus);
    }

    [TestMethod]
    [TestCategory("AC-2.3.1")]
    [TestCategory("TC-2.3.1-03-Wisselen-van-tijdslot")]
    public void AlleenHetLaatstGeselecteerdeTijdslotWordtGeboekt()
    {
        var scenario = CreateScenario();
        var observer = _factory.CreateAdditionalPatientReferral(scenario);
        OpenSchedulingPage(_driver, scenario.PatientAccount, scenario.ReferralTreatmentId, _schedule);
        _schedule.AdvanceFromCurrentWeekTo(_bookableMonday);

        var mondaySlots = _schedule.WaitForSlots().Where(item => item.Date == _bookableMonday)
            .OrderBy(item => item.StartTime).ToArray();
        Assert.IsNotEmpty(mondaySlots, "De test vereist beschikbare slots op maandag.");
        var firstChoice = mondaySlots[0];
        var duration = TimeSpan.FromMinutes(scenario.ReferralDurationQuarters * 15);
        var confirmedChoice = mondaySlots.FirstOrDefault(item => item.StartTime >= firstChoice.StartTime.Add(duration));
        Assert.IsNotNull(confirmedChoice, "De test vereist twee niet-overlappende beschikbare slots.");
        var finalChoice = confirmedChoice!;

        _schedule.SelectSlot(firstChoice.Date, firstChoice.StartTime);
        _schedule.SelectSlot(finalChoice.Date, finalChoice.StartTime);
        var summary = _schedule.ReadSelectedSlotSummary();
        Assert.IsTrue(summary.Contains(finalChoice.StartTime.ToString("HH:mm"), StringComparison.Ordinal));
        Assert.IsFalse(summary.Contains(firstChoice.StartTime.ToString("HH:mm"), StringComparison.Ordinal));

        _schedule.SubmitBookingAndAcceptPrivacy();
        WaitForReferralOverview(_driver);
        var booking = _factory.ReadAppointmentsForReferral(scenario.PatientAccount.UserId, scenario.ReferralTreatmentId);
        Assert.AreEqual(1, booking.Count);
        Assert.AreEqual(finalChoice.StartTime, TimeOnly.FromDateTime(booking[0].StartTime));
        Assert.AreEqual("Scheduled", _factory.ReadBookingState(scenario).ReferralTreatmentStatus);

        var observerSchedule = new PatientAppointmentSchedulePage(_driver);
        OpenSchedulingPage(_driver, observer.Account, observer.ReferralTreatmentId, observerSchedule);
        observerSchedule.AdvanceFromCurrentWeekTo(firstChoice.Date);
        var available = observerSchedule.WaitForSlots().Where(item => item.Date == firstChoice.Date)
            .Select(item => item.StartTime).ToArray();
        Assert.IsTrue(available.Contains(firstChoice.StartTime), "Het niet-bevestigde slot moet vrij blijven.");
        Assert.IsFalse(available.Contains(finalChoice.StartTime), "Het bevestigde slot moet bezet zijn.");
    }

    [TestMethod]
    [TestCategory("AC-2.3.1")]
    [TestCategory("TC-2.3.1-04-Boeking-afbreken")]
    public void AnnulerenVanBevestigingSlaatGeenAfspraakOpEnSlotBlijftVrij()
    {
        var scenario = CreateScenario();
        OpenSchedulingPage(_driver, scenario.PatientAccount, scenario.ReferralTreatmentId, _schedule);
        _schedule.AdvanceFromCurrentWeekTo(_bookableMonday);
        var slot = _schedule.WaitForSlots().First(item => item.Date == _bookableMonday);
        _schedule.SelectSlot(slot.Date, slot.StartTime);
        _schedule.OpenPrivacyConfirmation();
        _schedule.CancelPrivacyConfirmation();

        var state = _factory.ReadBookingState(scenario);
        Assert.AreEqual(0, state.AppointmentCount);
        Assert.AreEqual("Open", state.ReferralTreatmentStatus);
        Assert.IsTrue(_schedule.ReadSlots().Contains(slot), "Het afgebroken tijdslot moet beschikbaar blijven.");

        OpenSpecialistAgenda(_driver, scenario.Specialists[0].Account);
        SelectSpecialistAgendaDay(_driver, slot.Date);
        var patientName = _factory.ReadPatientName(scenario.PatientAccount.UserId);
        Assert.AreEqual(0, FindPatientAppointments(_driver, patientName).Count);
    }

    [TestMethod]
    [TestCategory("AC-2.3.1")]
    [TestCategory("TC-2.3.1-05-Slot-intussen-geboekt")]
    public void BoekingWordtGeweigerdAlsTweedePatientHetSlotAlHeeftGeboekt()
    {
        var scenario = CreateScenario();
        var secondPatient = _factory.CreateAdditionalPatientReferral(scenario);
        using var secondDriver = new ChromeDriver();
        secondDriver.Manage().Window.Maximize();
        var secondSchedule = new PatientAppointmentSchedulePage(secondDriver);
        try
        {
            OpenSchedulingPage(_driver, scenario.PatientAccount, scenario.ReferralTreatmentId, _schedule);
            _schedule.AdvanceFromCurrentWeekTo(_bookableMonday);
            var slot = _schedule.WaitForSlots().First(item => item.Date == _bookableMonday);
            _schedule.SelectSlot(slot.Date, slot.StartTime);

            OpenSchedulingPage(secondDriver, secondPatient.Account, secondPatient.ReferralTreatmentId, secondSchedule);
            secondSchedule.AdvanceFromCurrentWeekTo(slot.Date);
            Assert.IsTrue(secondSchedule.WaitForSlots().Contains(slot));
            secondSchedule.SelectSlot(slot.Date, slot.StartTime);
            secondSchedule.SubmitBookingAndAcceptPrivacy();
            WaitForReferralOverview(secondDriver);

            _schedule.SubmitBookingAndAcceptPrivacy();
            var message = _schedule.WaitForSubmitError("Het gekozen tijdslot is niet meer beschikbaar");
            Assert.IsTrue(message.Contains("Kies een ander tijdslot", StringComparison.Ordinal));

            var firstState = _factory.ReadBookingState(scenario);
            var secondState = _factory.ReadBookingState(secondPatient.Account.UserId, secondPatient.ReferralTreatmentId);
            Assert.AreEqual(0, firstState.AppointmentCount);
            Assert.AreEqual("Open", firstState.ReferralTreatmentStatus);
            Assert.AreEqual(1, secondState.AppointmentCount);
            Assert.AreEqual("Scheduled", secondState.ReferralTreatmentStatus);

            DateTime starts = slot.Date.ToDateTime(slot.StartTime);
            Assert.AreEqual(1, _factory.CountActiveAppointmentsForSlot(
                scenario.Specialists[0].Account.UserId,
                scenario.Specialists[0].SpecialistId,
                starts,
                starts.AddMinutes(scenario.ReferralDurationQuarters * 15)));
        }
        finally
        {
            secondDriver.Quit();
        }
    }

    [TestMethod]
    [TestCategory("AC-2.3.2")]
    [TestCategory("TC-2.3.2-01-Buiten-24-uur")]
    public void BoekingMeerDan24UurVooruitWordtToegestaan()
    {
        var scenario = CreateScenario();
        OpenSchedulingPage(_driver, scenario.PatientAccount, scenario.ReferralTreatmentId, _schedule);
        _schedule.AdvanceToNextWeek();
        _schedule.AdvanceToNextWeek();
        var slot = _schedule.WaitForSlots().First(item => item.Date.DayOfWeek == DayOfWeek.Monday);

        var now = TimeZoneInfo.ConvertTime(DateTime.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam"));
        Assert.IsTrue(slot.Date.ToDateTime(slot.StartTime) > now.AddHours(24),
            "Het gekozen testslot moet meer dan 24 uur vooruit liggen.");
        _schedule.SelectSlot(slot.Date, slot.StartTime);
        _schedule.SubmitBookingAndAcceptPrivacy();
        WaitForReferralOverview(_driver);

        var bookings = _factory.ReadAppointmentsForReferral(scenario.PatientAccount.UserId, scenario.ReferralTreatmentId);
        Assert.AreEqual(1, bookings.Count);
        AssertBookingMatches(scenario, bookings[0], slot);
        Assert.AreEqual("Scheduled", _factory.ReadBookingState(scenario).ReferralTreatmentStatus);

        OpenSpecialistAgenda(_driver, scenario.Specialists[0].Account);
        SelectSpecialistAgendaDay(_driver, slot.Date);
        var patientName = _factory.ReadPatientName(scenario.PatientAccount.UserId);
        var appointment = WaitForPatientAppointments(_driver, patientName).Single();
        AssertDisplayedAppointmentTime(appointment, slot);
    }

    [TestMethod]
    [TestCategory("AC-2.3.2")]
    [TestCategory("TC-2.3.2-03-Binnen-24-uur")]
    public void BoekingBinnen24UurWordtDoorDeApiGeweigerd()
    {
        var alwaysOpen = Enumerable.Range(1, 7)
            .ToDictionary(day => day, _ => (TimeSpan.Zero, TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59))));
        var scenario = _factory.Create(
            specialistCount: 1,
            openingHours: alwaysOpen,
            standardDurationQuarters: 2);
        OpenSchedulingPage(_driver, scenario.PatientAccount, scenario.ReferralTreatmentId, _schedule);

        var start = SoonButSafelyWithin24Hours();
        var currentMonday = MondayOf(TimeZoneInfo.ConvertTime(DateTime.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam")).Date);
        if (start.Date >= currentMonday.AddDays(7)) _schedule.AdvanceToNextWeek();
        Assert.IsFalse(_schedule.ReadSlots().Any(slot =>
                slot.Date == DateOnly.FromDateTime(start) && slot.StartTime == TimeOnly.FromDateTime(start)),
            "Een tijdslot binnen 24 uur hoort niet als online beschikbaar te worden getoond.");

        // The UI correctly hides too-soon slots, so submit a forged request through the browser
        // to verify that the server applies the same rule and returns a clear rejection.
        var response = PostBookingFromBrowser(
            _driver, scenario.ReferralTreatmentId, scenario.Specialists[0].SpecialistId, start);

        var state = _factory.ReadBookingState(scenario);
        Assert.AreEqual(0, state.AppointmentCount, "Een verzoek binnen 24 uur mag geen afspraak opslaan.");
        Assert.AreEqual("Open", state.ReferralTreatmentStatus);
        Assert.IsTrue(response.Status is < 200 or >= 300,
            $"De API hoort de boeking af te wijzen, maar gaf HTTP {response.Status} terug.");
        Assert.IsTrue(response.Body.Contains("24 uur", StringComparison.OrdinalIgnoreCase),
            "De afwijzing hoort uit te leggen dat online boeken binnen 24 uur niet kan.");
    }

    private AppointmentSchedulingScenario CreateScenario()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
        };
        return _factory.Create(specialistCount: 1, openingHours: hours, standardDurationQuarters: 2);
    }

    private static DateTime SoonButSafelyWithin24Hours()
    {
        var now = TimeZoneInfo.ConvertTime(DateTime.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam"));
        var candidate = now.AddHours(6);
        long quarterHourTicks = TimeSpan.FromMinutes(15).Ticks;
        candidate = new DateTime(
            ((candidate.Ticks + quarterHourTicks - 1) / quarterHourTicks) * quarterHourTicks,
            DateTimeKind.Unspecified);
        if (candidate.TimeOfDay + TimeSpan.FromMinutes(30) > TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)))
            candidate = candidate.Date.AddDays(1).AddHours(9);
        return DateTime.SpecifyKind(candidate, DateTimeKind.Unspecified);
    }

    private static DateTime MondayOf(DateTime value) => value.Date.AddDays(-(((int)value.DayOfWeek + 6) % 7));

    private static (int Status, string Body) PostBookingFromBrowser(
        IWebDriver driver, int referralTreatmentId, int specialistId, DateTime start)
    {
        const string script = """
            const done = arguments[arguments.length - 1];
            const referralTreatmentId = arguments[0];
            const specialistId = arguments[1];
            const startTime = arguments[2];
            fetch(`/api/referral-treatments/${referralTreatmentId}/appointments`, {
              method: 'POST',
              headers: {
                'Content-Type': 'application/json',
                'Authorization': `Bearer ${localStorage.getItem('token')}`
              },
              body: JSON.stringify({ specialistId, startTime, acceptsRecordAccess: true })
            }).then(async response => {
              done(JSON.stringify({ status: response.status, body: await response.text() }));
            }).catch(error => done(JSON.stringify({ status: 0, body: error.message })));
            """;
        var json = ((IJavaScriptExecutor)driver).ExecuteAsyncScript(
            script,
            referralTreatmentId,
            specialistId,
            start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)) as string
            ?? throw new InvalidOperationException("De browser gaf geen resultaat terug van het boekingsverzoek.");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return (root.GetProperty("status").GetInt32(), root.GetProperty("body").GetString() ?? string.Empty);
    }

    private DisplayedScheduleSlot ChooseFirstMondaySlot(
        AppointmentSchedulingScenario scenario, PatientAppointmentSchedulePage schedule)
    {
        OpenSchedulingPage(_driver, scenario.PatientAccount, scenario.ReferralTreatmentId, schedule);
        schedule.AdvanceFromCurrentWeekTo(_bookableMonday);
        var slot = schedule.WaitForSlots().First(item => item.Date == _bookableMonday);
        schedule.SelectSlot(slot.Date, slot.StartTime);
        return slot;
    }

    private static void OpenSchedulingPage(
        IWebDriver driver, TestUserAccount patient, int referralTreatmentId, PatientAppointmentSchedulePage schedule)
    {
        // A newly created second WebDriver starts on a data: URL, where localStorage is disabled.
        // Establish the application's origin before clearing a previous user's session.
        driver.Navigate().GoToUrl(BaseUrl);
        ((IJavaScriptExecutor)driver).ExecuteScript(
            "window.localStorage.removeItem('token'); window.localStorage.removeItem('userRole');");
        driver.Navigate().GoToUrl($"{BaseUrl}/login");
        var login = new LoginPage(driver);
        login.Login(patient.Email, patient.Password);
        Assert.IsFalse(login.HasErrorMessage(), login.GetErrorMessage());
        driver.Navigate().GoToUrl($"{BaseUrl}/patient/verwijzingen/{referralTreatmentId}/afspraak-plannen");
        Assert.AreEqual("Afspraak inplannen", schedule.WaitForTitle());
        schedule.WaitForSpecialists();
        schedule.WaitForSlots();
    }

    private static void AssertBookingMatches(
        AppointmentSchedulingScenario scenario, StoredAppointment booking, DisplayedScheduleSlot slot)
    {
        Assert.AreEqual(scenario.Specialists[0].SpecialistId, booking.SpecialistId);
        Assert.AreEqual(scenario.LocationId, booking.LocationId);
        Assert.AreEqual(slot.Date, DateOnly.FromDateTime(booking.StartTime));
        Assert.AreEqual(slot.StartTime, TimeOnly.FromDateTime(booking.StartTime));
        Assert.AreEqual(slot.StartTime.Add(TimeSpan.FromMinutes(scenario.ReferralDurationQuarters * 15)),
            TimeOnly.FromDateTime(booking.EndTime));
    }

    private static void WaitForReferralOverview(IWebDriver driver) =>
        CreateWait(driver).Until(current => current.Url.Contains("/patient/doorverwijzingen", StringComparison.Ordinal));

    private static void OpenSpecialistAgenda(IWebDriver driver, TestUserAccount specialist)
    {
        driver.Navigate().GoToUrl(BaseUrl);
        ((IJavaScriptExecutor)driver).ExecuteScript(
            "window.localStorage.removeItem('token'); window.localStorage.removeItem('userRole');");
        driver.Navigate().GoToUrl($"{BaseUrl}/login");
        var login = new LoginPage(driver);
        login.Login(specialist.Email, specialist.Password);
        Assert.IsFalse(login.HasErrorMessage(), login.GetErrorMessage());
        driver.Navigate().GoToUrl($"{BaseUrl}/specialist/agenda");
    }

    private static void SelectSpecialistAgendaDay(IWebDriver driver, DateOnly date)
    {
        var wait = CreateWait(driver);
        wait.IgnoreExceptionTypes(typeof(StaleElementReferenceException));
        var localDate = ((IJavaScriptExecutor)driver).ExecuteScript(
            "return new Date().toLocaleDateString('sv-SE');") as string
            ?? throw new InvalidOperationException("De browserdatum kon niet worden uitgelezen.");
        var today = DateOnly.ParseExact(localDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        int targetDayIndex = ((int)date.DayOfWeek + 6) % 7;
        int todayIndex = ((int)today.DayOfWeek + 6) % 7;
        int weekOffset = (date.AddDays(-targetDayIndex).DayNumber - today.AddDays(-todayIndex).DayNumber) / 7;

        var agendaContent = By.CssSelector("#day-panel > p:not([role]), #day-panel > ul");
        bool IsAgendaReady(IWebDriver current) =>
            current.FindElements(agendaContent).Any(element => element.Displayed);

        // Finish each week request before starting the next one.
        wait.Until(IsAgendaReady);
        var weekLabel = By.CssSelector("main header p[aria-live='polite']");
        var weekButton = weekOffset < 0
            ? By.XPath("//*[@role='tablist']/preceding-sibling::button[1]")
            : By.CssSelector("[role='tablist'] + button");
        for (int i = 0; i < Math.Abs(weekOffset); i++)
        {
            var previousWeek = wait.Until(current => current.FindElement(weekLabel)).Text;
            wait.Until(current => current.FindElement(weekButton)).Click();
            wait.Until(current => current.FindElement(weekLabel).Text != previousWeek && IsAgendaReady(current));
        }

        wait.Until(current => current.FindElement(By.Id($"day-tab-{targetDayIndex}"))).Click();

        string expectedDay = date.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("nl-NL"));
        wait.Until(current =>
            string.Equals(current.FindElement(By.CssSelector("#day-panel > h2")).Text,
                expectedDay, StringComparison.OrdinalIgnoreCase) && IsAgendaReady(current));
    }

    private static IReadOnlyList<IWebElement> WaitForPatientAppointments(IWebDriver driver, string patientName)
    {
        var wait = CreateWait(driver);
        wait.IgnoreExceptionTypes(typeof(StaleElementReferenceException));
        return wait.Until(current =>
        {
            var appointments = FindPatientAppointments(current, patientName);
            return appointments.Count > 0 ? appointments : null;
        });
    }

    private static IReadOnlyList<IWebElement> FindPatientAppointments(IWebDriver driver, string patientName) =>
        driver.FindElements(By.CssSelector("#day-panel article"))
            .Where(appointment => appointment.Displayed && appointment
                .FindElements(By.XPath(".//dt[normalize-space(.)='Patiënt:']/following-sibling::dd[1]"))
                .Any(name => string.Equals(name.Text, patientName, StringComparison.Ordinal)))
            .ToArray();

    private static void AssertDisplayedAppointmentTime(IWebElement appointment, DisplayedScheduleSlot slot)
    {
        string startTime = appointment.FindElement(By.TagName("h3")).Text.Split('–', 2)[0].Trim();
        Assert.AreEqual(slot.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture), startTime);
    }

    private static WebDriverWait CreateWait(IWebDriver driver) => new(driver, TimeSpan.FromSeconds(15));
}
