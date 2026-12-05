using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using GentleHealersApi.DTOs.GoogleCalendar;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using GentleHealersApi.Services.Interfaces;

namespace GentleHealersApi.Services.GoogleCalendar;

public class GoogleCalendarService : IGoogleCalendarService
{
    // Alleen vrij/bezet lezen. Geeft geen toegang tot de inhoud van afspraken.
    private const string Scope = "https://www.googleapis.com/auth/calendar.freebusy";
    private const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";
    private const string FreeBusyUrl = "https://www.googleapis.com/calendar/v3/freeBusy";
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly HttpClient _http;
    private readonly GoogleCalendarOptions _options;
    private readonly IDataProtector _tokenProtector;
    private readonly IDataProtector _stateProtector;
    private readonly ILogger<GoogleCalendarService> _logger;

    public GoogleCalendarService(
        ISqlConnectionFactory connectionFactory,
        HttpClient http,
        IOptions<GoogleCalendarOptions> options,
        IDataProtectionProvider dataProtection,
        ILogger<GoogleCalendarService> logger)
    {
        _connectionFactory = connectionFactory;
        _http = http;
        _options = options.Value;
        _tokenProtector = dataProtection.CreateProtector("GoogleCalendar.RefreshToken");
        _stateProtector = dataProtection.CreateProtector("GoogleCalendar.OAuthState");
        _logger = logger;
    }

    public async Task<GoogleCalendarStatusDto> GetStatusAsync(int specialistUserId)
    {
        var row = await GetConnectionRowAsync(specialistUserId);
        if (row is null) return new GoogleCalendarStatusDto(false, false, null);

        return new GoogleCalendarStatusDto(
            IsConnected: row.Status == "Connected",
            NeedsReconnect: row.Status == "Expired",
            ConnectedAt: row.ConnectedAt);
    }

    public string CreateAuthorizationUrl(int specialistUserId)
    {
        var state = _stateProtector.Protect($"{specialistUserId}|{DateTime.UtcNow.Add(StateLifetime).Ticks}");

        return QueryHelpers.AddQueryString(AuthUrl, new Dictionary<string, string?>
        {
            ["client_id"] = _options.ClientId,
            ["redirect_uri"] = _options.RedirectUri,
            ["response_type"] = "code",
            ["scope"] = Scope,
            ["access_type"] = "offline",   // nodig voor een refresh token
            ["prompt"] = "consent",        // zorgt dat Google altijd een refresh token meestuurt
            ["state"] = state
        });
    }

