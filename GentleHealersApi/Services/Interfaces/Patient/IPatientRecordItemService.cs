using GentleHealersApi.DTOs.Patient;

namespace GentleHealersApi.Services.Interfaces.Patient;

public interface IPatientRecordItemService
{
    Task<IReadOnlyList<PatientRecordItemDto>> GetItemsAsync(
        int patientId, int userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PatientTreatmentHistoryDto>> GetTreatmentHistoryAsync(
        int patientId, int userId, CancellationToken cancellationToken = default);

    Task<PatientRecordItemDto> AddAsync(
        int patientId, SavePatientRecordItemRequest request, int userId, CancellationToken cancellationToken = default);

    Task<PatientRecordItemDto> AddFormAsync(
        int patientId, SavePatientRecordItemFormRequest request, int userId, CancellationToken cancellationToken = default);
}
