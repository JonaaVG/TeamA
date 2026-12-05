using System.Security.Claims;
using GentleHealersApi.Controllers;
using GentleHealersApi.DTOs.Appointment;
using GentleHealersApi.Exceptions;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace GentleHealersApi.Tests.Epic2.US_2_6.ControllerTests;

[TestClass]
public sealed class AppointmentsControllerTests
{
    private const int PatientUserId = 7026;
    private Mock<IAppointmentService> _appointmentService = null!;
    private AppointmentsController _controller = null!;

    [TestInitialize]
    public void Setup()
    {
        _appointmentService = new Mock<IAppointmentService>(MockBehavior.Strict);
        _controller = new AppointmentsController(_appointmentService.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, PatientUserId.ToString())],
                        authenticationType: "UnitTest"))
                }
            }
        };
    }

    [TestMethod]
    public async Task GetMineReturnsAppointmentsForTheAuthenticatedPatient()
    {
        IReadOnlyList<AppointmentDto> appointments = [CreateAppointment()];
        _appointmentService
            .Setup(service => service.GetMineAsync(PatientUserId))
            .ReturnsAsync(appointments);

        var action = await _controller.GetMine();

        var result = action as OkObjectResult;
        Assert.IsNotNull(result);
        Assert.AreEqual(StatusCodes.Status200OK, result.StatusCode);
        Assert.AreSame(appointments, result.Value);
        _appointmentService.Verify(service => service.GetMineAsync(PatientUserId), Times.Once);
    }

    [TestMethod]
    public async Task GetMineReturnsAnEmptyListWhenThePatientHasNoAppointments()
    {
        IReadOnlyList<AppointmentDto> appointments = Array.Empty<AppointmentDto>();
        _appointmentService
            .Setup(service => service.GetMineAsync(PatientUserId))
            .ReturnsAsync(appointments);

        var action = await _controller.GetMine();

        var result = action as OkObjectResult;
        Assert.IsNotNull(result);
        Assert.AreEqual(StatusCodes.Status200OK, result.StatusCode);
        Assert.AreSame(appointments, result.Value);
        _appointmentService.Verify(service => service.GetMineAsync(PatientUserId), Times.Once);
    }

    [TestMethod]
    public async Task GetMineReturnsForbiddenWhenTheServiceRejectsAccess()
    {
        _appointmentService
            .Setup(service => service.GetMineAsync(PatientUserId))
            .ThrowsAsync(new AppointmentForbiddenException());

        var action = await _controller.GetMine();

        Assert.IsInstanceOfType<ForbidResult>(action);
        _appointmentService.Verify(service => service.GetMineAsync(PatientUserId), Times.Once);
    }

    private static AppointmentDto CreateAppointment() => new(
        Id: 2601,
        ReferralTreatmentId: 26011,
        StartTime: new DateTime(2027, 1, 12, 10, 0, 0),
        EndTime: new DateTime(2027, 1, 12, 10, 30, 0),
        Status: "Not completed",
        PatientName: "Mila de Vries",
        SpecialistName: "Noor van Dijk",
        SpecialtyName: "Dermatologie",
        LocationName: "Medisch Centrum Centrum",
        ReferrerNote: null,
        Treatments: [new AppointmentTreatmentDto(26, "DERM-01", "Dermatologisch consult", false, null, null)],
        Actions: new AppointmentActionsDto(false, null, false, false, false, false, false, false));
}
