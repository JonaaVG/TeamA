namespace GentleHealersApi.DTOs.GoogleCalendar;

public record GoogleCalendarStatusDto(bool IsConnected, bool NeedsReconnect, DateTime? ConnectedAt);

public record GoogleCalendarConnectDto(string Url);

public record BusyPeriod(DateTime StartUtc, DateTime EndUtc);

public enum CalendarLookupStatus
{
    NotConnected, // geen koppeling: alleen eigen boekingen/niet-beschikbaarheid gebruiken
    Ok,           // koppeling werkt: Busy bevat de bezette perioden
    Unavailable   // koppeling bestaat maar Google geeft geen antwoord / toestemming verlopen (AC 5.9.4)
}

public record BusyPeriodsResult(CalendarLookupStatus Status, IReadOnlyList<BusyPeriod> Busy);