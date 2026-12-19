using System.Net;
using System.Net.Http.Json;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
[TestCategory("US3.3")]
public sealed class US_3_3_RecordAccess : Epic3TestBase
{
    private const string AccessPage = "/patient/toegang";
    private const string AccessApi = "/api/record-access";
    private const string AccessRows = "section[aria-labelledby='access-overview-heading'] tbody tr";
    private string RecordPage => $"/patienten/{PatientId}/dossier";
    private string Treatment => $"Controle 3.3 {Suffix}";

    // Een directe link toont zonder toestemming of behandelrelatie geen dossiergegevens.
    [TestCategory("TC-3.3.1-01")]
    [TestMethod(DisplayName = "TC-3.3.1-01 Specialist zonder toestemming of afspraak")]
    public void NoAccessByDefault()
    {
        AddReport("Intake A");
        AssertDenied(Specialist, "Intake A");
    }

    // De patiënt verleent via de zoekfunctie toegang die na opnieuw inloggen blijft gelden.
    [TestCategory("TC-3.3.2-01")]
    [TestMethod(DisplayName = "TC-3.3.2-01 Toegang verlenen zonder afspraak")]
    public void PatientGrantsPersistentAccess()
    {
        var report = AddReport("Controle A");
        OpenAccess();
        Visible("#provider-search").SendKeys(FullName(Specialist) + Keys.Enter);
        Visible($"button[aria-label='Toegang verlenen aan {FullName(Specialist)}']").Click();
        Wait.Until(_ => Names().Contains(FullName(Specialist)));
        OpenAccess();
        CollectionAssert.Contains(Names(), FullName(Specialist));
        AssertCanRead(Specialist, report);
    }

    // Na vernieuwen staat alleen de actieve specialist van deze patiënt in de lijst.
    [TestCategory("TC-3.3.3-01")]
    [TestMethod(DisplayName = "TC-3.3.3-01 Actieve toestemming per patiënt")]
    public void OverviewShowsOnlyActiveProviders()
    {
        Grant(Patient, Specialist);
        Grant(Patient, SecondSpecialist);
        Revoke(Patient, SecondSpecialist);
        Grant(OtherPatient, ThirdSpecialist);
        OpenAccess();
        AssertProviders(Specialist);
        Browser.Navigate().Refresh();
        AssertProviders(Specialist);
    }

    // Na intrekken kan alleen de andere specialist de bijlage nog openen.
    [TestCategory("TC-3.3.4-01")]
    [TestMethod(DisplayName = "TC-3.3.4-01 Alleen gekozen specialist verliest toegang")]
    public async Task RevokeOnlySelectedSpecialist()
    {
        Grant(Patient, Specialist);
        Grant(Patient, SecondSpecialist);
        var document = AddReport("Controle A", attachPdf: true);
        var path = $"/api/patient/{PatientId}/documents/{document}/content";
        using var first = await Client(Specialist);
        using var second = await Client(SecondSpecialist);
        var before = await first.GetByteArrayAsync(path);
        CollectionAssert.AreEqual(Pdf(1024), before);
        CollectionAssert.AreEqual(before, await second.GetByteArrayAsync(path));

        OpenAccess();
        Visible($"button[aria-label='Toegang opzeggen voor {FullName(Specialist)}']").Click();
        Visible("dialog[open] button:last-child").Click();
        Wait.Until(_ => Names().Contains(FullName(SecondSpecialist)) && !Names().Contains(FullName(Specialist)));
        AssertProviders(SecondSpecialist);

        using var denied = await first.GetAsync(path);
        Assert.IsTrue(denied.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound,
            $"Na intrekken gaf de download HTTP {(int)denied.StatusCode}.");
        CollectionAssert.AreEqual(before, await second.GetByteArrayAsync(path));
        AssertDenied(Specialist, "Controle A");
        AssertCanRead(SecondSpecialist, document);
        StringAssert.Contains(Visible("a[href^='blob:']").Text, "Controle A.pdf");
    }

    // Ook na de laatste afgeronde afspraak blijft de eerder verleende toegang geldig.
    [TestCategory("TC-3.3.5-01")]
    [TestMethod(DisplayName = "TC-3.3.5-01 Toegang na afgeronde behandeling")]
    public void AccessSurvivesCompletedVisit()
    {
        Grant(Patient, Specialist);
        SeedCompletedVisit();
        var report = AddReport("Eindcontrole A");
        OpenAccess();
        AssertProviders(Specialist);
        AssertCanRead(Specialist, report);
    }

