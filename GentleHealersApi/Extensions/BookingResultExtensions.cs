using GentleHealersApi.DTOs.Appointment;
using Microsoft.AspNetCore.Mvc;

namespace GentleHealersApi.Extensions;

public static class BookingResultExtensions
{
    public static ActionResult ToActionResult(this ControllerBase c, BookingResult r) => r.Status switch
    {
        BookingStatus.Created => c.StatusCode(StatusCodes.Status201Created, r.Appointment),
        BookingStatus.NotFound => c.NotFound(),
        BookingStatus.ConsentRequired => c.BadRequest(new { message = "Toestemming voor dossierinzage is vereist." }),
        BookingStatus.InvalidTreatmentCode => c.BadRequest(new { message = "Ongeldige zorgcode voor deze afspraak." }),
        BookingStatus.TooSoon => c.UnprocessableEntity(new { message = "Online boeken binnen 24 uur is niet mogelijk." }),
        BookingStatus.SlotUnavailable => c.Conflict(new { message = "Dit tijdslot is niet meer beschikbaar." }),
        BookingStatus.AlreadyScheduled => c.Conflict(new { message = "Deze doorverwijzing is al ingepland." }),
        _ => c.StatusCode(StatusCodes.Status500InternalServerError),
    };
}