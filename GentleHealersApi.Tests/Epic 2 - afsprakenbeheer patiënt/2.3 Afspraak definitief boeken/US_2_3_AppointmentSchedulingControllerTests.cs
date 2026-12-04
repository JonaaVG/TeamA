using System.Security.Claims;
using System.Text.Json;
using GentleHealersApi.Controllers;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace GentleHealersApi.Tests.Epic2.US_2_3;

[TestClass]
public sealed class US_2_3_AppointmentSchedulingControllerTests
{
    private const int PatientUserId = 2901;
    private const int ReferralTreatmentId = 3901;
    private const int SpecialistId = 4901;
    private static readonly DateTime StartTime = new(2027, 1, 12, 10, 0, 0);

    [TestMethod]
    [TestCategory("AC-2.3.1")]
    public async Task CreatedResulteertIn201EnDeControllerVraagtDeBoekingOpBijDeService()
    {
        var (controller, scheduling, email) = CreateController(BookingStatus.Created);

        var response = await controller.Book(
            ReferralTreatmentId,
            new CreateAppointmentRequest(SpecialistId, StartTime, AcceptsRecordAccess: true),
            CancellationToken.None);

        Assert.AreEqual(StatusCodes.Status201Created, ((ObjectResult)response).StatusCode);
        scheduling.Verify(service => service.BookReferralAppointmentAsync(
            PatientUserId,
            ReferralTreatmentId,
            It.Is<CreateAppointmentRequest>(request =>
                request.SpecialistId == SpecialistId &&
                request.StartTime == StartTime &&
                request.AcceptsRecordAccess),
            It.IsAny<CancellationToken>()), Times.Once);
        email.Verify(service => service.SendAsync(It.IsAny<GentleHealersApi.DTOs.EmailRequest>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [TestCategory("AC-2.3.2")]
    public async Task TooSoonResulteertIn400MetUitlegEnVerstuurtGeenMail()
    {
        var (controller, _, email) = CreateController(BookingStatus.TooSoon);

        var response = await controller.Book(
            ReferralTreatmentId,
            new CreateAppointmentRequest(SpecialistId, StartTime, AcceptsRecordAccess: true),
            CancellationToken.None);

        var result = response as BadRequestObjectResult;
        Assert.IsNotNull(result);
        StringAssert.Contains(ReadMessage(result.Value), "24 uur");
        email.Verify(service => service.SendAsync(It.IsAny<GentleHealersApi.DTOs.EmailRequest>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [TestCategory("AC-2.3.3")]
    public async Task OntbrekendAkkoordResulteertIn400EnErWordtGeenBoekingOpgeslagen()
    {
        var (controller, scheduling, email) = CreateController(BookingStatus.ConsentRequired);

        var response = await controller.Book(
            ReferralTreatmentId,
            new CreateAppointmentRequest(SpecialistId, StartTime, AcceptsRecordAccess: false),
            CancellationToken.None);

        var result = response as BadRequestObjectResult;
        Assert.IsNotNull(result);
        StringAssert.Contains(ReadMessage(result.Value), "akkoord");
        scheduling.Verify(service => service.BookReferralAppointmentAsync(
            PatientUserId, ReferralTreatmentId,
            It.Is<CreateAppointmentRequest>(request => !request.AcceptsRecordAccess),
            It.IsAny<CancellationToken>()), Times.Once);
        email.Verify(service => service.SendAsync(It.IsAny<GentleHealersApi.DTOs.EmailRequest>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [TestCategory("AC-2.3.1")]
    public async Task NietBeschikbaarTijdslotResulteertIn409EnVerstuurtGeenMail()
    {
        var (controller, _, email) = CreateController(BookingStatus.SlotUnavailable);

        var response = await controller.Book(
            ReferralTreatmentId,
            new CreateAppointmentRequest(SpecialistId, StartTime, AcceptsRecordAccess: true),
            CancellationToken.None);

        var result = response as ConflictObjectResult;
        Assert.IsNotNull(result);
        StringAssert.Contains(ReadMessage(result.Value), "niet meer beschikbaar");
        email.Verify(service => service.SendAsync(It.IsAny<GentleHealersApi.DTOs.EmailRequest>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    private static (AppointmentSchedulingController Controller,
        Mock<IAppointmentSchedulingService> Scheduling, Mock<IEmailService> Email) CreateController(
        BookingStatus status)
    {
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);
        scheduling.Setup(service => service.BookReferralAppointmentAsync(
                PatientUserId, ReferralTreatmentId, It.IsAny<CreateAppointmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingResult(status,
                status == BookingStatus.Created
                    ? new AppointmentCreatedDto(6701, StartTime, StartTime.AddMinutes(30), SpecialistId, "Noor Specialist")
                    : null));

        var email = new Mock<IEmailService>(MockBehavior.Strict);
        email.Setup(service => service.SendAsync(
                It.IsAny<GentleHealersApi.DTOs.EmailRequest>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        scheduling.Setup(service => service.GetConfirmationMailAsync(
                PatientUserId, 6701, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GentleHealersApi.DTOs.Appointment.AppointmentConfirmationMailDto(
                5701,
                "mila.devries@example.test",
                "Mila",
                new GentleHealersApi.DTOs.AppointmentMailDetails(
                    StartTime, StartTime.AddMinutes(30), "Dermatologie", "Noor Specialist",
                    "Testlocatie", "Teststraat 1, 1234 AB Best", "Neem de verwijsbrief mee")));

        var controller = new AppointmentSchedulingController(
            scheduling.Object,
            email.Object,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppSettings:PortalBaseUrl"] = "https://example.test"
            }).Build(),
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

        return (controller, scheduling, email);
    }

    private static string ReadMessage(object? value)
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(value));
        return json.RootElement.GetProperty("message").GetString() ?? string.Empty;
    }
}
