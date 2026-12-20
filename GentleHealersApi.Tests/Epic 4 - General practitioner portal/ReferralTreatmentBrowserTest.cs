using System.Globalization;
using System.Security.Cryptography;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Support.UI;

namespace GentleHealersApi.Tests.Epic4;

public abstract class ReferralTreatmentBrowserTest
{
    protected sealed record TreatmentCode(int Id, string Code, int StandardMinutes);
    protected sealed record TreatmentDraft(string Code, int DurationMinutes, string Note);
    protected sealed record SavedTreatment(int ReferralId, int Id, string Code, int DurationMinutes, string? Note,
        string Description);
    protected sealed record PatientFixture(int Id, TestUserAccount Account);

    private static readonly By TreatmentSelector = By.Id("treatment-code");
    private static readonly By DurationSelector = By.Id("appointment-duration");
    private static readonly By NoteSelector = By.Id("specialist-notes");
    private static readonly By ReferralAlert = By.XPath("//p[@role='alert' and not(ancestor::form)]");
    private static readonly By DraftRows = By.CssSelector("tbody tr");

    private string _connectionString = null!;
    private Uri _baseUri = null!;
    private TestUserFactory _users = null!;
    private TestUserAccount _practitioner = null!;
    private int _practiceId;

    public TestContext TestContext { get; set; } = null!;
    protected IWebDriver Browser { get; private set; } = null!;
    protected PatientFixture Patient { get; private set; } = null!;
    protected IReadOnlyList<TreatmentCode> Codes { get; private set; } = [];

    private WebDriverWait Wait => new(Browser, TimeSpan.FromSeconds(8));

    [TestInitialize]
    public void SetUpReferralTest()
    {
        var configuredUrl = Environment.GetEnvironmentVariable("GENTLEHEALERS_BROWSER_TEST_URL");
        if (!Uri.TryCreate(configuredUrl, UriKind.Absolute, out var url) ||
            !url.IsLoopback || url.Scheme is not ("http" or "https"))
        {
            Assert.Inconclusive("Set GENTLEHEALERS_BROWSER_TEST_URL to a local running frontend.");
        }
        _baseUri = url!;

        var connection = new SqlConnectionStringBuilder(
            TestConfiguration.Configuration.GetConnectionString("DefaultConnection"));
        var host = connection.DataSource.Split(',')[0].Replace("tcp:", "", StringComparison.OrdinalIgnoreCase);
        if (!connection.InitialCatalog.StartsWith("TestGentleHealers", StringComparison.OrdinalIgnoreCase) ||
            host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
        {
            Assert.Inconclusive("Use a local TestGentleHealers database for the generated referral records.");
        }
        _connectionString = connection.ConnectionString;

        _practiceId = new TestPracticeFactory(_connectionString).CreatePractice().PracticeId;
        _users = new TestUserFactory(_connectionString);
        _practitioner = _users.CreateGeneralPractitioner();
        Execute(
            "INSERT INTO dbo.GeneralPractitioner (UserId, PracticeId) VALUES (@User, @Practice);",
            ("@User", _practitioner.UserId), ("@Practice", _practiceId));

        Patient = NewPatient();
        Codes = SeedTreatmentCatalog();

        var options = new ChromeOptions();
        options.AddArguments("--headless", "--window-size=1440,1000");
        Browser = new ChromeDriver(options);
        SignIn(_practitioner);
    }

    [TestCleanup]
    public void CloseReferralBrowser() => Browser?.Dispose();

    protected PatientFixture NewPatient()
    {
        var user = _users.CreateUser(RoleType.Patient, "referral_patient");
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var prefix = $"99999{RandomNumberGenerator.GetInt32(0, 1000):000}";
            var checksum = prefix.Select((digit, index) => (digit - '0') * (9 - index)).Sum() % 11;
            if (checksum == 10)
                continue;

            try
            {
                // Use the reserved Dutch test BSN range.
                var bsn = prefix + checksum.ToString(CultureInfo.InvariantCulture);
                var patientId = (int)Scalar("""
                    EXEC sys.sp_set_session_context @key=N'UserId', @value=@Practitioner;
                    INSERT INTO dbo.Patient (UserId, PracticeId, Bsn, DateOfBirth)
                    VALUES (@UserId, @PracticeId, @Bsn, DATEFROMPARTS(1990, 5, 14));
                    SELECT CONVERT(int, SCOPE_IDENTITY());
                    """, ("@Practitioner", _practitioner.UserId), ("@UserId", user.UserId),
                    ("@PracticeId", _practiceId), ("@Bsn", bsn));
                return new PatientFixture(patientId, user);
            }
            catch (SqlException error) when (error.Number == 2627 &&
                error.Message.Contains("UQ_Patient_Bsn", StringComparison.Ordinal))
            {
                // Another local test may already have used the generated test BSN.
            }
        }
        throw new InvalidOperationException("Could not assign an unused test BSN to the referral patient.");
    }

