using System.Security.Claims;
using GentleHealersApi.Controllers;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace GentleHealersApi.Tests.Epic2.US_2_2;

[TestClass]
public sealed class US_2_2_AppointmentSchedulingControllerTests
{
    private const int PatientUserId = 2701;
    private const int ReferralTreatmentId = 4102;
    private const int SpecialistId = 8103;

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    public async Task GetContextGeeftDoorverwijzingsgegevensEnPassendeSpecialistenTerug()
    {
        var context = new SchedulingContextDto(
            ReferralTreatmentId,
            "Dermatologie",
            "Dermatologisch consult",
            "Huisartsenpraktijk De Linde",
            new DateTime(2026, 12, 1),
            2,
            [new SpecialistListItemDto(SpecialistId, "Noor Specialist")]);
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);
        scheduling.Setup(service => service.GetContextAsync(
                PatientUserId, ReferralTreatmentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(context);

        var controller = CreateController(scheduling.Object);
        var response = await controller.GetContext(ReferralTreatmentId, CancellationToken.None);

        var result = response.Result as OkObjectResult;
        Assert.IsNotNull(result);
        Assert.AreSame(context, result.Value);
        scheduling.VerifyAll();
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    public async Task GetContextGeeftNotFoundAlsDeVerwijzingNietBeschikbaarIs()
    {
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);
        scheduling.Setup(service => service.GetContextAsync(
                PatientUserId, ReferralTreatmentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SchedulingContextDto?)null);

        var response = await CreateController(scheduling.Object)
            .GetContext(ReferralTreatmentId, CancellationToken.None);

        Assert.IsInstanceOfType<NotFoundResult>(response.Result);
        scheduling.VerifyAll();
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    public async Task GetSpecialistsGeeftAlleenDeSpecialistenUitDePlanningContextTerug()
    {
        IReadOnlyList<SpecialistListItemDto> specialists =
        [new SpecialistListItemDto(SpecialistId, "Noor Specialist")];
        var context = new SchedulingContextDto(
            ReferralTreatmentId, "Dermatologie", "Consult", "Huisarts", DateTime.Today, 2,
            specialists.ToList());
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);
        scheduling.Setup(service => service.GetContextAsync(
                PatientUserId, ReferralTreatmentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(context);

        var response = await CreateController(scheduling.Object)
            .GetSpecialists(ReferralTreatmentId, CancellationToken.None);

        var result = response.Result as OkObjectResult;
        Assert.IsNotNull(result);
        Assert.AreSame(context.Specialists, result.Value);
        scheduling.VerifyAll();
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("AC-2.2.2")]
    [TestCategory("AC-2.2.3")]
    public async Task GetAvailabilityGeeftBadRequestVoorOngeldigeSpecialistId()
    {
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);

        var response = await CreateController(scheduling.Object)
            .GetAvailability(ReferralTreatmentId, specialistId: 0, weekStart: null, CancellationToken.None);

        Assert.IsInstanceOfType<BadRequestObjectResult>(response.Result);
        scheduling.VerifyNoOtherCalls();
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("AC-2.2.2")]
    [TestCategory("AC-2.2.3")]
    public async Task GetAvailabilityGeeftSchemaVoorGevraagdeSpecialistEnWeekTerug()
    {
        var weekStart = new DateTime(2027, 1, 11);
        var schedule = new WeekScheduleDto(
            weekStart,
            weekStart.AddDays(6),
            2,
            CalendarChecked: true,
            [new DayScheduleDto(weekStart, [weekStart.AddHours(9)])]);
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);
        scheduling.Setup(service => service.GetWeekScheduleAsync(
                PatientUserId, ReferralTreatmentId, SpecialistId, weekStart, It.IsAny<CancellationToken>()))
            .ReturnsAsync(schedule);

        var response = await CreateController(scheduling.Object)
            .GetAvailability(ReferralTreatmentId, SpecialistId, weekStart, CancellationToken.None);

        var result = response.Result as OkObjectResult;
        Assert.IsNotNull(result);
        Assert.AreSame(schedule, result.Value);
        scheduling.VerifyAll();
    }

    [TestMethod]
    [TestCategory("AC-2.2.1")]
    [TestCategory("AC-2.2.2")]
    [TestCategory("AC-2.2.3")]
    public async Task GetAvailabilityGeeftNotFoundAlsVerwijzingOfSpecialistNietToegankelijkIs()
    {
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);
        scheduling.Setup(service => service.GetWeekScheduleAsync(
                PatientUserId, ReferralTreatmentId, SpecialistId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((WeekScheduleDto?)null);

        var response = await CreateController(scheduling.Object)
            .GetAvailability(ReferralTreatmentId, SpecialistId, weekStart: null, CancellationToken.None);

        Assert.IsInstanceOfType<NotFoundResult>(response.Result);
        scheduling.VerifyAll();
    }

    private static AppointmentSchedulingController CreateController(IAppointmentSchedulingService scheduling)
    {
        var controller = new AppointmentSchedulingController(
            scheduling,
            Mock.Of<IEmailService>(),
            new ConfigurationBuilder().AddInMemoryCollection().Build(),
            NullLogger<AppointmentSchedulingController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, PatientUserId.ToString())], "UnitTest"))
                }
            }
        };

        return controller;
    }
}