    public async Task<string> HandleCallbackAsync(string? code, string? state, string? error)
    {
        if (!TryReadState(state, out var specialistUserId)) return "failed";

        // AC 5.9.2: toestemming geweigerd of geannuleerd -> status blijft "Niet gekoppeld"
        if (!string.IsNullOrEmpty(error)) return "denied";
        if (string.IsNullOrEmpty(code)) return "failed";

        try
        {
            var tokens = await RequestTokenAsync(new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = _options.ClientId,
                ["client_secret"] = _options.ClientSecret,
                ["redirect_uri"] = _options.RedirectUri,
                ["grant_type"] = "authorization_code"
            });

            if (string.IsNullOrEmpty(tokens.RefreshToken)) return "failed";

            await SaveConnectionAsync(specialistUserId, _tokenProtector.Protect(tokens.RefreshToken));
            return "connected";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Google Agenda koppelen mislukt voor specialist {UserId}", specialistUserId);
            return "failed";
        }
    }

    public async Task<BusyPeriodsResult> GetBusyPeriodsAsync(int specialistUserId, DateTime fromUtc, DateTime toUtc)
    {
        var row = await GetConnectionRowAsync(specialistUserId);
        if (row is null) return new(CalendarLookupStatus.NotConnected, Array.Empty<BusyPeriod>());
        if (row.Status != "Connected") return Unavailable();

        try
        {
            var refreshToken = _tokenProtector.Unprotect(row.RefreshTokenProtected);
            var token = await RequestTokenAsync(new Dictionary<string, string>
            {
                ["refresh_token"] = refreshToken,
                ["client_id"] = _options.ClientId,
                ["client_secret"] = _options.ClientSecret,
                ["grant_type"] = "refresh_token"
            });

            // Toestemming ingetrokken of verlopen -> specialist moet opnieuw koppelen (AC 5.9.4)
            if (token.Error == "invalid_grant")
            {
                await MarkExpiredAsync(specialistUserId);
                return Unavailable();
            }
            if (string.IsNullOrEmpty(token.AccessToken)) return Unavailable();

            using var request = new HttpRequestMessage(HttpMethod.Post, FreeBusyUrl)
            {
                Content = JsonContent.Create(new
                {
                    timeMin = ToRfc3339(fromUtc),
                    timeMax = ToRfc3339(toUtc),
                    items = new[] { new { id = "primary" } }
                })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

            using var response = await _http.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.OK) return Unavailable();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("calendars", out var calendars) ||
                !calendars.TryGetProperty("primary", out var primary) ||
                primary.TryGetProperty("errors", out _))
            {
                return Unavailable();
            }

            // Alleen start en einde worden gelezen. Google geeft bij freeBusy ook niet meer terug.
            var busy = new List<BusyPeriod>();
            foreach (var period in primary.GetProperty("busy").EnumerateArray())
            {
                busy.Add(new BusyPeriod(
                    ParseUtc(period.GetProperty("start").GetString()!),
                    ParseUtc(period.GetProperty("end").GetString()!)));
            }

            return new BusyPeriodsResult(CalendarLookupStatus.Ok, busy);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Google Agenda niet bereikbaar voor specialist {UserId}", specialistUserId);
            return Unavailable();
        }
    }

    // ---------- helpers ----------

    private static BusyPeriodsResult Unavailable() =>
        new(CalendarLookupStatus.Unavailable, Array.Empty<BusyPeriod>());

    private static string ToRfc3339(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static DateTime ParseUtc(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).UtcDateTime;

    private bool TryReadState(string? state, out int specialistUserId)
    {
        specialistUserId = 0;
        if (string.IsNullOrEmpty(state)) return false;

        try
        {
            var parts = _stateProtector.Unprotect(state).Split('|');
            if (parts.Length != 2) return false;
            if (long.Parse(parts[1]) < DateTime.UtcNow.Ticks) return false; // verlopen

            specialistUserId = int.Parse(parts[0]);
            return true;
        }
        catch
        {
            return false; // ongeldig of gemanipuleerd
        }
    }

    private async Task<GoogleTokenResponse> RequestTokenAsync(Dictionary<string, string> form)
    {
        using var response = await _http.PostAsync(TokenUrl, new FormUrlEncodedContent(form));
        // Ook bij 400 lezen we de body: daar staat bv. "invalid_grant" in
        return await response.Content.ReadFromJsonAsync<GoogleTokenResponse>() ?? new GoogleTokenResponse();
    }

    // ---------- pure SQL ----------

    private async Task<ConnectionRow?> GetConnectionRowAsync(int specialistUserId)
    {
        const string sql = @"
            SELECT RefreshTokenProtected, Status, ConnectedAt
            FROM dbo.SpecialistCalendarConnection
            WHERE SpecialistUserId = @SpecialistUserId;";

        // Pas de naam van de methode aan naar jouw ISqlConnectionFactory
        await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(specialistUserId);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@SpecialistUserId", specialistUserId);

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new ConnectionRow(reader.GetString(0), reader.GetString(1), reader.GetDateTime(2));
    }

    private async Task SaveConnectionAsync(int specialistUserId, string protectedRefreshToken)
    {
        const string sql = @"
            MERGE dbo.SpecialistCalendarConnection AS target
            USING (SELECT @SpecialistUserId AS SpecialistUserId) AS source
                ON target.SpecialistUserId = source.SpecialistUserId
            WHEN MATCHED THEN
                UPDATE SET RefreshTokenProtected = @Token, Status = 'Connected', ConnectedAt = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN
                INSERT (SpecialistUserId, RefreshTokenProtected) VALUES (@SpecialistUserId, @Token);";

        await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(specialistUserId);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@SpecialistUserId", specialistUserId);
        command.Parameters.AddWithValue("@Token", protectedRefreshToken);
        await command.ExecuteNonQueryAsync();
    }

    private async Task MarkExpiredAsync(int specialistUserId)
    {
        const string sql = @"
            UPDATE dbo.SpecialistCalendarConnection
            SET Status = 'Expired'
            WHERE SpecialistUserId = @SpecialistUserId;";

        await using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(specialistUserId);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@SpecialistUserId", specialistUserId);
        await command.ExecuteNonQueryAsync();
    }

    private sealed record ConnectionRow(string RefreshTokenProtected, string Status, DateTime ConnectedAt);

    private sealed class GoogleTokenResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
    }
}