    protected void OpenReferral(PatientFixture? patient = null)
    {
        patient ??= Patient;
        Browser.Navigate().GoToUrl(new Uri(_baseUri, $"/patient/{patient.Id}/doorverwijzen"));
        try
        {
            Wait.Until(driver => driver.FindElements(By.CssSelector("#treatment-code option"))
                .Any(option => option.GetDomProperty("value") == Codes[0].Id.ToString(CultureInfo.InvariantCulture)));
        }
        catch (WebDriverTimeoutException)
        {
            Assert.Fail($"The referral page did not load the treatment catalog. Page message: {ReadAlert()}");
        }
    }

    protected IReadOnlyList<string> AvailableTreatmentCodes => Options(TreatmentSelector)
        .Where(option => !string.IsNullOrWhiteSpace(option.GetDomProperty("value")))
        .Select(option => option.Text.Split('–', 2)[0].Trim()).ToArray();

    protected IReadOnlyList<int> AvailableDurations => Options(DurationSelector)
        .Select(option => int.Parse(option.GetDomProperty("value")!, CultureInfo.InvariantCulture)).ToArray();

    protected int CurrentDuration => int.Parse(
        Browser.FindElement(DurationSelector).GetDomProperty("value")!, CultureInfo.InvariantCulture);

    protected string CurrentNote => Browser.FindElement(NoteSelector).GetDomProperty("value") ?? "";

    protected void ChooseTreatment(TreatmentCode treatment) => ChooseOption(TreatmentSelector, treatment.Id);

    protected void SetDuration(int minutes) => ChooseOption(DurationSelector, minutes);

    protected void AddTreatment(TreatmentCode treatment, int? minutes = null, string? note = null)
    {
        ChooseTreatment(treatment);
        if (minutes.HasValue)
            SetDuration(minutes.Value);
        if (note is not null)
        {
            var noteField = Browser.FindElement(NoteSelector);
            noteField.Clear();
            noteField.SendKeys(note);
        }
        SaveDraft();
    }

    protected void SaveDraft() => Browser.FindElement(By.CssSelector("form button[type='submit']")).Click();

    protected void EditDraft(TreatmentCode treatment) =>
        Browser.FindElements(DraftRows).Single(row => row.FindElement(By.CssSelector("td span")).Text == treatment.Code).Click();

    protected IReadOnlyList<TreatmentDraft> Drafts() =>
        Browser.FindElements(DraftRows).Select(row =>
        {
            var cells = row.FindElements(By.TagName("td"));
            var duration = int.Parse(cells[1].Text.Split(' ', 2)[0], CultureInfo.InvariantCulture);
            return new TreatmentDraft(cells[0].FindElement(By.TagName("span")).Text, duration,
                cells[2].GetDomAttribute("title") ?? "");
        }).ToArray();

    protected IReadOnlyList<SavedTreatment> SubmitReferral(PatientFixture? patient = null)
    {
        patient ??= Patient;
        ClickCreateAndWaitForResult();

        Assert.AreEqual("/patient/zoeken", new Uri(Browser.Url).AbsolutePath,
            $"The GP portal did not confirm the referral. Page message: {ReadAlert()}");
        Wait.Until(driver => driver.FindElements(By.CssSelector("[role='status']")).Any(element =>
            element.Displayed && element.Text.Contains("aangemaakt", StringComparison.OrdinalIgnoreCase)));

        var saved = ReadTreatments(patient.Id);
        Assert.IsNotEmpty(saved, "The referral returned to the patient list but stored no treatment rows.");
        TestContext.WriteLine($"Confirmed {saved.Count} saved referral treatment(s).");
        return saved;
    }

