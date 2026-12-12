namespace GentleHealersApi.DTOs.Patient;

public sealed record PatientProfileDto(
    string FirstName,
    string LastName,
    string Email,
    string Street,
    int? HouseNumber,
    string? HouseNumberAddition,
    string PostalCode,
    string City,
    string Phone,
    string Bsn,
    DateOnly DateOfBirth,
    string PolicyNumber,
    int? HealthInsurerId = null,
    int PatientId = 0);

public sealed record PatientProfileHealthInsurerDto(int HealthInsurerId, string Name);
