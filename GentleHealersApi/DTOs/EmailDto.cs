namespace GentleHealersApi.DTOs
{
    public enum EmailType
    {
        Activation,
        PasswordReset,
        Referral,
        AppointmentConfirmation
    }
    public record AppointmentMailDetails(
    DateTime Start,
    DateTime End,
    string SpecialtyName,
    string SpecialistName,
    string LocationName,
    string Address,
    string? PreparationNote);
    public record EmailRequest(
        EmailType Type,
        string ToEmail,
        string FirstName,
        string Link,
        string RoleName,
        int? ReferralCount = null,
        string Language = "nl",
        AppointmentMailDetails? Appointment = null
    );

    public class EmailSettings
    {
        public string SmtpHost { get; set; } = "smtp.gmail.com";
        public int SmtpPort { get; set; } = 587;
        public string Username { get; set; } = string.Empty;
        public string AppPassword { get; set; } = string.Empty;
        public string FromName { get; set; } = "De Zachte Heelmeesters";
        public string FromAddress { get; set; } = string.Empty;
    }
}