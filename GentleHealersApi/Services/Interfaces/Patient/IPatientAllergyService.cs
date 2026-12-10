using GentleHealersApi.DTOs.Patient;

namespace GentleHealersApi.Services.Interfaces.Patient
{
    public interface IPatientAllergyService
    {
        /// <summary>Gets the active allergies of a patient (row-level security decides what the user may see).</summary>
        Task<List<PatientAllergyDto>> GetActiveAsync(int patientId, int userId);

        /// <summary>Gets one active allergy of a patient. Throws KeyNotFoundException when it does not exist or is not visible.</summary>
        Task<PatientAllergyDto> GetAsync(int patientId, int allergyId, int userId);

        /// <summary>Adds an allergy to the patient record and returns its ID.</summary>
        Task<int> AddAsync(int patientId, SavePatientAllergyRequest request, int userId);

        /// <summary>Changes all editable fields of an active allergy.</summary>
        Task UpdateAsync(int patientId, int allergyId, SavePatientAllergyRequest request, int userId);

        /// <summary>"Removes" an allergy by setting IsActive to 0 (the row is kept in the database).</summary>
        Task DeactivateAsync(int patientId, int allergyId, int userId);
    }
}