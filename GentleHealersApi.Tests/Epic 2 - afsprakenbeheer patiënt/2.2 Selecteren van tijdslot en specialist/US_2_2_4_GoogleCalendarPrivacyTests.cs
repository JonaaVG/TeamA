using System.Data;
using System.Net;
using System.Text;
using GentleHealersApi.DTOs.GoogleCalendar;
using GentleHealersApi.Services;
using GentleHealersApi.Services.GoogleCalendar;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GentleHealersApi.Tests.Epic2.US_2_2;

/// <summary>Integration tests for Google Calendar scope and free/busy data minimization.</summary>
[TestClass]
[TestCategory("AC-2.2.4")]
public sealed class US_2_2_4_GoogleCalendarPrivacyTests
{
    private const string ClientId = "google-calendar-privacy-test-client";
    private const string ClientSecret = "google-calendar-privacy-test-secret";
    private const string RedirectUri = "https://localhost/api/google-calendar/callback";

    [TestMethod]
    [TestCategory("TC-2.2.4-01-FreeBusy-scope")]
    public void AuthorizationUrlVraagtUitsluitendFreeBusyScopeAan()
    {
        var service = CreateGoogleCalendarService(
            connectionFactory: null!,
            http: new HttpClient(new StubGoogleHandler("{}")),
            dataProtection: new EphemeralDataProtectionProvider());

        var authorizationUrl = service.CreateAuthorizationUrl(specialistUserId: 123);
        var query = QueryHelpers.ParseQuery(new Uri(authorizationUrl).Query);

        Assert.AreEqual(
            "https://www.googleapis.com/auth/calendar.freebusy",
            query["scope"].ToString(),
            "De OAuth-aanvraag hoort uitsluitend de Free/Busy-scope te bevatten.");
        Assert.IsFalse(query["scope"].ToString().Contains("calendar.events", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(query["scope"].ToString().Contains("calendar.readonly", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    [TestCategory("TC-2.2.4-02-Geen-metadata-opslaan")]
    [TestCategory("TC-2.2.4-03-Extra-metadata-negeren")]
    public async Task ExtraMetadataInFreeBusyResponsWordtGenegeerdEnNietOpgeslagen()
    {
        const string title = "AC224-TITLE-EXTRA-METADATA";
        const string description = "AC224-DESCRIPTION-EXTRA-METADATA";
        const string location = "AC224-LOCATION-EXTRA-METADATA";
        const string attendee = "AC224-ATTENDEE-EXTRA-METADATA@example.invalid";
        string response = $$"""
            {
              "calendars": {
                "primary": {
                  "busy": [{
                    "start": "2027-01-12T09:00:00Z",
                    "end": "2027-01-12T10:30:00Z",
                    "title": "{{title}}",
                    "description": "{{description}}",
                    "location": "{{location}}",
                    "attendees": [{ "email": "{{attendee}}" }]
                  }]
                }
              }
            }
            """;

        var (scenario, service, connectionFactory, handler) = await CreateConnectedCalendarAsync(response);
        var result = await service.GetBusyPeriodsAsync(
            scenario.Specialists[0].Account.UserId,
            new DateTime(2027, 1, 11, 23, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 1, 12, 23, 0, 0, DateTimeKind.Utc));

        Assert.AreEqual(CalendarLookupStatus.Ok, result.Status);
        Assert.AreEqual(1, result.Busy.Count);
        Assert.AreEqual(new DateTime(2027, 1, 12, 9, 0, 0, DateTimeKind.Utc), result.Busy[0].StartUtc);
        Assert.AreEqual(new DateTime(2027, 1, 12, 10, 30, 0, DateTimeKind.Utc), result.Busy[0].EndUtc);
        Assert.IsNotNull(handler.FreeBusyRequestBody);
        Assert.IsFalse(handler.FreeBusyRequestBody.Contains(title, StringComparison.Ordinal));
        Assert.IsFalse(handler.FreeBusyRequestBody.Contains(description, StringComparison.Ordinal));
        Assert.IsFalse(handler.FreeBusyRequestBody.Contains(location, StringComparison.Ordinal));
        Assert.IsFalse(handler.FreeBusyRequestBody.Contains(attendee, StringComparison.Ordinal));

        await using var connection = await connectionFactory.GetAuthenticatedConnectionAsync(
            scenario.Specialists[0].Account.UserId);
        await using var command = new SqlCommand("""
            SELECT RefreshTokenProtected
            FROM dbo.SpecialistCalendarConnection
            WHERE SpecialistUserId = @SpecialistUserId;
            """, connection);
        command.Parameters.Add("@SpecialistUserId", SqlDbType.Int).Value = scenario.Specialists[0].Account.UserId;
        var storedToken = (string?)await command.ExecuteScalarAsync();
        Assert.IsNotNull(storedToken);
        foreach (var marker in new[] { title, description, location, attendee })
            Assert.IsFalse(storedToken.Contains(marker, StringComparison.Ordinal),
                "De koppelingsrij mag geen agenda-itemmetadata bevatten.");
    }

    [TestMethod]
    [TestCategory("TC-2.2.4-04-Lege-metadata")]
    public async Task BezetIntervalZonderMetadataWordtNormaalVerwerkt()
    {
        const string response = """
            { "calendars": { "primary": { "busy": [
              { "start": "2027-01-12T09:00:00Z", "end": "2027-01-12T09:45:00Z" }
            ] } } }
            """;

        var (scenario, service, _, _) = await CreateConnectedCalendarAsync(response);
        var result = await service.GetBusyPeriodsAsync(
            scenario.Specialists[0].Account.UserId,
            new DateTime(2027, 1, 11, 23, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 1, 12, 23, 0, 0, DateTimeKind.Utc));

        Assert.AreEqual(CalendarLookupStatus.Ok, result.Status);
        Assert.AreEqual(1, result.Busy.Count);
        Assert.AreEqual(new DateTime(2027, 1, 12, 9, 0, 0, DateTimeKind.Utc), result.Busy[0].StartUtc);
        Assert.AreEqual(new DateTime(2027, 1, 12, 9, 45, 0, DateTimeKind.Utc), result.Busy[0].EndUtc);
    }

    private static async Task<(
        AppointmentSchedulingScenario Scenario,
        GoogleCalendarService Service,
        SqlConnectionFactory ConnectionFactory,
        StubGoogleHandler Handler)> CreateConnectedCalendarAsync(string freeBusyResponse)
    {
        string? configuredConnection = TestConfiguration.Configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(configuredConnection))
            Assert.Inconclusive("Configureer ConnectionStrings:DefaultConnection voor de privacy-integratietests.");

        var connectionString = new SqlConnectionStringBuilder(configuredConnection);
        string host = connectionString.DataSource.Split(',')[0].Replace("tcp:", "", StringComparison.OrdinalIgnoreCase);
        if (!connectionString.InitialCatalog.Equals("TestGentleHealers", StringComparison.OrdinalIgnoreCase) ||
            host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
        {
            Assert.Inconclusive("Deze test maakt blijvende rijen aan; gebruik de lokale database TestGentleHealers.");
        }

        var scenarioFactory = new AppointmentSchedulingScenarioFactory(connectionString.ConnectionString);
        var scenario = scenarioFactory.Create(specialistCount: 1);
        var connectionFactory = new SqlConnectionFactory(TestConfiguration.Configuration);
        var dataProtection = new EphemeralDataProtectionProvider();
        string protectedToken = dataProtection.CreateProtector("GoogleCalendar.RefreshToken")
            .Protect("synthetic-refresh-token-for-privacy-test");

        await using (var connection = await connectionFactory.GetAuthenticatedConnectionAsync(
                         scenario.Specialists[0].Account.UserId))
        await using (var command = new SqlCommand("""
                         INSERT INTO dbo.SpecialistCalendarConnection
                             (SpecialistUserId, RefreshTokenProtected, Status, ConnectedAt)
                         VALUES (@SpecialistUserId, @RefreshTokenProtected, N'Connected', SYSUTCDATETIME());
                         """, connection))
        {
            command.Parameters.Add("@SpecialistUserId", SqlDbType.Int).Value = scenario.Specialists[0].Account.UserId;
            command.Parameters.Add("@RefreshTokenProtected", SqlDbType.NVarChar, -1).Value = protectedToken;
            await command.ExecuteNonQueryAsync();
        }

        var handler = new StubGoogleHandler(freeBusyResponse);
        var service = CreateGoogleCalendarService(connectionFactory, new HttpClient(handler), dataProtection);
        return (scenario, service, connectionFactory, handler);
    }

    private static GoogleCalendarService CreateGoogleCalendarService(
        ISqlConnectionFactory connectionFactory,
        HttpClient http,
        IDataProtectionProvider dataProtection) => new(
        connectionFactory,
        http,
        Options.Create(new GoogleCalendarOptions
        {
            ClientId = ClientId,
            ClientSecret = ClientSecret,
            RedirectUri = RedirectUri,
            FrontendSettingsUrl = "https://localhost/specialist/agenda-koppeling",
        }),
        dataProtection,
        NullLogger<GoogleCalendarService>.Instance);

    private sealed class StubGoogleHandler(string freeBusyResponse) : HttpMessageHandler
    {
        public string? FreeBusyRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsoluteUri == "https://oauth2.googleapis.com/token")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"access_token\":\"synthetic-access-token\"}", Encoding.UTF8, "application/json"),
                };
            }

            if (request.RequestUri?.AbsoluteUri == "https://www.googleapis.com/calendar/v3/freeBusy")
            {
                FreeBusyRequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(freeBusyResponse, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
