using System.Data;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests.Epic2.US_2_2;

/// <summary>Selenium system tests for specialist selection and opening-hours-based slots.</summary>
[TestClass]
[TestCategory("Selenium")]
public sealed class US_2_2_SelectSpecialistAndTimeSlotSeleniumTests : TestBase
{
    private AppointmentSchedulingScenarioFactory _scenarioFactory = null!;
    private PatientAppointmentSchedulePage _schedulePage = null!;
    private DateOnly _bookableMonday;

    [TestInitialize]
    public void InitializeSchedulingScenarioFactory()
    {
        string? configuredConnection = TestConfiguration.Configuration
            .GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(configuredConnection))
        {
            Assert.Inconclusive(
                "Configureer ConnectionStrings:DefaultConnection in appsettings.Testing.json " +
                "of via de omgevingsvariabele ConnectionStrings__DefaultConnection.");
        }

        var connection = new SqlConnectionStringBuilder(configuredConnection);
        string host = connection.DataSource.Split(',')[0]
            .Replace("tcp:", "", StringComparison.OrdinalIgnoreCase);
        if (!connection.InitialCatalog.Equals("TestGentleHealers", StringComparison.OrdinalIgnoreCase) ||
            host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
        {
            Assert.Inconclusive(
                "Deze Selenium-tests maken blijvende testrecords aan. Gebruik een lokale database " +
                "met de naam TestGentleHealers.");
        }

        _scenarioFactory = new AppointmentSchedulingScenarioFactory(connection.ConnectionString);
        _schedulePage = new PatientAppointmentSchedulePage(_driver);
        _bookableMonday = AppointmentSchedulingTestDates.NextBookableMonday();
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-01-Specialist-kiezen")]
    public void PatientZietAlleenSpecialistenBijHetSpecialismeVanDeVerwijzing()
    {
        var scenario = _scenarioFactory.Create(specialistCount: 2, createOtherSpecialtySpecialist: true);
        OpenSchedulingPage(scenario);

        var options = _schedulePage.WaitForSpecialists();
        Assert.AreEqual(2, options.Count, "Alleen de twee passende specialisten horen in de lijst te staan.");
        CollectionAssert.AreEquivalent(
            scenario.Specialists.Select(specialist => specialist.FullName).ToArray(),
            options.Select(option => option.Name).ToArray());
        Assert.IsFalse(options.Any(option => option.Name == scenario.OtherSpecialtySpecialist!.FullName),
            "Een specialist van een ander specialisme mag niet worden getoond.");

        _schedulePage.SelectSpecialist(scenario.Specialists[0].SpecialistId.ToString());
        Assert.AreEqual(scenario.Specialists[0].SpecialistId.ToString(), _schedulePage.SelectedSpecialistId());
        Assert.IsTrue(_schedulePage.ReadAvailabilityHeading().Contains(
            scenario.Specialists[0].FullName, StringComparison.Ordinal));
        Assert.IsNotEmpty(_schedulePage.ReadOpenDays(),
            "Na het kiezen van een specialist hoort het weekschema voor diens locatie te verschijnen.");
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-02-Openingstijden")]
    public void WeekschemaToontAlleenDagenEnTijdenBinnenOpeningstijden()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(10.5)),
            [3] = (TimeSpan.FromHours(10), TimeSpan.FromHours(12)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours);
        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);

        var slots = _schedulePage.WaitForSlots();
        var dates = _schedulePage.ReadOpenDays();
        Assert.IsNotEmpty(slots, "Binnen de opgegeven openingstijden horen boekbare tijdsloten te staan.");
        Assert.IsNotEmpty(dates);
        Assert.IsTrue(dates.All(date => date.DayOfWeek is DayOfWeek.Monday or DayOfWeek.Wednesday),
            "Dagen waarop de locatie gesloten is horen geen kolom met beschikbare tijden te krijgen.");

