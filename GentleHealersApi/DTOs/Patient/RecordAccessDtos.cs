namespace GentleHealersApi.DTOs.Patient;

public class RecordAccessEntryDto
{
    public int UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public DateTime? GrantedAt { get; set; } // null for practice access (no grant date)
    public string GrantedVia { get; set; } = string.Empty;
    public bool CanRevoke { get; set; }
    public int OpenAppointmentCount { get; set; }
}

public record RevokeAccessResult(int CancelledAppointments);

public class ProviderSearchResultDto
{
    public int UserId { get; }
    public string FullName { get; }
    public string Role { get; }
    public string? SpecialtyName { get; }

    public ProviderSearchResultDto(int userId, string fullName, string role, string? specialtyName)
    {
        UserId = userId;
        FullName = fullName;
        Role = role;
        SpecialtyName = specialtyName;
    }
}

public record GrantRecordAccessRequest(int UserId);