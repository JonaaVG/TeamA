using System.Data;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
[TestCategory("Word-Inloglogging")]
public sealed class US_1_5_LoginAuditTests : StorySeleniumTestBase
{
    private const string IncorrectPassword = "US15-Synthetic-Wrong!";

    // Checks that a wrong password for a known account is logged with its user ID.
    [TestMethod]
    [TestCategory("TC-1.5.1-01")]
    public void TC_1_5_1_01_KnownFailedLoginIsLogged()
    {
        var administrator = CreateUser(RoleType.SystemAdministrator);
        var account = CreateUser(RoleType.Patient);
        var before = ReadAuditWindow(administrator.UserId);

        AttemptLogin(account.Email, IncorrectPassword, expectSuccess: false);

        RequireLoginEntry(administrator.UserId, before, account.Email, account.UserId, "LoginFailed");
    }

    // Checks that a failed login for an unknown email has no associated user ID.
    [TestMethod]
    [TestCategory("TC-1.5.1-02")]
    public void TC_1_5_1_02_UnknownFailedLoginIsLogged()
    {
        var administrator = CreateUser(RoleType.SystemAdministrator);
        var email = $"unknown-us15-{RandomSuffix()}@example.invalid";
        var before = ReadAuditWindow(administrator.UserId);

        AttemptLogin(email, IncorrectPassword, expectSuccess: false);

        RequireLoginEntry(administrator.UserId, before, email, userId: null, outcome: "LoginFailed");
    }

    // Checks that successful login is logged with a timestamp, outcome and user ID.
    [TestMethod]
    [TestCategory("TC-1.5.2-01")]
    public void TC_1_5_2_01_SuccessfulLoginIsLogged()
    {
        var administrator = CreateUser(RoleType.SystemAdministrator);
        var account = CreateUser(RoleType.Patient);
        var before = ReadAuditWindow(administrator.UserId);

        AttemptLogin(account.Email, account.Password, expectSuccess: true);

        RequireLoginEntry(administrator.UserId, before, account.Email, account.UserId, "Login");
    }

    // Checks that neither a successful nor a failed login stores the submitted password in the audit entry.
    [TestMethod]
    [TestCategory("TC-1.5.3-01")]
    public void TC_1_5_3_01_LoginAuditEntriesExcludePasswords()
    {
        var administrator = CreateUser(RoleType.SystemAdministrator);
        var account = CreateUser(RoleType.Patient);
        var beforeFailure = ReadAuditWindow(administrator.UserId);

        AttemptLogin(account.Email, IncorrectPassword, expectSuccess: false);

        var failed = RequireLoginEntry(administrator.UserId, beforeFailure, account.Email, account.UserId, "LoginFailed");
        var beforeSuccess = ReadAuditWindow(administrator.UserId);
        AttemptLogin(account.Email, account.Password, expectSuccess: true);
        var succeeded = RequireLoginEntry(administrator.UserId, beforeSuccess, account.Email, account.UserId, "Login");

        foreach (var entry in new[] { failed, succeeded })
        {
            foreach (var text in new[] { entry.EnteredUsername, entry.Entity, entry.Details })
            {
                Assert.IsFalse(text?.Contains(IncorrectPassword, StringComparison.Ordinal) == true,
                    "The rejected synthetic password must not appear in the audit entry.");
                Assert.IsFalse(text?.Contains(account.Password, StringComparison.Ordinal) == true,
                    "The valid synthetic password must not appear in the audit entry.");
            }
        }
    }

