using System.ComponentModel.DataAnnotations;

namespace GentleHealersApi.DTOs.User
{
    /// <summary>Input for creating an employee or care-provider account.</summary>
    public sealed class CreateStaffAccountDto
    {
        [Required, StringLength(100)]
        public string FirstName { get; set; } = "";

        [Required, StringLength(100)]
        public string LastName { get; set; } = "";

        [Required, EmailAddress, StringLength(255)]
        public string Email { get; set; } = "";

        [Required, StringLength(50)]
        public string RoleName { get; set; } = "";

        /// <summary>Required only when RoleName is Specialist.</summary>
        [Range(1, int.MaxValue)]
        public int? SpecialtyId { get; set; }

        /// <summary>Required only when RoleName is GeneralPractitioner.</summary>
        [Range(1, int.MaxValue)]
        public int? PracticeId { get; set; }

        /// <summary>Required only when RoleName is HealthInsurer.</summary>
        [Range(1, int.MaxValue)]
        public int? HealthInsurerId { get; set; }
    }
}
