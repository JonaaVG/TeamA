namespace GentleHealersApi.DTOs
{
    /// <summary>A practice option for assigning a GeneralPractitioner account.</summary>
    public sealed class GeneralPractitionerPracticeDto
    {
        public required int PracticeId { get; set; }
        public required string PracticeName { get; set; }
    }
}
