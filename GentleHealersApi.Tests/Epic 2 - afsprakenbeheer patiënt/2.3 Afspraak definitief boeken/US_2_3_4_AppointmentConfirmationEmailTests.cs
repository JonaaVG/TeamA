using System.Security.Claims;
using System.Text.Json;
using GentleHealersApi.Controllers;
using GentleHealersApi.DTOs;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Services.Email;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace GentleHealersApi.Tests.Epic2.US_2_3;

[TestClass]
public sealed class US_2_3_4_AppointmentConfirmationEmailTests
{
    [TestMethod]
    [TestCategory("AC-2.3.4")]
    [TestCategory("TC-2.3.4-01-Mailinhoud")]
    [TestCategory("TC-2.3.4-02-Behandelingsinstructies")]
    public async Task SuccesvolleBoekingVerstuurtMailMetJuisteAfspraakEnBehandelingsinstructies()
    {
        var details = new AppointmentMailDetails(
            new DateTime(2027, 1, 12, 10, 0, 0),
            new DateTime(2027, 1, 12, 10, 30, 0),
            "Dermatologie",
            "Noor Test",
            "Medisch Centrum Centrum",
            "Voorbeeldstraat 10, 5211 AA ’s-Hertogenbosch",
            "Neem uw verwijsbrief mee en kom 10 minuten eerder");
        var emailService = new Mock<IEmailService>(MockBehavior.Strict);
        EmailRequest? sentRequest = null;
        emailService
            .Setup(service => service.SendAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .Callback<EmailRequest, CancellationToken>((request, _) => sentRequest = request)
            .Returns(Task.CompletedTask);

        var controller = CreateController(
            emailService.Object,
            details,
            BookingStatus.Created);

        var response = await controller.Book(
            987,
            new CreateAppointmentRequest(42, details.Start, AcceptsRecordAccess: true),
            CancellationToken.None);

        var result = (ObjectResult)response;
        Assert.AreEqual(StatusCodes.Status201Created, result.StatusCode);
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        Assert.IsTrue(payload.RootElement.GetProperty("emailSent").GetBoolean(),
            "De API hoort te melden dat de mailservice de bevestigingsmail heeft geaccepteerd.");
        Assert.IsNotNull(sentRequest, "Bij een opgeslagen afspraak hoort een bevestigingsmail te worden aangeboden.");
        Assert.AreEqual("mila.devries@example.test", sentRequest!.ToEmail);
        Assert.AreEqual(EmailType.AppointmentConfirmation, sentRequest.Type);
        Assert.AreEqual(details, sentRequest.Appointment);

        var (_, html, text) = EmailTemplates.Build(sentRequest);
        var content = $"{html}\n{text}";
        StringAssert.Contains(content, "12 januari 2027");
        StringAssert.Contains(content, "10:00 - 10:30");
        StringAssert.Contains(content, "Dermatologie");
        StringAssert.Contains(content, "Medisch Centrum Centrum");
        StringAssert.Contains(content, "Voorbeeldstraat 10, 5211 AA ’s-Hertogenbosch");
        StringAssert.Contains(content, "Neem uw verwijsbrief mee en kom 10 minuten eerder");
        Assert.IsFalse(content.Contains("Nuchter blijven", StringComparison.OrdinalIgnoreCase),
            "Instructies van een andere behandeling horen niet in de bevestigingsmail.");
        emailService.VerifyAll();
    }

    [TestMethod]
    [TestCategory("AC-2.3.4")]
    [TestCategory("TC-2.3.4-03-MailverzendingMislukt")]
    public async Task MailfoutMaaktSuccesvolleBoekingNietOngedaan()
    {
        var details = new AppointmentMailDetails(
            new DateTime(2027, 1, 12, 10, 0, 0),
            new DateTime(2027, 1, 12, 10, 30, 0),
            "Dermatologie", "Noor Test", "Medisch Centrum Centrum",
            "Voorbeeldstraat 10, 5211 AA ’s-Hertogenbosch", "Neem uw verwijsbrief mee");
        var emailService = new Mock<IEmailService>(MockBehavior.Strict);
        emailService
            .Setup(service => service.SendAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Gecontroleerde mailstoring"));

        var controller = CreateController(emailService.Object, details, BookingStatus.Created);

        var response = await controller.Book(
            987,
            new CreateAppointmentRequest(42, details.Start, AcceptsRecordAccess: true),
            CancellationToken.None);

        var result = (ObjectResult)response;
        Assert.AreEqual(StatusCodes.Status201Created, result.StatusCode,
            "Een mailstoring mag een reeds opgeslagen afspraak niet als mislukte boeking teruggeven.");
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        Assert.IsFalse(payload.RootElement.GetProperty("emailSent").GetBoolean(),
            "De API moet melden dat de bevestigingsmail niet is verzonden.");
        emailService.VerifyAll();
    }

    private static AppointmentSchedulingController CreateController(
        IEmailService emailService,
        AppointmentMailDetails mailDetails,
        BookingStatus bookingStatus)
    {
        var scheduling = new Mock<IAppointmentSchedulingService>(MockBehavior.Strict);
        scheduling
            .Setup(service => service.BookReferralAppointmentAsync(
                987, 987, It.IsAny<CreateAppointmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BookingResult(
                bookingStatus,
                bookingStatus == BookingStatus.Created
                    ? new AppointmentCreatedDto(1234, mailDetails.Start, mailDetails.End, 42, mailDetails.SpecialistName)
                    : null));
        scheduling
            .Setup(service => service.GetConfirmationMailAsync(987, 1234, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppointmentConfirmationMailDto(56, "mila.devries@example.test", "Mila", mailDetails));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppSettings:PortalBaseUrl"] = "https://example.test"
            })
            .Build();
        var controller = new AppointmentSchedulingController(
            scheduling.Object,
            emailService,
            configuration,
            NullLogger<AppointmentSchedulingController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, "987")], "Test"))
                }
            }
        };

        return controller;
    }
}
