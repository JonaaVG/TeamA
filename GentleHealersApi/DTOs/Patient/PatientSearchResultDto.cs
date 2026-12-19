namespace GentleHealersApi.DTOs.Patient
{
    /// <summary>
    /// Minimal patient identity exposed to nurses for add-only record entry.
    /// </summary>
    public sealed record NursePatientSearchResultDto(
        int PatientId,
        string FirstName,
        string LastName,
        string Email);

    public sealed record NursePatientSearchPageDto(
        IReadOnlyList<NursePatientSearchResultDto> Patients,
        int Page,
        int PageSize,
        int TotalCount);

    public class PatientSearchResultDto
    {
        public required int PatientId { get; set;}
        public required string FirstName { get; set;}
        public required string LastName { get; set;}
        public required string Bsn { get; set; }
        public required DateOnly DateOfBirth { get; set; }
    }
}
