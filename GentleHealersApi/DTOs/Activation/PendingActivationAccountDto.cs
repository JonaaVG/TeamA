namespace GentleHealersApi.DTOs.Account
{
    /// <summary>
    /// An account that has not been activated yet (AppUser.Status = 'Invited').
    /// </summary>
    public class PendingActivationAccountDto
    {
        public int UserId { get; set; }
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string RoleName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        /// <summary>
        /// When the most recent activation token was created (null if there is none).
        /// </summary>
        public DateTime? LastActivationSentAt { get; set; }
    }
}