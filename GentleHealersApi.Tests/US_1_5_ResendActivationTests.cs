using System.Data;
using System.Security.Claims;
using GentleHealersApi.DTOs;
using GentleHealersApi.Extensions;
using GentleHealersApi.Services;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace GentleHealersApi.Tests;

// PR #23 covers resending activation links. The Word cases numbered 1.5 cover login auditing.
[TestClass]
[DoNotParallelize]
[TestCategory("US-1.5-Activatiemail")]
public sealed class US_1_5_ResendActivationTests
{
    private const string Portal = "https://portal.example.invalid";
    private readonly Mock<IEmailService> mail = new(MockBehavior.Strict);
    private string sql = null!;
    private TestUserFactory users = null!;

    [TestInitialize]
    public void RequireDisposableDatabase()
    {
        var setting = Environment.GetEnvironmentVariable("GH_STORY_SQL");
        if (string.IsNullOrWhiteSpace(setting))
            Assert.Inconclusive("Set GH_STORY_SQL to an isolated local story test database.");

        var db = new SqlConnectionStringBuilder(setting);
        var local = db.DataSource == "127.0.0.1,14338" ||
            (db.DataSource.Equals(@"(localdb)\GHStoryTests", StringComparison.OrdinalIgnoreCase) && db.IntegratedSecurity);
        if (!local || db.AttachDBFilename.Length != 0 || db.FailoverPartner.Length != 0 ||
            !db.InitialCatalog.StartsWith("TestGentleHealersStory", StringComparison.Ordinal) ||
            db.InitialCatalog == "TestGentleHealersStory")
            throw new InvalidOperationException("Only a disposable local story test database is allowed.");

        sql = db.ConnectionString;
        users = new TestUserFactory(sql);
    }

    // A GP sees invited patients from their own practice, never staff, active or other practices' patients.
    [TestMethod]
    public async Task GeneralPractitionerOnlySeesOwnPendingPatients()
    {
        var (gp, invited) = CreatePractice(out var practiceId);
        var (_, otherPatient) = CreatePractice();
        var staff = users.CreateUser(RoleType.Nurse, "staff", "Invited");
        var active = users.CreatePatient(practiceId, gp.UserId);

        var pending = await PendingIds(gp);

        Assert.IsTrue(pending.Contains(invited.UserId));
        Assert.IsFalse(pending.Contains(otherPatient.UserId));
        Assert.IsFalse(pending.Contains(staff.UserId));
        Assert.IsFalse(pending.Contains(active.UserId));
    }

    // Administrators see pending staff accounts but no patients or already active staff.
    [TestMethod]
    public async Task AdministratorOnlySeesPendingStaff()
    {
        var admin = users.CreateUser(RoleType.SystemAdministrator, "admin");
        var (_, patient) = CreatePractice();
        var staff = users.CreateUser(RoleType.Nurse, "staff", "Invited");
        var active = users.CreateUser(RoleType.Nurse, "active");

        var pending = await PendingIds(admin);

        Assert.IsTrue(pending.Contains(staff.UserId));
        Assert.IsFalse(pending.Contains(patient.UserId));
        Assert.IsFalse(pending.Contains(active.UserId));
    }

