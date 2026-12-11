using System.ComponentModel.DataAnnotations;
using GentleHealersApi.Resources;
namespace GentleHealersApi.DTOs.Patient
{
    /// <summary>
    /// An active allergy of a patient, as shown in the patient record.
    /// </summary>
    public class PatientAllergyDto
    {
        public int AllergyId { get; set; }
        public int PatientId { get; set; }
        public string Substance { get; set; } = string.Empty;
        public string? Severity { get; set; }
        public bool IsActive { get; set; }
        public DateTime? StoppedAt { get; set; }
        public DateTime RegisteredAt { get; set; }
    }

    /// <summary>
    /// Request body for adding or changing an allergy.
    /// </summary>
    public class SavePatientAllergyRequest
    {
        public string Substance { get; set; } = string.Empty;
        [Required(ErrorMessageResourceType = typeof(ValidationMessages),
          ErrorMessageResourceName = nameof(ValidationMessages.SeverityRequired))]
        public string Severity { get; set; } = string.Empty;        
        public bool IsActive { get; set; }
    }
}