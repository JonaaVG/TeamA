using System.Globalization;
using GentleHealersApi.Tests.TestData.Factories;
using Microsoft.Data.SqlClient;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("US2.4")]
public sealed class US_2_4_AppointmentChangesTests : StorySeleniumTestBase
{
    private const string PatientAppointments = "/patient/afspraken";
    private const string ReferralOverview = "/patient/doorverwijzingen";
    private const string FixturePassword = "AppointmentScenario!46";
    private const string Planned = "Not completed";
    private static readonly Lazy<string> PasswordHash = new(() => BCrypt.Net.BCrypt.HashPassword(FixturePassword));
    private static readonly By CancelButton = By.XPath(".//button[normalize-space(.)='Annuleren']");

    // Checks that cancelling more than 48 hours ahead frees the slot and makes the treatment available to book again.
    [TestMethod]
    public void TC_2_4_1_01_TimelyCancellationFreesSlotAndReopensTreatment()
    {
        var scenario = CreateScenario();
        SignInAsPatient(scenario);
        Assert.AreEqual(1, OccupiedSlots(scenario, scenario.StartTime));

        Cancel(scenario);
        AssertCancelled(scenario);
        Assert.AreEqual(0, OccupiedSlots(scenario, scenario.StartTime), "The specialist's original time slot is still occupied.");
        AssertBookableReferral(scenario);
    }