    // Each permitted role replaces the earlier link with exactly one new link for the right recipient.
    [TestMethod]
    [DataRow(RoleType.GeneralPractitioner)]
    [DataRow(RoleType.SystemAdministrator)]
    public async Task ResendReplacesTheOldActivationLink(RoleType role)
    {
        var (actor, target) = role == RoleType.GeneralPractitioner
            ? CreatePractice()
            : (users.CreateUser(role, "admin"), users.CreateUser(RoleType.Nurse, "staff", "Invited"));
        var old = SeedInvitation(target);
        EmailRequest? sent = null;
        mail.Setup(m => m.SendAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .Callback<EmailRequest, CancellationToken>((message, _) => sent = message)
            .Returns(Task.CompletedTask);

        var result = await Resend(actor, target);

        Assert.IsInstanceOfType<NoContentResult>(result);
        mail.Verify(m => m.SendAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.IsNotNull(sent);
        Assert.AreEqual(EmailType.Activation, sent.Type);
        Assert.AreEqual(target.Email, sent.ToEmail);
        Assert.AreEqual(target.RoleName, sent.RoleName);
        var uri = new Uri(sent.Link);
        Assert.AreEqual(Portal + "/activeer", uri.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(uri.Query);
        Assert.AreEqual(target.Email, query["email"].ToString());
        var rawToken = query["token"].ToString();
        Assert.IsFalse(string.IsNullOrWhiteSpace(rawToken));
        var tokens = ReadTokens(target);
        Assert.AreEqual(2, tokens.Count);
        Assert.AreEqual(old with { Used = true }, tokens[0]);
        Assert.IsFalse(tokens[1].Used);
        Assert.AreNotEqual(rawToken, tokens[1].Hash);
        Assert.IsTrue(TokenHelper.VerifyToken(rawToken, tokens[1].Hash));
    }

    // Direct requests from another practice or an administrator cannot reissue a patient's link.
    [TestMethod]
    [DataRow(RoleType.GeneralPractitioner)]
    [DataRow(RoleType.SystemAdministrator)]
    public async Task OutOfScopePatientIsDeniedWithoutChangingTheirInvitation(RoleType role)
    {
        var (_, patient) = CreatePractice();
        var actor = role == RoleType.GeneralPractitioner ? CreatePractice().Gp : users.CreateUser(role, "admin");
        var original = SeedInvitation(patient);

        var result = await Resend(actor, patient);

        Assert.AreEqual(403, ((ObjectResult)result).StatusCode);
        Assert.AreEqual(original, ReadTokens(patient).Single());
        mail.VerifyNoOtherCalls();
    }

    // A stale resend action for an already activated account is rejected without creating a token.
    [TestMethod]
    public async Task AlreadyActivatedAccountCannotReceiveAnotherInvitation()
    {
        var admin = users.CreateUser(RoleType.SystemAdministrator, "admin");
        var active = users.CreateUser(RoleType.Nurse, "active");

        var result = await Resend(admin, active);

        Assert.IsInstanceOfType<ConflictObjectResult>(result);
        Assert.AreEqual(0, ReadTokens(active).Count);
        mail.VerifyNoOtherCalls();
    }

    // A failed send must roll back both the new token and invalidation of the original link.
    [TestMethod]
    public async Task MailFailureKeepsTheOriginalInvitationValid()
    {
        var (gp, patient) = CreatePractice();
        var original = SeedInvitation(patient);
        mail.Setup(m => m.SendAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Simulated delivery failure"));

        var result = await Resend(gp, patient);

        Assert.AreEqual(502, ((ObjectResult)result).StatusCode);
        mail.Verify(m => m.SendAsync(It.Is<EmailRequest>(r => r.ToEmail == patient.Email),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.AreEqual(original, ReadTokens(patient).Single());
    }

    // Resolve only the new PR types at runtime so the test project still builds before #23 is merged.
    private dynamic ControllerFor(TestUserAccount actor)
    {
        var assembly = typeof(SqlConnectionFactory).Assembly;
        var serviceType = assembly.GetType("GentleHealersApi.Services.AccountActivationService");
        var controllerType = assembly.GetType("GentleHealersApi.Controllers.AccountActivationController");
        Assert.IsNotNull(serviceType, "Build the tests with the account activation service from PR #23.");
        Assert.IsNotNull(controllerType, "Build the tests with the account activation controller from PR #23.");
        var config = new ConfigurationManager
        {
            ["ConnectionStrings:DefaultConnection"] = sql,
            ["AppSettings:PortalBaseUrl"] = Portal + "/"
        };
        var logger = Activator.CreateInstance(typeof(NullLogger<>).MakeGenericType(serviceType));
        var service = Activator.CreateInstance(serviceType, new SqlConnectionFactory(config), mail.Object, config, logger);
        var controller = (ControllerBase)Activator.CreateInstance(controllerType, service)!;
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(ClaimTypes.NameIdentifier, actor.UserId.ToString()),
                    new Claim(ClaimTypes.Role, actor.RoleName)
                ], "Test"))
            }
        };
        return controller;
    }

    private async Task<HashSet<int>> PendingIds(TestUserAccount actor)
    {
        var result = await ControllerFor(actor).GetPending();
        OkObjectResult ok = result.Result;
        var accounts = (IEnumerable<dynamic>)ok.Value!;
        return accounts.Select(a => (int)a.UserId).ToHashSet();
    }

    private async Task<IActionResult> Resend(TestUserAccount actor, TestUserAccount target) =>
        await ControllerFor(actor).Resend(target.UserId, CancellationToken.None);

    private (TestUserAccount Gp, TestUserAccount Patient) CreatePractice() => CreatePractice(out _);

    private (TestUserAccount Gp, TestUserAccount Patient) CreatePractice(out int practiceId)
    {
        var gp = users.CreateGeneralPractitioner();
        practiceId = new TestPracticeFactory(sql).CreatePractice().PracticeId;
        using var db = new SqlConnection(sql);
        db.Open();
        using var command = new SqlCommand(
            "INSERT INTO dbo.GeneralPractitioner (UserId, PracticeId) VALUES (@gp, @practice);", db);
        command.Parameters.Add("@gp", SqlDbType.Int).Value = gp.UserId;
        command.Parameters.Add("@practice", SqlDbType.Int).Value = practiceId;
        command.ExecuteNonQuery();
        return (gp, users.CreatePatient(practiceId, gp.UserId, "Invited"));
    }

    private Token SeedInvitation(TestUserAccount target)
    {
        using var db = new SqlConnection(sql);
        db.Open();
        using var command = new SqlCommand("""
            INSERT INTO dbo.UserToken (UserId, Type, TokenHash)
            VALUES (@target, 'Activation', @hash);
            """, db);
        command.Parameters.Add("@target", SqlDbType.Int).Value = target.UserId;
        command.Parameters.Add("@hash", SqlDbType.NVarChar, 255).Value = TokenHelper.HashToken(TokenHelper.GenerateRawToken());
        command.ExecuteNonQuery();
        return ReadTokens(target).Single();
    }

    private List<Token> ReadTokens(TestUserAccount target)
    {
        using var db = new SqlConnection(sql);
        db.Open();
        using var command = new SqlCommand("""
            SELECT UserTokenId, TokenHash, UsedAt FROM dbo.UserToken
            WHERE UserId = @target AND Type = 'Activation' ORDER BY UserTokenId;
            """, db);
        command.Parameters.Add("@target", SqlDbType.Int).Value = target.UserId;
        using var reader = command.ExecuteReader();
        var tokens = new List<Token>();
        while (reader.Read())
            tokens.Add(new Token(reader.GetInt32(0), reader.GetString(1), !reader.IsDBNull(2)));
        return tokens;
    }

    private sealed record Token(int Id, string Hash, bool Used);
}
