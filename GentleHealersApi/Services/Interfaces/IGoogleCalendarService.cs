using GentleHealersApi.DTOs.GoogleCalendar;

namespace GentleHealersApi.Services.Interfaces;

public interface IGoogleCalendarService
{
    Task<GoogleCalendarStatusDto> GetStatusAsync(int specialistUserId);

    // AC 5.9.1: URL waar de specialist toestemming geeft (alleen scope calendar.freebusy)
    string CreateAuthorizationUrl(int specialistUserId);

    // AC 5.9.1 / 5.9.2: geeft "connected", "denied" of "failed" terug
    Task<string> HandleCallbackAsync(string? code, string? state, string? error);

    // AC 5.9.3 / 5.9.4: alleen bezette tijden, nooit titel/beschrijving/deelnemers
    Task<BusyPeriodsResult> GetBusyPeriodsAsync(int specialistUserId, DateTime fromUtc, DateTime toUtc);
}