    // Zowel specialist als systeembeheerder mogen niet verlenen of intrekken namens de patiënt.
    [TestCategory("TC-3.3.6-01")]
    [TestMethod(DisplayName = "TC-3.3.6-01 Alleen de patiënt beheert de toegang")]
    public async Task SpecialistAndAdminCannotChangeGrants()
    {
        Grant(Patient, Specialist);
        foreach (var actor in new[] { Specialist, Admin })
        {
            LoginAs(actor);
            Open(AccessPage);
            Visible(".access-denied, #access-overview-heading ~ [role='alert'], " + AccessRows);
            Assert.AreEqual(0, Browser.FindElements(By.CssSelector(AccessRows + " button")).Count);
            if (Browser.FindElements(By.Id("provider-search")).Any())
            {
                Visible("#provider-search").SendKeys(FullName(SecondSpecialist) + Keys.Enter);
                Visible("section[aria-labelledby='grant-heading'] form button:enabled");
                Assert.AreEqual(0, Browser.FindElements(By.CssSelector("section[aria-labelledby='grant-heading'] li button")).Count);
            }

            using var api = await Client(actor);
            using var grant = await api.PostAsJsonAsync(AccessApi, new { userId = SecondSpecialist, patientId = PatientId });
            using var revoke = await api.DeleteAsync($"{AccessApi}/{Specialist}?patientId={PatientId}");
            Assert.AreEqual(HttpStatusCode.Forbidden, grant.StatusCode, $"Toegang geven als {FullName(actor)}");
            Assert.AreEqual(HttpStatusCode.Forbidden, revoke.StatusCode, $"Intrekken als {FullName(actor)}");
        }
        OpenAccess();
        AssertProviders(Specialist);
    }

    // Een eerste boeking geeft toegang tot annulering door de administratief medewerker.
    [TestCategory("TC-3.3.6-02")]
    [TestMethod(DisplayName = "TC-3.3.6-02 Eerste afspraak boeken en laten annuleren")]
    public void FirstBookingGrantsAndStaffCancellationRevokes()
    {
        var report = AddReport("Eerste consult");
        var referralTreatment = SeedReferral();
        AssertDenied(Specialist, "Eerste consult");
        LoginAs(Patient);
        Open($"/patient/verwijzingen/{referralTreatment}/afspraak-plannen");
        var nextWeek = Visible("button[aria-label='Volgende week bekijken']:enabled, main [role='alert']");
        Assert.AreEqual("button", nextWeek.TagName, nextWeek.Text);
        nextWeek.Click();
        var day = Scalar<string>(Patient, "SELECT CONVERT(char(10), DATEADD(day,7,dbo.GetLocalTime()), 23)");
        var slot = Visible($"section[aria-labelledby^='day-{day}'] button[role='option'], main [role='alert']");
        Assert.AreEqual("button", slot.TagName, slot.Text);
        slot.Click();
        Visible("main button[aria-label^='Inplannen:'][aria-disabled='false']").Click();
        StringAssert.Contains(Visible("#privacy-modal-text").Text, FullName(Specialist));
        Visible("[role='dialog'] button[aria-label^='Akkoord met inzage']").Click();
        Wait.Until(d => d.Url.Contains("/patient/doorverwijzingen") || d.FindElements(By.CssSelector("main [role='alert']")).Any());
        if (!Browser.Url.Contains("/patient/doorverwijzingen")) Assert.Fail(Visible("main [role='alert']").Text);
        var appointment = Scalar<int>(Patient, """
            SELECT AppointmentId FROM dbo.Appointment
            WHERE ReferralTreatmentId=@treatment AND PatientId=@patient AND Status='Not completed'
            """, ("@treatment", referralTreatment), ("@patient", PatientId));
        AssertCanRead(Specialist, report);
        CancelAsStaff(appointment);
        AssertDenied(Specialist, "Eerste consult");
    }

