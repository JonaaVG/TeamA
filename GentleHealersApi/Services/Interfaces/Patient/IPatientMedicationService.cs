using GentleHealersApi.DTOs.Patient;

namespace GentleHealersApi.Services.Interfaces.Patient
{
    public interface IPatientMedicationService
    {
        /// <summary>Gets the active medications of a patient (row-level security decides what the user may see).</summary>
        Task<List<PatientMedicationDto>> GetActiveAsync(int patientId, int userId);

        /// <summary>Gets one active medication of a patient. Throws KeyNotFoundException when it does not exist or is not visible.</summary>
        Task<PatientMedicationDto> GetAsync(int patientId, int medicationId, int userId);

        /// <summary>Adds a medication to the patient record and returns its ID.</summary>
        Task<int> AddAsync(int patientId, SavePatientMedicationRequest request, int userId);

        /// <summary>Changes all editable fields of an active medication.</summary>
        Task UpdateAsync(int patientId, int medicationId, SavePatientMedicationRequest request, int userId);

        /// <summary>"Removes" a medication by setting IsActive to 0 (the row is kept in the database).</summary>
        Task DeactivateAsync(int patientId, int medicationId, int userId);
    }
}