    // Checks that timely rescheduling books the selected slot and frees the original slot.
    [TestMethod]
    public void TC_2_4_2_01_TimelyReschedulingMovesAppointmentAndFreesOldSlot()
    {
        var scenario = CreateScenario();
        SignInAsPatient(scenario);
        var replacement = scenario.StartTime.AddDays(1);
        Assert.AreEqual(0, OccupiedSlots(scenario, replacement), "The replacement time slot must start available.");

        Card(scenario).FindElement(By.CssSelector("a[href$='/verzetten']")).Click();
        SelectSlot(replacement, scenario.Today);
        Visible(By.XPath("//button[normalize-space(.)='Afspraak verzetten' and @aria-disabled='false']")).Click();

        Wait.Until(_ => ReadAppointment(scenario).StartTime == replacement);
        Open(PatientAppointments);
        Assert.IsTrue(Card(scenario).Text.Contains(replacement.ToString("HH:mm", CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.AreEqual(Planned, ReadAppointment(scenario).Status);
        Assert.AreEqual(0, OccupiedSlots(scenario, scenario.StartTime), "The original time slot still blocks the specialist.");
        Assert.AreEqual(1, OccupiedSlots(scenario, replacement), "The specialist's new time slot must contain exactly one active appointment.");
    }

    // Checks that cancellation within 48 hours is blocked and shows a warning about the no-show charge.
    [TestMethod]
    public void TC_2_4_3_01_CancellationWithin48HoursIsBlockedAndWarnsAboutFee()
    {
        var scenario = CreateScenario();
        SignInAsPatient(scenario);
        Card(scenario).FindElement(CancelButton).Click();
        var confirm = Visible(By.CssSelector("dialog[open] button[type='submit']"));

        // Simulate crossing the deadline while the patient has the confirmation dialog open.
        var lateStart = scenario.StartTime.AddDays(-2);
        using (var connection = OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                EXEC sys.sp_set_session_context @key = N'UserId', @value = @patientUser;
                UPDATE dbo.Appointment SET StartTime = @lateStart
                WHERE AppointmentId = @appointment AND PatientId = @patient;
                """;
            command.Parameters.AddWithValue("@patientUser", scenario.PatientUserId);
            command.Parameters.AddWithValue("@appointment", scenario.AppointmentId);
            command.Parameters.AddWithValue("@patient", scenario.PatientId);
            command.Parameters.AddWithValue("@lateStart", lateStart);
            command.ExecuteNonQuery();
        }
        Assert.AreEqual((Planned, lateStart), ReadAppointment(scenario));
        confirm.Click();
        AssertNotice(Visible(By.CssSelector("dialog[open] [role='alert']")).Text);
        Assert.AreEqual((Planned, lateStart), ReadAppointment(scenario), "A stale dialog must not cancel the appointment.");

        Open(PatientAppointments);
        Assert.IsFalse(Card(scenario).FindElements(CancelButton).Any(button => button.Displayed),
            "The cancel button must be hidden inside the notice period.");
    }

    // Checks that rescheduling within 48 hours keeps the original slot and shows a warning about the no-show charge.
    [TestMethod]
    public void TC_2_4_3_02_ReschedulingWithin48HoursIsBlockedAndWarnsAboutFee()
    {
        var scenario = CreateScenario(hoursUntilAppointment: 24);
        SignInAsPatient(scenario);
        Assert.IsFalse(Card(scenario).FindElements(By.CssSelector("a[href$='/verzetten']")).Any(link => link.Displayed),
            "The reschedule link must be hidden inside the notice period.");

        // A saved link must still show the warning and must not offer replacement slots.
        Open($"{PatientAppointments}/{scenario.AppointmentId}/verzetten");
        AssertNotice(Visible(By.CssSelector("main [role='alert']")).Text);
        Assert.AreEqual(0, Browser.FindElements(By.CssSelector("[role='option']")).Count, "Blocked appointments must not offer a new slot.");
        Assert.AreEqual((Planned, scenario.StartTime), ReadAppointment(scenario), "The appointment must remain on the initial time slot.");
    }

    // Checks that cancelling the only appointment automatically revokes the specialist's record access.
    [TestMethod]
    public void TC_2_4_4_01_FirstCancellationAutomaticallyRevokesRecordAccess()
    {
        var scenario = CreateScenario();
        Assert.AreEqual(1, ActiveRecordGrants(scenario));
        SignInAsPatient(scenario);

        Cancel(scenario, expectsChoice: false);

        AssertCancelled(scenario);
        Assert.AreEqual(0, ActiveRecordGrants(scenario), "The original specialist's record access remains active.");
    }

    // Checks that the specialist keeps record access when the patient chooses to retain it after a previous visit.
    [TestMethod]
    public void TC_2_4_4_02_CancellationAfterPreviousVisitKeepsAccessByDefault()
    {
        var scenario = CreateScenario(priorCompletedAppointment: true);
        Assert.AreEqual(1, ActiveRecordGrants(scenario));
        SignInAsPatient(scenario);

        Cancel(scenario, expectsChoice: true);

        AssertCancelled(scenario);
        Assert.AreEqual(1, ActiveRecordGrants(scenario), "The patient chose to retain the specialist's access.");
    }

    // Checks that the specialist loses record access when the patient explicitly revokes it after a previous visit.
    [TestMethod]
    public void TC_2_4_4_03_CancellationAfterPreviousVisitRevokesAccessOnRequest()
    {
        var scenario = CreateScenario(priorCompletedAppointment: true);
        Assert.AreEqual(1, ActiveRecordGrants(scenario));
        SignInAsPatient(scenario);

        Cancel(scenario, expectsChoice: true, revokeAccess: true);

        AssertCancelled(scenario);
        Assert.AreEqual(0, ActiveRecordGrants(scenario), "The patient explicitly revoked the specialist's access.");
    }

    // Checks that patient and hospital cancellations both reopen the treatment within the two-month referral limit.
    [TestMethod]
    public void TC_2_4_5_01_PatientAndHospitalCancellationsReopenTreatmentWithinTwoMonths()
    {
        var hospital = CreateScenario(referralDaysOld: 30);
        Login(hospital.StaffEmail, FixturePassword);
        Open($"/patienten/{hospital.PatientId}/afspraken");
        Cancel(hospital);
        AssertCancelled(hospital);
        Login(hospital.PatientEmail, FixturePassword);
        AssertBookableReferral(hospital);
        Assert.AreEqual(1, ExpiryIsCapped(hospital));

        var patient = CreateScenario(referralDaysOld: 30);
        SignInAsPatient(patient);
        Cancel(patient);
        AssertCancelled(patient);
        AssertBookableReferral(patient);
        Assert.AreEqual(1, ExpiryIsCapped(patient));
    }

    // Checks that repeated booking and cancellation cannot extend the referral beyond two months from its creation.
    [TestMethod]
    public void TC_2_4_5_02_RepeatedBookingCannotExtendReferralBeyondAbsoluteLimit()
    {
        var beforeLimit = CreateScenario(daysUntilReferralLimit: 1, hasEarlierCancellation: true);
        SignInAsPatient(beforeLimit);
        Cancel(beforeLimit);
        AssertCancelled(beforeLimit);
        Assert.AreEqual(1, ExpiryIsCapped(beforeLimit), "The new validity period must end within two months of referral creation.");
        AssertBookableReferral(beforeLimit);

        var afterLimit = CreateScenario(daysUntilReferralLimit: -1, hasEarlierCancellation: true);
        SignInAsPatient(afterLimit);
        Cancel(afterLimit);
        AssertCancelled(afterLimit);
        Assert.AreNotEqual("Open", ReferralStatus(afterLimit), "Cancellation reopened a treatment after its absolute expiry.");
        Open(ReferralOverview);
        Visible(By.XPath("//tbody/tr[td/button] | //tbody/tr/td[@role='status' and contains(., 'geen openstaande')]"));
        Assert.IsFalse(Browser.FindElements(By.CssSelector("tbody tr")).Any(row => row.Text.Contains(afterLimit.Description, StringComparison.Ordinal)));
    }

    private void SignInAsPatient(Scenario scenario)
    {
        Login(scenario.PatientEmail, FixturePassword);
        Open(PatientAppointments);
        Card(scenario);
    }

    private IWebElement Visible(By locator) =>
        Wait.Until(driver => driver.FindElements(locator).FirstOrDefault(element => element.Displayed))!;

    private IWebElement Card(Scenario scenario) =>
        Visible(By.XPath($"//main//article[.//li[normalize-space(.)='{scenario.Description}']]"));

    private void Cancel(Scenario scenario, bool? expectsChoice = null, bool revokeAccess = false)
    {
        Card(scenario).FindElement(CancelButton).Click();
        var dialog = Visible(By.CssSelector("dialog[open]"));
        if (expectsChoice is not null)
        {
            var choice = dialog.FindElements(By.CssSelector("input[type='checkbox']")).SingleOrDefault();
            Assert.AreEqual(expectsChoice.Value, choice is not null, "Incorrect record-access choice in the confirmation dialog.");
            if (choice is not null && revokeAccess) choice.Click();
        }

        dialog.FindElement(By.CssSelector("button[type='submit']")).Click();
        var result = Wait.Until(driver =>
        {
            var openDialog = driver.FindElements(By.CssSelector("dialog[open]")).FirstOrDefault();
            if (openDialog is null) return "closed";
            return openDialog.FindElements(By.CssSelector("[role='alert']"))
                .FirstOrDefault(element => element.Displayed && element.Text.Length > 0)?.Text;
        });
        Assert.AreEqual("closed", result, $"The application rejected the cancellation: {result}");
    }

    private void SelectSlot(DateTime slot, DateTime today)
    {
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        if (slot.Date >= today.Date.AddDays(7 - daysSinceMonday))
        {
            Visible(By.CssSelector("button[aria-label='Volgende week bekijken']:enabled")).Click();
        }

        var day = slot.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var time = slot.ToString("HH:mm", CultureInfo.InvariantCulture);
        var slotButton = By.XPath($"//section[starts-with(@aria-labelledby, 'day-{day}')]//button[@role='option' and normalize-space(.)='{time}']");
        Wait.Message = $"The reschedule calendar did not offer the seeded free slot ({day} at {time}).";
        Visible(slotButton).Click();
        Wait.Message = string.Empty;
    }

    private static void AssertNotice(string text)
    {
        StringAssert.Contains(text, "48 uur", "The patient must be told about the 48-hour cutoff.");
        StringAssert.Contains(text, "rekening", "The patient must be warned about the no-show charge.");
    }

    private void AssertCancelled(Scenario scenario) =>
        Assert.AreEqual("Cancelled", ReadAppointment(scenario).Status, "The cancelled appointment must be saved with the cancelled status.");

    private void AssertBookableReferral(Scenario scenario)
    {
        Assert.AreEqual("Open", ReferralStatus(scenario), "The cancelled appointment did not reopen its referral treatment.");
        var valid = Convert.ToInt32(ReadReferralData(scenario, """
            SELECT CASE WHEN ExpiresAt > dbo.GetLocalTime() THEN 1 ELSE 0 END
            FROM dbo.Referral WHERE ReferralId = @referral;
            """));
        Assert.AreEqual(1, valid, "The treatment was reopened, but its referral is still expired and cannot be booked.");
        Open(ReferralOverview);
        var row = Visible(By.XPath($"//tbody/tr[td[normalize-space(.)='{scenario.Description}']]"));
        Assert.IsTrue(row.FindElements(By.CssSelector("button")).Any(button => button.Displayed && button.Enabled),
            "The reopened referral treatment must offer a new booking.");
    }

    private (string Status, DateTime StartTime) ReadAppointment(Scenario scenario)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status, StartTime FROM dbo.Appointment WHERE AppointmentId = @appointment;";
        command.Parameters.AddWithValue("@appointment", scenario.AppointmentId);
        using var record = command.ExecuteReader();
        Assert.IsTrue(record.Read(), "The originally booked appointment is missing.");
        return (record.GetString(0), record.GetDateTime(1));
    }

    private int OccupiedSlots(Scenario scenario, DateTime start)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM dbo.Appointment
            WHERE SpecialistId = @specialist AND CancelledAt IS NULL AND StartTime < @end AND EndTime > @start;
            """;
        command.Parameters.AddWithValue("@specialist", scenario.SpecialistId);
        command.Parameters.AddWithValue("@start", start);
        command.Parameters.AddWithValue("@end", start.AddMinutes(30));
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private int ActiveRecordGrants(Scenario scenario) => Convert.ToInt32(ReadReferralData(scenario, """
        SELECT COUNT(*) FROM dbo.RecordAccess
        WHERE PatientId = @patient AND UserId = @specialistUser AND RevokedAt IS NULL;
        """));

    private string? ReferralStatus(Scenario scenario) => (string?)ReadReferralData(scenario, """
        SELECT Status FROM dbo.ReferralTreatment WHERE ReferralTreatmentId = @treatment;
        """);

    private int ExpiryIsCapped(Scenario scenario) => Convert.ToInt32(ReadReferralData(scenario, """
        SELECT CASE WHEN ExpiresAt <= DATEADD(MONTH, 2, CreatedAt) THEN 1 ELSE 0 END
        FROM dbo.Referral WHERE ReferralId = @referral;
        """));

    private object? ReadReferralData(Scenario scenario, string sql)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @patientUser;
            """ + "\n" + sql;
        command.Parameters.AddWithValue("@patientUser", scenario.PatientUserId);
        command.Parameters.AddWithValue("@patient", scenario.PatientId);
        command.Parameters.AddWithValue("@specialistUser", scenario.SpecialistUserId);
        command.Parameters.AddWithValue("@treatment", scenario.ReferralTreatmentId);
        command.Parameters.AddWithValue("@referral", scenario.ReferralId);
        return command.ExecuteScalar();
    }

    private Scenario CreateScenario(
        int hoursUntilAppointment = 72,
        int referralDaysOld = 7,
        bool priorCompletedAppointment = false,
        int? daysUntilReferralLimit = null,
        bool hasEarlierCancellation = false)
    {
        using var connection = OpenConnection();
        var suffix = RandomSuffix();
        var patientEmail = $"patient-24-{suffix}@example.test";
        var staffEmail = $"staff-24-{suffix}@example.test";
        var description = $"Testbehandeling 2.4 {suffix}";

        using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;

            INSERT dbo.AppUser (RoleId, Email, PasswordHash, FirstName, LastName, Status)
            SELECT RoleId, @staffEmail, @password, N'Test', N'Baliemedewerker', N'Active'
            FROM dbo.Role WHERE Name = N'AdministrativeStaff';
            DECLARE @staffUser int = CONVERT(int, SCOPE_IDENTITY());
            IF @staffUser IS NULL THROW 51000, 'AdministrativeStaff role missing', 1;

            INSERT dbo.AppUser (RoleId, Email, PasswordHash, FirstName, LastName, Status)
            SELECT RoleId, @patientEmail, @password, N'Test', N'Patiënt', N'Active'
            FROM dbo.Role WHERE Name = N'Patient';
            DECLARE @patientUser int = CONVERT(int, SCOPE_IDENTITY());

            INSERT dbo.AppUser (RoleId, Email, FirstName, LastName, Status)
            SELECT RoleId, CONCAT(N'specialist-24-', @suffix, N'@example.test'), N'Test', @suffix, N'Active'
            FROM dbo.Role WHERE Name = N'Specialist';
            DECLARE @specialistUser int = CONVERT(int, SCOPE_IDENTITY());

            INSERT dbo.AppUser (RoleId, Email, FirstName, LastName, Status)
            SELECT RoleId, CONCAT(N'gp-24-', @suffix, N'@example.test'), N'Test', N'Huisarts', N'Active'
            FROM dbo.Role WHERE Name = N'GeneralPractitioner';
            DECLARE @gpUser int = CONVERT(int, SCOPE_IDENTITY());
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @staffUser;

            INSERT dbo.GeneralPractitionerPractice(PracticeName, Email, Street, HouseNumber, PostalCode, City)
            VALUES (CONCAT(N'Testpraktijk 2.4 ', @suffix), CONCAT(N'practice-24-', @suffix, N'@example.test'),
                    N'Teststraat', 1, N'1234AB', N'Teststad');
            DECLARE @practice int = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.GeneralPractitioner(UserId, PracticeId) VALUES (@gpUser, @practice);
            DECLARE @gp int = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.Patient(UserId, PracticeId, Bsn, DateOfBirth) VALUES (@patientUser, @practice, @bsn, '19900514');
            DECLARE @patient int = CONVERT(int, SCOPE_IDENTITY());

            INSERT dbo.Location (Name, Street, HouseNumber, PostalCode, City)
            VALUES (CONCAT(N'Testlocatie 2.4 ', @suffix), N'Teststraat', 2, N'1234AB', N'Teststad');
            DECLARE @location int = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.LocationOpeningHours(LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed)
            SELECT @location, d.DayOfWeek, '00:00', '23:59', 0
            FROM (VALUES (1), (2), (3), (4), (5), (6), (7)) AS d(DayOfWeek);

            INSERT dbo.Specialty(Name, LocationId) VALUES (CONCAT(N'Testspecialisme 2.4 ', @suffix), @location);
            DECLARE @specialty int = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.Specialist(UserId) VALUES (@specialistUser);
            DECLARE @specialist int = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.SpecialistSpecialty(SpecialistId, SpecialtyId) VALUES (@specialist, @specialty);
            INSERT dbo.TreatmentCode(CareCode, Description, SpecialtyId, DurationQuarters, Cost)
            VALUES (CONCAT(N'T24', @suffix), @description, @specialty, 2, 10.00);
            DECLARE @code int = CONVERT(int, SCOPE_IDENTITY());

            DECLARE @now datetime2 = dbo.GetLocalTime();
            DECLARE @starts datetime2 = DATEADD(HOUR, DATEDIFF(HOUR, '20000101', @now) + @hours, '20000101');
            DECLARE @created datetime2 = CASE WHEN @daysToCap IS NULL THEN DATEADD(DAY, -@daysOld, @now)
                ELSE DATEADD(DAY, @daysToCap, DATEADD(MONTH, -2, @now)) END;
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @gpUser;
            INSERT dbo.Referral(PatientId, GeneralPractitionerId, CreatedAt, ExpiresAt)
            VALUES (@patient, @gp, @created, DATEADD(DAY, 14, @created));
            DECLARE @referral int = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.ReferralTreatment(ReferralId, TreatmentCodeId, DurationQuarters, Status)
            VALUES (@referral, @code, 2, N'Scheduled');
            DECLARE @treatment int = CONVERT(int, SCOPE_IDENTITY());

            EXEC sys.sp_set_session_context @key = N'UserId', @value = @patientUser;
            INSERT dbo.RecordAccess(PatientId, UserId, GrantedVia) VALUES (@patient, @specialistUser, N'Patient');

            IF @priorCompleted = 1
                INSERT dbo.Appointment(PatientId, SpecialistId, SpecialtyId, StartTime, DurationQuarters, CreatedByUserId, Status)
                VALUES (@patient, @specialist, @specialty, DATEADD(DAY, -14, @starts), 2, @patientUser, N'Completed');

            IF @earlierCancellation = 1
                INSERT dbo.Appointment(ReferralTreatmentId, PatientId, SpecialistId, SpecialtyId, StartTime,
                    DurationQuarters, CreatedByUserId, Status, CancelledAt, CancelledByUserId)
                VALUES (@treatment, @patient, @specialist, @specialty, DATEADD(DAY, -20, @starts),
                    2, @patientUser, N'Cancelled', DATEADD(DAY, -24, @starts), @patientUser);

            INSERT dbo.Appointment(ReferralTreatmentId, PatientId, SpecialistId, SpecialtyId, StartTime, DurationQuarters, CreatedByUserId)
            VALUES (@treatment, @patient, @specialist, @specialty, @starts, 2, @patientUser);
            DECLARE @appointment int = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.AppointmentTreatment(AppointmentId, TreatmentCodeId, AddedByUserId)
            VALUES (@appointment, @code, @patientUser);

            COMMIT TRANSACTION;
            SELECT @appointment, @patient, @patientUser, @specialist, @specialistUser, @referral, @treatment, @starts, @now;
            """;
        command.Parameters.AddWithValue("@staffEmail", staffEmail);
        command.Parameters.AddWithValue("@patientEmail", patientEmail);
        command.Parameters.AddWithValue("@password", PasswordHash.Value);
        command.Parameters.AddWithValue("@bsn", TestPatientFactory.GenerateValidBsn());
        command.Parameters.AddWithValue("@suffix", suffix);
        command.Parameters.AddWithValue("@description", description);
        command.Parameters.AddWithValue("@hours", hoursUntilAppointment);
        command.Parameters.AddWithValue("@daysOld", referralDaysOld);
        command.Parameters.Add("@daysToCap", System.Data.SqlDbType.Int).Value = (object?)daysUntilReferralLimit ?? DBNull.Value;
        command.Parameters.AddWithValue("@priorCompleted", priorCompletedAppointment);
        command.Parameters.AddWithValue("@earlierCancellation", hasEarlierCancellation);
        using var result = command.ExecuteReader();
        Assert.IsTrue(result.Read(), "The test appointment could not be seeded.");
        return new Scenario(result.GetInt32(0), result.GetInt32(1), result.GetInt32(2), result.GetInt32(3),
            result.GetInt32(4), result.GetInt32(5), result.GetInt32(6), result.GetDateTime(7), result.GetDateTime(8).Date,
            patientEmail, staffEmail, description);
    }

    private sealed record Scenario(
        int AppointmentId,
        int PatientId,
        int PatientUserId,
        int SpecialistId,
        int SpecialistUserId,
        int ReferralId,
        int ReferralTreatmentId,
        DateTime StartTime,
        DateTime Today,
        string PatientEmail,
        string StaffEmail,
        string Description);
}
