namespace GentleHealersApi.DTOs.Patient
{
    /// <summary>
    /// An active medication of a patient, as shown in the patient record.
    /// </summary>
    public class PatientMedicationDto
    {
        public int MedicationId { get; set; }
        public int PatientId { get; set; }
        public string MedicationName { get; set; } = string.Empty;
        public string Dosage { get; set; } = string.Empty;
        public string Frequency { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime? StoppedAt { get; set; }
        public DateTime PrescribedAt { get; set; }
    }

    /// <summary>
    /// Request body for adding or changing a medication.
    /// </summary>
    public class SavePatientMedicationRequest
    {
        public string MedicationName { get; set; } = string.Empty;
        public string Dosage { get; set; } = string.Empty;
        public string Frequency { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }
}