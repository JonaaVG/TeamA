using System.ComponentModel.DataAnnotations;

namespace GentleHealersApi.DTOs.Patient;

public sealed class UpdatePatientProfileDto
{
    [Required, StringLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string LastName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(150)]
    public string Street { get; set; } = string.Empty;

    [Required, Range(1, int.MaxValue)]
    public int? HouseNumber { get; set; }

    [StringLength(10)]
    public string? HouseNumberAddition { get; set; }

    [Required, StringLength(10), RegularExpression(@"^[1-9][0-9]{3}\s?[A-Za-z]{2}$", ErrorMessage = "Vul een Nederlandse postcode in, bijvoorbeeld 1234AB.")]
    public string PostalCode { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string City { get; set; } = string.Empty;

    [Required, StringLength(30, MinimumLength = 8)]
    [RegularExpression(@"^(?=(?:\D*\d){8,15}\D*$)[0-9+().\s/-]+$", ErrorMessage = "Vul een telefoonnummer in met 8 tot 15 cijfers.")]
    public string Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Kies een zorgverzekeraar uit de lijst."), Range(1, int.MaxValue)]
    public int? HealthInsurerId { get; set; }

    [Required, StringLength(50)]
    public string PolicyNumber { get; set; } = string.Empty;
}