    // Checks that an existing log entry stays unchanged and cannot be managed via the patient portal.
    [TestMethod]
    [TestCategory("TC-1.5.3-02")]
    public void TC_1_5_3_02_RegularUserCannotModifyAuditEntries()
    {
        var administrator = CreateUser(RoleType.SystemAdministrator);
        var patient = CreateUser(RoleType.Patient);
        using var connection = OpenConnection();
        // A pre-existing entry is the starting condition of this case, not evidence that login writes one.
        using var seed = new SqlCommand("""
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @observer;
            INSERT dbo.AuditLog (UserId, ActionType, EnteredUsername) VALUES (@patient, N'Login', @email);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, connection);
        seed.Parameters.Add("@observer", SqlDbType.Int).Value = administrator.UserId;
        seed.Parameters.Add("@patient", SqlDbType.Int).Value = patient.UserId;
        seed.Parameters.Add("@email", SqlDbType.NVarChar, 256).Value = patient.Email;
        var id = Convert.ToInt64(seed.ExecuteScalar());
        var before = ReadEntry(connection, administrator.UserId, id);
        Assert.IsNotNull(before);

        AttemptLogin(patient.Email, patient.Password, expectSuccess: true);
        Wait.Until(d => d.FindElement(By.CssSelector(".menu-trigger"))).Click();
        var menu = Wait.Until(d => d.FindElements(By.Id("navigation-drawer")).FirstOrDefault(e => e.Displayed));
        var actions = menu!.FindElements(By.CssSelector("button, a, summary, [role='button']"));
        Assert.IsTrue(actions.Count > 0);
        Assert.IsFalse(actions.Any(e =>
        {
            var label = $"{e.Text} {e.GetDomAttribute("aria-label")} {e.GetDomAttribute("href")}";
            return new[] { "audit", "inloglog", "inlogpoging", "logboek", "loginlog" }
                .Any(term => label.Contains(term, StringComparison.OrdinalIgnoreCase));
        }), "Patients should not have a login log management action.");
        Assert.IsNull(ReadEntry(connection, patient.UserId, id), "The patient must not have access to audit rows.");
        Assert.AreEqual(before, ReadEntry(connection, administrator.UserId, id));
    }

    private static string? ReadEntry(SqlConnection db, int observer, long id)
    {
        using var command = new SqlCommand("""
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @observer;
            SELECT (SELECT [Timestamp], UserId, ActionType, EnteredUsername, Details
                    FROM dbo.AuditLog WHERE AuditLogId = @id FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
            """, db);
        command.Parameters.Add("@observer", SqlDbType.Int).Value = observer;
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = id;
        return command.ExecuteScalar() as string;
    }

    private static TestUserAccount CreateUser(RoleType role) =>
        new TestUserFactory(Environment.GetEnvironmentVariable("GH_STORY_SQL")!).CreateUser(role, "us15");

    private void AttemptLogin(string email, string password, bool expectSuccess)
    {
        Open("/login");
        var login = new LoginPage(Browser);
        login.Login(email, password);

        if (expectSuccess)
        {
            Assert.IsTrue(Wait.Until(driver => new Uri(driver.Url).AbsolutePath == "/"),
                "A successful login must open the portal dashboard.");
        }
        else
        {
            Assert.IsTrue(login.HasErrorMessage(), "An unsuccessful login must show an error.");
        }
    }

    private AuditWindow ReadAuditWindow(int observerId)
    {
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @observerId;
            SELECT COALESCE(MAX(AuditLogId), 0), SYSUTCDATETIME(), dbo.GetLocalTime() FROM dbo.AuditLog;
            """, connection);
        command.Parameters.Add("@observerId", SqlDbType.Int).Value = observerId;
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read(), "The audit baseline and database clock must be available.");
        return new AuditWindow(reader.GetInt64(0), reader.GetDateTime(1), reader.GetDateTime(2));
    }

    private LoginEntry RequireLoginEntry(int observerId, AuditWindow before, string email, int? userId, string outcome)
    {
        var after = ReadAuditWindow(observerId);
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @observerId;
            SELECT [Timestamp], UserId, EnteredUsername, Entity, Details
            FROM dbo.AuditLog
            WHERE AuditLogId > @baselineId AND ActionType = @outcome
                AND (UserId = @userId OR EnteredUsername = @email
                    OR (@userId IS NULL AND UserId IS NULL AND EnteredUsername IS NULL));
            """, connection);
        command.Parameters.Add("@observerId", SqlDbType.Int).Value = observerId;
        command.Parameters.Add("@baselineId", SqlDbType.BigInt).Value = before.LastAuditId;
        command.Parameters.Add("@outcome", SqlDbType.NVarChar, 20).Value = outcome;
        command.Parameters.Add("@email", SqlDbType.NVarChar, 256).Value = email;
        command.Parameters.Add("@userId", SqlDbType.Int).Value = (object?)userId ?? DBNull.Value;

        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read(), $"The app must record a new {outcome} audit entry for the synthetic login attempt.");
        var timestamp = reader.GetDateTime(0);
        Assert.AreEqual(userId, reader.IsDBNull(1) ? (int?)null : reader.GetInt32(1));
        Assert.IsTrue((timestamp >= before.Utc && timestamp <= after.Utc) ||
                      (timestamp >= before.Local && timestamp <= after.Local),
            "The audit timestamp must fall between the observed database times of the login attempt.");
        var entry = new LoginEntry(
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4));
        Assert.IsFalse(reader.Read(), "One login attempt should create one matching audit entry.");
        return entry;
    }

    private sealed record AuditWindow(long LastAuditId, DateTime Utc, DateTime Local);
    private sealed record LoginEntry(string? EnteredUsername, string? Entity, string? Details);
}
