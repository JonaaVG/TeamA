namespace GentleHealersApi.DTOs.Appointment;

public sealed record AppointmentConfirmationMailDto(
    int PatientId, string Email, string FirstName, AppointmentMailDetails Details);