namespace GentleHealersApi.DTOs.SystemAdministrator
{
    public record OpeningHoursDto(int DayOfWeek, TimeSpan? OpeningTime, TimeSpan? ClosingTime, bool IsClosed);

    public record LocationAdminDto(
        int LocationId,
        string Name,
        string Street,
        int HouseNumber,
        string? HouseNumberAddition,
        string PostalCode,
        string City,
        List<OpeningHoursDto> OpeningHours);

    public record UpdateLocationRequest(
        string Name,
        string Street,
        int HouseNumber,
        string? HouseNumberAddition,
        string PostalCode,
        string City,
        List<OpeningHoursDto> OpeningHours);
}