    // Een geannuleerde vervolgafspraak beëindigt de bestaande zorgrelatie niet.
    [TestCategory("TC-3.3.6-03")]
    [TestMethod(DisplayName = "TC-3.3.6-03 Vervolgafspraak annuleren na eerder consult")]
    public void CompletedVisitPreservesAccessAfterStaffCancellation()
    {
        Grant(Patient, Specialist);
        var completed = SeedCompletedVisit();
        // De administratie kan een vervolgafspraak voor volgende week inplannen.
        var followUp = Scalar<int>(Staff, """
            INSERT dbo.Appointment (PatientId, SpecialistId, SpecialtyId, StartTime, DurationQuarters,
                                    CreatedByUserId, FollowUpAppointmentId)
            SELECT PatientId, SpecialistId, SpecialtyId, DATEADD(day,14,StartTime), 2, @user, AppointmentId
            FROM dbo.Appointment WHERE AppointmentId=@completed;
            DECLARE @next int = SCOPE_IDENTITY();
            INSERT dbo.AppointmentTreatment (AppointmentId, TreatmentCodeId, AddedByUserId)
            SELECT @next, TreatmentCodeId, @user FROM dbo.AppointmentTreatment WHERE AppointmentId=@completed;
            SELECT @next;
            """, ("@user", Staff), ("@completed", completed));
        var report = AddReport("Eerder consult");
        AssertCanRead(Specialist, report);
        CancelAsStaff(followUp);
        Assert.AreEqual("Completed", Scalar<string>(Patient,
            "SELECT Status FROM dbo.Appointment WHERE AppointmentId=@id", ("@id", completed)));
        OpenAccess();
        AssertProviders(Specialist);
        AssertCanRead(Specialist, report);
    }

    // Huisartsen van dezelfde praktijk behouden toegang, ook na een direct intrekverzoek.
    [TestCategory("TC-3.3.7-01")]
    [TestMethod(DisplayName = "TC-3.3.7-01 Eigen huisartsenpraktijk houdt altijd toegang")]
    public async Task OwnPracticeAlwaysHasAccess()
    {
        var report = AddReport("Praktijkverslag");
        AssertCanRead(Gp, report);
        AssertCanRead(PartnerGp, report);
        OpenAccess();
        AssertProviders();
        using var api = await Client(Patient);
        foreach (var gp in new[] { Gp, PartnerGp })
        {
            var row = Browser.FindElements(By.CssSelector(AccessRows)).Single(r => r.FindElement(By.TagName("th")).Text == FullName(gp));
            StringAssert.Contains(row.Text, "altijd toegang");
            Assert.AreEqual(0, row.FindElements(By.TagName("button")).Count);
            using var response = await api.DeleteAsync($"{AccessApi}/{gp}");
            Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        }
        AssertCanRead(Gp, report);
        AssertCanRead(PartnerGp, report);
    }

    private IWebElement Visible(string selector)
    {
        Wait.Message = $"Niet zichtbaar: {selector}";
        return Wait.Until(driver => driver.FindElements(By.CssSelector(selector)).FirstOrDefault(e => e.Displayed))!;
    }

    private void OpenAccess()
    {
        LoginAs(Patient);
        Open(AccessPage);
        Visible(AccessRows);
    }

    private string[] Names() => Browser.FindElements(By.CssSelector(AccessRows + " th")).Select(e => e.Text).ToArray();

    private void AssertProviders(params int[] specialists)
    {
        Visible(AccessRows);
        var expected = new[] { Gp, PartnerGp }.Concat(specialists).Select(FullName).ToArray();
        CollectionAssert.AreEquivalent(expected, Names());
    }

    private void AssertCanRead(int actor, int report)
    {
        LoginAs(actor);
        Open(RecordPage);
        Visible($"a[href='{RecordPage}/documenten/{report}']").Click();
        StringAssert.Contains(Visible("[aria-labelledby='note-heading']").Text, ReportContent);
    }

    private void AssertDenied(int actor, string title)
    {
        LoginAs(actor);
        Open(RecordPage);
        var page = Visible(".access-denied, main [role='alert'], #documents-heading");
        StringAssert.Contains(page.Text.ToLowerInvariant(), "geen toegang");
        var text = Browser.FindElement(By.TagName("body")).Text;
        Assert.IsFalse(text.Contains(title) || text.Contains(ReportContent) || text.Contains(Email(Patient)),
            "Het dossier toont afgeschermde gegevens.");
    }

    private void CancelAsStaff(int appointment)
    {
        LoginAs(Staff);
        Open($"/patienten/{PatientId}/afspraken");
        var card = Visible("main article, main [role='alert']");
        StringAssert.Contains(card.Text, Treatment);
        card.FindElement(By.XPath(".//button[normalize-space(.)='Annuleren']")).Click();
        Visible("dialog[open] button[type='submit']").Click();
        Wait.Until(_ => Scalar<int>(Patient, """
            SELECT COUNT(*) FROM dbo.Appointment
            WHERE AppointmentId=@id AND Status='Cancelled' AND CancelledAt IS NOT NULL AND CancelledByUserId=@staff
            """, ("@id", appointment), ("@staff", Staff)) == 1);
    }

