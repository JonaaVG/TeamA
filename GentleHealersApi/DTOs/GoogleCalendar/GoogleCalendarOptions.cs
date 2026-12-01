namespace GentleHealersApi.DTOs.GoogleCalendar;

public class GoogleCalendarOptions
{
    public const string SectionName = "GoogleCalendar";

    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;

    // Must match with Authorized redirect URI in Google Cloud Console
    public string RedirectUri { get; set; } = string.Empty;

    // The browser goes here after callback
    public string FrontendSettingsUrl { get; set; } = string.Empty;
}