        foreach (var slot in slots)
        {
            var configuredHours = hours[slot.Date.DayOfWeek == DayOfWeek.Monday ? 1 : 3];
            var end = slot.StartTime.Add(TimeSpan.FromMinutes(scenario.ReferralDurationQuarters * 15));
            Assert.IsTrue(slot.StartTime >= TimeOnly.FromTimeSpan(configuredHours.Open));
            Assert.IsTrue(end <= TimeOnly.FromTimeSpan(configuredHours.Close),
                $"Slot {slot.Date} {slot.StartTime} valt buiten de openingstijd.");
        }
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-03-Kwartierslots")]
    public void TijdslotenStartenOmDeVijftienMinutenEnPassenVolledigBinnenOpeningstijd()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(11)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours, standardDurationQuarters: 2);
        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);

        var slots = _schedulePage.WaitForSlots().Where(slot => slot.Date == _bookableMonday)
            .OrderBy(slot => slot.StartTime).ToArray();
        Assert.AreEqual(7, slots.Length,
            "Bij opening van 09:00 tot 11:00 en een afspraakduur van 30 minuten passen zeven starts.");

        for (int index = 0; index < slots.Length; index++)
        {
            Assert.AreEqual(TimeOnly.FromTimeSpan(TimeSpan.FromHours(9).Add(TimeSpan.FromMinutes(15 * index))),
                slots[index].StartTime);
            Assert.IsTrue(slots[index].StartTime.Add(TimeSpan.FromMinutes(scenario.ReferralDurationQuarters * 15))
                <= TimeOnly.FromTimeSpan(TimeSpan.FromHours(11)));
        }
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-04-Afwijkende-duur")]
    public void WeekschemaGebruiktAfwijkendeDuurVanDeVerwijzing()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(10.75)),
        };
        var scenario = _scenarioFactory.Create(
            openingHours: hours,
            standardDurationQuarters: 2,
            referralDurationQuarters: 4);
        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);

        var summary = _schedulePage.ReadDurationSummary();
        Assert.IsTrue(summary.Contains("60 minuten", StringComparison.Ordinal),
            "De samenvatting hoort de afwijkende duur van de verwijzing te tonen.");

        var slots = _schedulePage.WaitForSlots().Where(slot => slot.Date == _bookableMonday)
            .OrderBy(slot => slot.StartTime).ToArray();
        CollectionAssert.AreEqual(
            new[] { new TimeOnly(9, 0), new TimeOnly(9, 15), new TimeOnly(9, 30), new TimeOnly(9, 45) },
            slots.Select(slot => slot.StartTime).ToArray(),
            "De afwijkende duur van 60 minuten moet worden gebruikt in plaats van de standaardduur van 30 minuten.");
        Assert.IsTrue(slots[^1].StartTime.Add(TimeSpan.FromMinutes(60)) <= new TimeOnly(10, 45));
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-05-Andere-specialist")]
    public void WeekschemaWordtBijgewerktNaKeuzeVanAndereSpecialist()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(10.5)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours);
        _scenarioFactory.AddSpecialistUnavailability(
            scenario.Specialists[1].SpecialistId,
            _bookableMonday.ToDateTime(new TimeOnly(9, 0)),
            _bookableMonday.ToDateTime(new TimeOnly(9, 30)));

        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);
        var firstSlots = _schedulePage.WaitForSlots()
            .Where(slot => slot.Date == _bookableMonday)
            .Select(slot => slot.StartTime).ToArray();
        Assert.IsTrue(firstSlots.Contains(new TimeOnly(9, 0)));

        _schedulePage.SelectSpecialist(scenario.Specialists[1].SpecialistId.ToString());
        Assert.AreEqual(
            scenario.Specialists[1].SpecialistId.ToString(),
            _schedulePage.SelectedSpecialistId(),
            "De tweede specialist moet daadwerkelijk in de keuzelijst geselecteerd zijn.");
        var secondSlots = _schedulePage.WaitForSlots()
            .Where(slot => slot.Date == _bookableMonday)
            .Select(slot => slot.StartTime).ToArray();

        Assert.IsTrue(_schedulePage.ReadAvailabilityHeading().Contains(
            scenario.Specialists[1].FullName, StringComparison.Ordinal));
        Assert.IsFalse(secondSlots.Contains(new TimeOnly(9, 0)),
            "Het tijdslot van de specialist tijdens diens afwezigheid mag niet beschikbaar zijn.");
        Assert.IsFalse(secondSlots.Contains(new TimeOnly(9, 15)),
            "Een tijdslot dat gedeeltelijk overlapt met de afwezigheid mag niet beschikbaar zijn.");
        Assert.IsTrue(secondSlots.Contains(new TimeOnly(9, 30)));
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-06-Geen-specialist")]
    public void DuidelijkeMeldingWanneerGeenSpecialistBeschikbaarIs()
    {
        var scenario = _scenarioFactory.Create(specialistCount: 0);
        OpenSchedulingPage(scenario);

        _schedulePage.WaitForSpecialists();
        Assert.IsTrue(_schedulePage.HasNoSpecialistsMessage(),
            "De pagina hoort de melding te tonen dat er geen specialist beschikbaar is voor de behandeling.");
        Assert.IsEmpty(_schedulePage.ReadOpenDays());
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-07-Geen-passend-tijdslot")]
    public void GeenSlotWanneerAfspraakLangerDuurtDanResterendeOpeningstijd()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(9.5)),
        };
        var scenario = _scenarioFactory.Create(
            openingHours: hours,
            standardDurationQuarters: 2,
            referralDurationQuarters: 3);
        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);

        var slots = _schedulePage.WaitForSlots();
        Assert.IsEmpty(slots, "Een afspraak van 45 minuten past niet in een openingstijd van 30 minuten.");
        Assert.IsTrue(_schedulePage.ReadNoTimesMessages().Any(message =>
            message.Contains("Geen tijden beschikbaar", StringComparison.Ordinal)),
            "De huidige pagina toont per geopende dag ‘Geen tijden beschikbaar’ wanneer geen slot past.");
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("TC-2.2.1-08-Hele-week-gesloten")]
    public void GeenTijdslotenWanneerLocatieDeHeleWeekGeslotenIs()
    {
        var scenario = _scenarioFactory.Create(closeWholeWeek: true);
        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);

        Assert.IsEmpty(_schedulePage.ReadSlots());
        Assert.AreEqual("De locatie is deze week gesloten.", _schedulePage.WaitForClosedWeekMessage());
    }

    [TestMethod]
    [TestCategory("AC-2.2.2")]
    [TestCategory("TC-2.2.2-01-Bestaande-afspraak")]
    [TestCategory("TC-2.2.2-04-Aansluitende-slots")]
    public void TijdslotenDieMetEenAfspraakOverlappenVerdwijnenEnAansluitendeBlijvenBeschikbaar()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours, standardDurationQuarters: 3);
        _scenarioFactory.AddExistingAppointment(
            scenario, scenario.Specialists[0], _bookableMonday.ToDateTime(new TimeOnly(10, 0)), 4);

        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);
        var mondaySlots = _schedulePage.WaitForSlots()
            .Where(slot => slot.Date == _bookableMonday)
            .Select(slot => slot.StartTime).ToArray();

        Assert.IsTrue(mondaySlots.Contains(new TimeOnly(9, 15)),
            "09:15 eindigt precies om 10:00 en mag daarom beschikbaar blijven.");
        Assert.IsFalse(mondaySlots.Contains(new TimeOnly(9, 30)),
            "09:30 overlapt met de bestaande afspraak van 10:00 tot 11:00.");
        Assert.IsFalse(mondaySlots.Contains(new TimeOnly(10, 45)),
            "10:45 overlapt nog met de bestaande afspraak.");
        Assert.IsTrue(mondaySlots.Contains(new TimeOnly(11, 0)),
            "11:00 start precies na de bestaande afspraak en mag beschikbaar blijven.");
    }

    [TestMethod]
    [TestCategory("AC-2.2.2")]
    [TestCategory("TC-2.2.2-02-Gedeeltelijke-afwezigheid")]
    public void TijdslotenDieMetEenGedeeltelijkeAfwezigheidOverlappenWordenGefilterd()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours, standardDurationQuarters: 3);
        _scenarioFactory.AddSpecialistUnavailability(
            scenario.Specialists[0].SpecialistId,
            _bookableMonday.ToDateTime(new TimeOnly(10, 15)),
            _bookableMonday.ToDateTime(new TimeOnly(11, 0)));

        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);
        var mondaySlots = _schedulePage.WaitForSlots()
            .Where(slot => slot.Date == _bookableMonday)
            .Select(slot => slot.StartTime).ToArray();

        Assert.IsTrue(mondaySlots.Contains(new TimeOnly(9, 30)),
            "09:30 eindigt precies wanneer de afwezigheid begint.");
        Assert.IsFalse(mondaySlots.Contains(new TimeOnly(9, 45)));
        Assert.IsFalse(mondaySlots.Contains(new TimeOnly(10, 45)));
        Assert.IsTrue(mondaySlots.Contains(new TimeOnly(11, 0)),
            "11:00 begint precies wanneer de afwezigheid eindigt.");
    }

    [TestMethod]
    [TestCategory("AC-2.2.2")]
    [TestCategory("TC-2.2.2-03-Hele-dag-afwezig")]
    [TestCategory("TC-2.2.2-06-Hele-opening-geblokkeerd")]
    public void VolledigGeblokkeerdeDagHeeftGeenSlotsMaarAndereOpenDagWel()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
            [3] = (TimeSpan.FromHours(13), TimeSpan.FromHours(17)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours, standardDurationQuarters: 3);
        var wednesday = _bookableMonday.AddDays(2);
        _scenarioFactory.AddSpecialistUnavailability(
            scenario.Specialists[0].SpecialistId,
            _bookableMonday.ToDateTime(new TimeOnly(9, 0)),
            _bookableMonday.ToDateTime(new TimeOnly(12, 0)));

        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);
        var slots = _schedulePage.WaitForSlots();

        Assert.IsFalse(slots.Any(slot => slot.Date == _bookableMonday),
            "Op de volledig geblokkeerde maandag mogen geen tijdsloten staan.");
        Assert.IsTrue(_schedulePage.ReadNoTimesMessages().Any(message =>
                message.Contains("Geen tijden beschikbaar", StringComparison.Ordinal)),
            "Voor de volledig geblokkeerde open dag hoort de melding ‘Geen tijden beschikbaar’ te staan.");
        Assert.IsTrue(slots.Any(slot => slot.Date == wednesday),
            "De afwezigheid op maandag mag de beschikbare slots op woensdag niet blokkeren.");

        _schedulePage.ClickPlanWithoutSelectingSlot();
        _schedulePage.WaitForSubmitError("Kies eerst een tijdstip");
    }

    [TestMethod]
    [TestCategory("AC-2.2.2")]
    [TestCategory("TC-2.2.2-05-Geannuleerde-afspraak")]
    public void GeannuleerdeAfspraakBlokkeertGeenTijdsloten()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours, standardDurationQuarters: 3);
        _scenarioFactory.AddExistingAppointment(
            scenario, scenario.Specialists[0], _bookableMonday.ToDateTime(new TimeOnly(10, 0)),
            durationQuarters: 4, cancelled: true);

        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);
        var mondaySlots = _schedulePage.WaitForSlots()
            .Where(slot => slot.Date == _bookableMonday)
            .Select(slot => slot.StartTime).ToArray();

        Assert.IsTrue(mondaySlots.Contains(new TimeOnly(10, 0)),
            "De geannuleerde afspraak mag het voormalige tijdstip niet blokkeren.");
        Assert.IsTrue(mondaySlots.Contains(new TimeOnly(10, 15)));
    }

    [TestMethod]
    [TestCategory("AC-2.2.2")]
    [TestCategory("TC-2.2.2-07-Verouderd-slot")]
    public void BoekingWordtGeweigerdAlsSpecialistNaLadenSlotAfwezigWordt()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
        };
        var scenario = _scenarioFactory.Create(openingHours: hours, standardDurationQuarters: 3);

        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);
        var existingSlots = _schedulePage.WaitForSlots()
            .Where(slot => slot.Date == _bookableMonday)
            .Select(slot => slot.StartTime).ToArray();
        Assert.IsTrue(existingSlots.Contains(new TimeOnly(10, 0)),
            "10:00 moet eerst als beschikbaar zijn geladen.");

        _schedulePage.SelectSlot(_bookableMonday, new TimeOnly(10, 0));
        _scenarioFactory.AddSpecialistUnavailability(
            scenario.Specialists[0].SpecialistId,
            _bookableMonday.ToDateTime(new TimeOnly(9, 45)),
            _bookableMonday.ToDateTime(new TimeOnly(11, 0)));

        _schedulePage.SubmitBookingAndAcceptPrivacy();
        var error = _schedulePage.WaitForSubmitError("Het gekozen tijdslot is niet meer beschikbaar");
        Assert.IsTrue(error.Contains("Kies een ander tijdslot", StringComparison.Ordinal));

        var bookingState = _scenarioFactory.ReadBookingState(scenario);
        Assert.AreEqual(0, bookingState.AppointmentCount,
            "Bij een geweigerde boeking mag geen afspraakrecord zijn aangemaakt.");
        Assert.AreEqual("Open", bookingState.ReferralTreatmentStatus,
            "De verwijzing moet Open blijven als de boeking is geweigerd.");
    }

    [TestMethod]
    [TestCategory("AC-2.2.3")]
    [TestCategory("TC-2.2.3-03-Agenda-onbereikbaar")]
    public void VerlopenGoogleAgendaLaatAlleenInternBeschikbareTijdslotenKiezen()
    {
        var hours = new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
        {
            [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
        };
        var scenario = _scenarioFactory.Create(
            specialistCount: 1,
            openingHours: hours,
            standardDurationQuarters: 3);
        var specialist = scenario.Specialists[0];
        _scenarioFactory.AddExpiredGoogleCalendarConnection(specialist.Account.UserId);

        // De interne afspraak en afwezigheid blijven gelden als de Google-koppeling is verlopen.
        var otherReferral = _scenarioFactory.AddOpenReferralTreatment(scenario, "Bestaande afspraak");
        _scenarioFactory.AddExistingAppointment(
            scenario with { ReferralTreatmentId = otherReferral }, specialist,
            _bookableMonday.ToDateTime(new TimeOnly(9, 45)), durationQuarters: 3);
        _scenarioFactory.AddSpecialistUnavailability(
            specialist.SpecialistId,
            _bookableMonday.ToDateTime(new TimeOnly(11, 15)),
            _bookableMonday.ToDateTime(new TimeOnly(12, 0)));

        OpenSchedulingPage(scenario);
        _schedulePage.AdvanceFromCurrentWeekTo(_bookableMonday);
        CollectionAssert.AreEquivalent(
            new[]
            {
                new DisplayedScheduleSlot(_bookableMonday, new TimeOnly(9, 0)),
                new DisplayedScheduleSlot(_bookableMonday, new TimeOnly(10, 30))
            },
            _schedulePage.WaitForSlots().ToArray(),
            "Alleen om 09:00 en 10:30 passen 45 minuten zonder overlap met de afspraak of afwezigheid.");

        _schedulePage.SelectSlot(_bookableMonday, new TimeOnly(10, 30));
        _schedulePage.OpenPrivacyConfirmation();
        StringAssert.Contains(_schedulePage.ReadPrivacyDialogText(), "10:30");
    }

    private void OpenSchedulingPage(AppointmentSchedulingScenario scenario)
    {
        _driver.Navigate().GoToUrl($"{BaseUrl}/login");
        var loginPage = new LoginPage(_driver);
        loginPage.Login(scenario.PatientAccount.Email, scenario.PatientAccount.Password);
        Assert.IsFalse(loginPage.HasErrorMessage(), loginPage.GetErrorMessage());

        _driver.Navigate().GoToUrl(
            $"{BaseUrl}/patient/verwijzingen/{scenario.ReferralTreatmentId}/afspraak-plannen");
        Assert.AreEqual("Afspraak inplannen", _schedulePage.WaitForTitle());
        _schedulePage.WaitForSpecialists();
        _schedulePage.WaitForSlots();
        var alerts = _driver.FindElements(By.CssSelector("main p[role='alert']"))
            .Where(element => element.Displayed).Select(element => element.Text.Trim()).ToArray();
        Assert.IsEmpty(alerts, "De planningpagina hoort zonder laadfout te openen.");
    }
}