    // Het portaal slaat ook een verslag zonder bijlage op als Document met een notitie.
    private int AddReport(string title, bool attachPdf = false) => Scalar<int>(Gp, """
        INSERT dbo.RecordItem (PatientId, Type, Title, Content, FileName, FileType, FileSizeBytes, FileContent, CreatedByUserId)
        VALUES (@patient, N'Document', @title, @note,
                CASE WHEN @attach=1 THEN @title + N'.pdf' END,
                CASE WHEN @attach=1 THEN N'application/pdf' END,
                CASE WHEN @attach=1 THEN DATALENGTH(@pdf) END,
                CASE WHEN @attach=1 THEN @pdf END, @gp);
        SELECT CONVERT(int,SCOPE_IDENTITY());
        """, ("@patient", PatientId), ("@title", title), ("@note", ReportContent),
        ("@gp", Gp), ("@attach", attachPdf), ("@pdf", Pdf(1024)));

    private string ReportContent => $"Medische notitie {Suffix}";

    // Een eigen specialisme met één specialist voorkomt afhankelijkheid van bestaande afspraken.
    private int CreateTreatment() => Scalar<int>(Staff, """
        INSERT dbo.Location (Name, Street, HouseNumber, PostalCode, City)
        VALUES (CONCAT(N'Locatie 3.3 ',@suffix), N'Teststraat', 2, N'1234AB', N'Teststad');
        DECLARE @location int = SCOPE_IDENTITY();
        INSERT dbo.LocationOpeningHours(LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed)
        SELECT @location, d.n, '08:00', '16:00', 0 FROM (VALUES (1),(2),(3),(4),(5),(6),(7)) AS d(n);
        INSERT dbo.Specialty(Name, LocationId) VALUES (CONCAT(N'Specialisme 3.3 ',@suffix), @location);
        DECLARE @specialty int = SCOPE_IDENTITY();
        INSERT dbo.SpecialistSpecialty(SpecialistId, SpecialtyId)
        SELECT SpecialistId, @specialty FROM dbo.Specialist WHERE UserId=@specialist;
        INSERT dbo.TreatmentCode(CareCode, Description, SpecialtyId, DurationQuarters, Cost)
        VALUES (CONCAT(N'T33', @suffix), @description, @specialty, 2, 10.00);
        SELECT CONVERT(int,SCOPE_IDENTITY());
        """, ("@suffix", Suffix), ("@specialist", Specialist), ("@description", Treatment));

    private int SeedReferral() => Scalar<int>(Gp, """
        INSERT dbo.Referral (PatientId, GeneralPractitionerId, CreatedAt, ExpiresAt)
        SELECT @patient, GeneralPractitionerId, dbo.GetLocalTime(), DATEADD(day,14,dbo.GetLocalTime())
        FROM dbo.GeneralPractitioner WHERE UserId=@gp;
        DECLARE @referral int = SCOPE_IDENTITY();
        INSERT dbo.ReferralTreatment (ReferralId, TreatmentCodeId, DurationQuarters, Status)
        VALUES (@referral, @code, 2, N'Open');
        SELECT CONVERT(int,SCOPE_IDENTITY());
        """, ("@patient", PatientId), ("@gp", Gp), ("@code", CreateTreatment()));

    private int SeedCompletedVisit() => Scalar<int>(Patient, """
        INSERT dbo.Appointment (PatientId, SpecialistId, SpecialtyId, StartTime, DurationQuarters, CreatedByUserId, Status)
        SELECT @patient, s.SpecialistId, t.SpecialtyId,
               DATEADD(hour,10,DATEADD(day,-7,CONVERT(datetime2,CONVERT(date,dbo.GetLocalTime())))), 2, @user, 'Completed'
        FROM dbo.Specialist s CROSS JOIN dbo.TreatmentCode t
        WHERE s.UserId=@specialist AND t.TreatmentCodeId=@code;
        DECLARE @id int = SCOPE_IDENTITY();
        INSERT dbo.AppointmentTreatment (AppointmentId, TreatmentCodeId, AddedByUserId)
        VALUES (@id, @code, @user);
        SELECT @id;
        """, ("@patient", PatientId), ("@user", Patient), ("@specialist", Specialist), ("@code", CreateTreatment()));
}