    protected void AssertEmptyReferralRejected()
    {
        var originalUrl = Browser.Url;
        ClickCreateAndWaitForResult();

        Assert.AreEqual(originalUrl, Browser.Url, "The form must stay open after rejecting the referral.");
        Assert.AreEqual("Voeg minimaal één behandelcode toe.", ReadReferralError(),
            "The final submission must explain that a valid treatment code is required.");
        Assert.IsEmpty(ReadTreatments(Patient.Id), "The rejected referral must not store any treatment codes.");
    }

    private void ClickCreateAndWaitForResult()
    {
        var originalUrl = Browser.Url;
        Browser.FindElement(By.XPath("//button[normalize-space()='Aanmaken']")).Click();
        try
        {
            Wait.Until(driver => driver.Url != originalUrl || ReadReferralError() is not null);
        }
        catch (WebDriverTimeoutException)
        {
            Assert.Fail("Sending the referral did not produce a confirmation or a validation message.");
        }
    }

    private string? ReadReferralError() => Browser.FindElements(ReferralAlert)
        .Where(element => element.Displayed)
        .Select(element => element.Text)
        .FirstOrDefault(message => !string.IsNullOrWhiteSpace(message));

    protected void CheckPatientBooking(SavedTreatment bookedTreatment, SavedTreatment otherTreatment)
    {
        var specialist = _users.CreateUser(RoleType.Specialist, "booking_specialist");
        var specialistId = AddSpecialist(specialist);
        Execute("""
            INSERT INTO dbo.SpecialistSpecialty (SpecialistId, SpecialtyId)
            SELECT @Specialist, c.SpecialtyId
            FROM dbo.ReferralTreatment t
            JOIN dbo.TreatmentCode c ON c.TreatmentCodeId = t.TreatmentCodeId
            WHERE t.ReferralTreatmentId = @Treatment;
            """, ("@Specialist", specialistId), ("@Treatment", bookedTreatment.Id));

        SignIn(Patient.Account);
        OpenPortalMenuLink("/patient/doorverwijzingen");
        var bookedTreatmentRow = ReferralTreatmentItem(bookedTreatment.Description);
        var otherTreatmentRow = ReferralTreatmentItem(otherTreatment.Description);
        var treatmentRow = Wait.Until(driver => driver.FindElements(bookedTreatmentRow)
            .FirstOrDefault(row => row.Displayed));
        Assert.IsTrue(Browser.FindElements(otherTreatmentRow).Any(row => row.Displayed),
            "The patient must be able to choose between the two referral treatments.");
        treatmentRow.FindElement(By.CssSelector("button[aria-label^='Inplannen,']")).Click();

        var schedule = new PatientAppointmentSchedulePage(Browser);
        schedule.WaitForSpecialists();
        schedule.SelectSpecialist(specialistId.ToString(CultureInfo.InvariantCulture));
        var slots = schedule.WaitForSlots();
        if (slots.Count == 0)
        {
            schedule.AdvanceToNextWeek();
            slots = schedule.WaitForSlots();
        }
        Assert.IsNotEmpty(slots, "The test specialist needs an available appointment slot.");
        var slot = slots[0];
        schedule.SelectSlot(slot.Date, slot.StartTime);
        schedule.SubmitBookingAndAcceptPrivacy();

        var bookingWait = Wait;
        // The confirmation and referral rows can be replaced while the booking result is rendered.
        bookingWait.IgnoreExceptionTypes(typeof(StaleElementReferenceException));
        bookingWait.Until(driver => driver.FindElements(By.CssSelector("[role='status']")).Any(element =>
            element.Displayed && element.Text.Contains("De afspraak is ingepland", StringComparison.Ordinal)));

        Assert.AreEqual(1, CountActiveAppointments(bookedTreatment.Id),
            "The patient must get exactly one appointment for the selected treatment.");
        Assert.AreEqual(0, CountActiveAppointments(otherTreatment.Id), "The other treatment must remain unbooked.");
        bookingWait.Until(driver => driver.FindElements(bookedTreatmentRow).Count == 0 &&
            driver.FindElements(otherTreatmentRow).Any(row => row.Displayed));
    }

    protected void CheckSpecialistNote(SavedTreatment treatment, string? note)
    {
        var specialist = _users.CreateUser(RoleType.Specialist, "referral_specialist");
        var specialistId = AddSpecialist(specialist);

        // The specialist agenda opens on today's schedule.
        var startTime = DateTime.Today.AddHours(10);
        Execute("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;

            INSERT INTO dbo.Appointment
                (ReferralTreatmentId, PatientId, SpecialistId, SpecialtyId, StartTime, DurationQuarters, CreatedByUserId)
            SELECT t.ReferralTreatmentId, @Patient, @Specialist, c.SpecialtyId, @Start, t.DurationQuarters, @Creator
            FROM dbo.ReferralTreatment AS t
            JOIN dbo.TreatmentCode AS c ON c.TreatmentCodeId = t.TreatmentCodeId
            WHERE t.ReferralTreatmentId = @Treatment;

            -- A normal booking grants the selected specialist access on behalf of the patient.
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@PatientUser;
            INSERT INTO dbo.RecordAccess (PatientId, UserId, GrantedVia)
            VALUES (@Patient, @SpecialistUser, N'Patient');

            COMMIT TRANSACTION;
            """,
            ("@Treatment", treatment.Id), ("@Patient", Patient.Id), ("@Specialist", specialistId),
            ("@PatientUser", Patient.Account.UserId), ("@SpecialistUser", specialist.UserId),
            ("@Start", startTime), ("@Creator", _practitioner.UserId));
        SignIn(specialist);
        OpenPortalMenuLink("/specialist/agenda");

        var patientName = $"{Patient.Account.FirstName} {Patient.Account.LastName}";
        var startTimeLabel = startTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        var patientField = By.XPath(".//dt[normalize-space(.)='Patiënt:']/following-sibling::dd[1]");
        var card = Wait.Until(driver => driver.FindElements(By.CssSelector("#day-panel article"))
            .SingleOrDefault(element => element.Displayed &&
                element.FindElements(patientField).Any(name => name.Text == patientName) &&
                element.FindElement(By.TagName("h3")).Text.StartsWith(startTimeLabel, StringComparison.Ordinal)));

        var noteDetails = card.FindElements(
            By.XPath(".//details[summary[normalize-space()='Toelichting van de huisarts']]")).SingleOrDefault();
        if (note is null)
        {
            Assert.IsNull(noteDetails, "The specialist must see no note section for an omitted note.");
            return;
        }

        Assert.IsNotNull(noteDetails, "The specialist must see the note section on this appointment.");
        noteDetails.FindElement(By.TagName("summary")).Click();
        var displayedNote = Wait.Until(_ => noteDetails.FindElements(By.TagName("p"))
            .FirstOrDefault(element => element.Displayed));
        Assert.AreEqual(note.ReplaceLineEndings("\n"), displayedNote.GetDomProperty("textContent")?.ReplaceLineEndings("\n"),
            "The appointment must show the exact note including its line breaks.");
        Assert.IsEmpty(displayedNote.FindElements(By.TagName("script")), "Note markup must remain plain text.");
    }

    private void OpenPortalMenuLink(string path)
    {
        Browser.FindElement(By.CssSelector("button[aria-controls='navigation-drawer']")).Click();
        var selector = By.CssSelector($"#navigation-drawer a[href='{path}']");
        var menuLink = Wait.Until(driver => driver.FindElements(selector).FirstOrDefault());
        if (!menuLink.Displayed)
            menuLink.FindElements(By.XPath("./ancestor::details[1]/summary")).FirstOrDefault()?.Click();

        var link = Wait.Until(driver => driver.FindElements(selector)
            .FirstOrDefault(element => element.Displayed));
        link.Click();
    }

    private static By ReferralTreatmentItem(string description) =>
        By.XPath($"//tbody/tr[td[normalize-space()='{description}']]");

    private int AddSpecialist(TestUserAccount specialist) => (int)Scalar(
        "INSERT INTO dbo.Specialist (UserId) OUTPUT INSERTED.SpecialistId VALUES (@UserId);",
        ("@UserId", specialist.UserId));

    private IReadOnlyList<TreatmentCode> SeedTreatmentCatalog()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var usesSpecialtyLocation = (int)Scalar(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.Specialty', N'LocationId') IS NOT NULL THEN 1 ELSE 0 END;") == 1;
        var insertSpecialty = usesSpecialtyLocation
            ? "INSERT INTO dbo.Specialty (Name, LocationId) OUTPUT INSERTED.SpecialtyId VALUES (@Name, 1);"
            : "INSERT INTO dbo.Specialty (Name) OUTPUT INSERTED.SpecialtyId VALUES (@Name);";
        var specialtyId = (int)Scalar(insertSpecialty, ("@Name", $"Referral test {suffix}"));
        return new[] { 30, 45, 30 }.Select((duration, index) =>
        {
            var code = $"E4-{suffix}-{index + 1}";
            var id = (int)Scalar("""
                INSERT INTO dbo.TreatmentCode (CareCode, Description, SpecialtyId, DurationQuarters, Cost, IsActive)
                OUTPUT INSERTED.TreatmentCodeId
                VALUES (@Code, @Description, @Specialty, @Duration, 1, 1);
                """, ("@Code", code), ("@Description", $"Referral test treatment {index + 1}"),
                ("@Specialty", specialtyId), ("@Duration", duration / 15));
            return new TreatmentCode(id, code, duration);
        }).ToArray();
    }

    private IReadOnlyList<SavedTreatment> ReadTreatments(int patientId)
    {
        using var connection = OpenConnection();
        using var command = CreateCommand(connection, """
            SELECT r.ReferralId, t.ReferralTreatmentId, c.CareCode, 15 * t.DurationQuarters, t.Note, c.Description
            FROM dbo.Referral r
            JOIN dbo.ReferralTreatment t ON t.ReferralId = r.ReferralId
            JOIN dbo.TreatmentCode c ON c.TreatmentCodeId = t.TreatmentCodeId
            WHERE r.PatientId = @PatientId
            ORDER BY r.ReferralId, t.ReferralTreatmentId;
            """, [("@PatientId", patientId)]);
        using var results = command.ExecuteReader();
        var saved = new List<SavedTreatment>();
        while (results.Read())
        {
            saved.Add(new SavedTreatment(results.GetInt32(0), results.GetInt32(1), results.GetString(2),
                results.GetInt32(3), results.IsDBNull(4) ? null : results.GetString(4), results.GetString(5)));
        }
        return saved;
    }

    private int CountActiveAppointments(int treatmentId) => (int)Scalar("""
        SELECT COUNT(*) FROM dbo.Appointment
        WHERE ReferralTreatmentId = @TreatmentId AND PatientId = @PatientId AND CancelledAt IS NULL;
        """, ("@TreatmentId", treatmentId), ("@PatientId", Patient.Id));

    private void SignIn(TestUserAccount account)
    {
        // Each role starts with an empty portal session in this test browser.
        Browser.Navigate().GoToUrl(_baseUri);
        ((IJavaScriptExecutor)Browser).ExecuteScript("window.localStorage.clear();");
        Browser.Navigate().GoToUrl(new Uri(_baseUri, "/login"));
        var login = new LoginPage(Browser);
        login.Login(account.Email, account.Password);
        Assert.IsFalse(login.HasErrorMessage(), $"The {account.Role} test account could not sign in.");
        Wait.Until(driver => new Uri(driver.Url).AbsolutePath == "/" &&
            driver.FindElements(By.Id("page-title")).Any(heading => heading.Displayed));
    }

    private string ReadAlert() => Browser.FindElements(By.CssSelector("[role='alert']"))
        .Where(element => element.Displayed).Select(element => element.Text).FirstOrDefault() ?? "no alert";

    private IReadOnlyList<IWebElement> Options(By selector) =>
        Browser.FindElement(selector).FindElements(By.TagName("option"));

    private void ChooseOption(By selector, int value) => Options(selector)
        .Single(option => option.GetDomProperty("value") == value.ToString(CultureInfo.InvariantCulture)).Click();

    private SqlConnection OpenConnection()
    {
        var connection = new SqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void Execute(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = OpenConnection();
        using var command = CreateCommand(connection, sql, parameters);
        command.ExecuteNonQuery();
    }

    private object Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = OpenConnection();
        using var command = CreateCommand(connection, sql, parameters);
        return command.ExecuteScalar() ?? throw new InvalidOperationException("The test database returned no result.");
    }

    private static SqlCommand CreateCommand(SqlConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }
}
