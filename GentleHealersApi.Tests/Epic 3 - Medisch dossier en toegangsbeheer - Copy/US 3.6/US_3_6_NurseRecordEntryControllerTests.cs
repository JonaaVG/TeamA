using System.Reflection;
using System.Security.Claims;
using GentleHealersApi.Controllers;
using GentleHealersApi.Controllers.Patient;
using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;

namespace GentleHealersApi.Tests.US_3_6;

[TestClass]
[TestCategory("Unit")]
[TestCategory("US3.6")]
public sealed class US_3_6_NurseRecordEntryControllerTests
{
    private const int UserId = 824;
    private const int PatientId = 164;
    private const int RecordItemId = 73;
    private Mock<IPatientRecordItemService> _items = null!;

    [TestInitialize]
    public void Setup()
    {
        _items = new Mock<IPatientRecordItemService>(MockBehavior.Strict);
    }

    [TestMethod]
    public async Task NurseAdd_ReturnsCreatedAndPassesAuthenticatedUserToService()
    {
        var request = new SavePatientRecordItemRequest("TreatmentReport", "Observatie", "Patiënt voelt zich beter.");
        var expected = new PatientRecordItemDto(
            RecordItemId, PatientId, "TreatmentReport", "Observatie", "Patiënt voelt zich beter.",
            "Noor Verpleegkundige", "Nurse", DateTime.UtcNow);
        _items.Setup(service => service.AddAsync(PatientId, request, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var controller = CreateItemsController("Nurse");
        var result = await controller.Add(PatientId, request, CancellationToken.None);

        var created = result.Result as ObjectResult;
        Assert.IsNotNull(created);
        Assert.AreEqual(StatusCodes.Status201Created, created.StatusCode);
        Assert.AreSame(expected, created.Value);
        _items.Verify(service => service.AddAsync(PatientId, request, UserId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task NurseUpload_ReturnsCreatedAndPassesFormToService()
    {
        using var stream = new MemoryStream([37, 80, 68, 70]);
        IFormFile file = new FormFile(stream, 0, stream.Length, "file", "observatie.pdf");
        var request = new SavePatientRecordItemFormRequest("Document", "Observatie", null, file);
        var expected = new PatientRecordItemDto(
            RecordItemId, PatientId, "Document", "Observatie", null,
            "Noor Verpleegkundige", "Nurse", DateTime.UtcNow, "observatie.pdf");
        _items.Setup(service => service.AddFormAsync(PatientId, request, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var controller = CreateItemsController("Nurse");
        var result = await controller.AddWithDocument(PatientId, request, CancellationToken.None);

        var created = result.Result as ObjectResult;
        Assert.IsNotNull(created);
        Assert.AreEqual(StatusCodes.Status201Created, created.StatusCode);
        Assert.AreSame(expected, created.Value);
        _items.Verify(service => service.AddFormAsync(PatientId, request, UserId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task NurseSearch_ReturnsMinimalPatientIdentityAndPassesPagingToService()
    {
        const string query = "patient@example.test";
        var expected = new NursePatientSearchPageDto(
            [new NursePatientSearchResultDto(PatientId, "Mila", "Jansen", query)], 1, 20, 1);
        var patientService = new Mock<IPatientService>(MockBehavior.Strict);
        patientService.Setup(service => service.SearchPatientsForNurseAsync(query, UserId, 1, 20))
            .ReturnsAsync(expected);
        var controller = CreatePatientController(patientService.Object, "Nurse");

        var result = await controller.SearchForNurse(query, 1, 20);

        var ok = result.Result as OkObjectResult;
        Assert.IsNotNull(ok);
        Assert.AreSame(expected, ok.Value);
        patientService.Verify(service => service.SearchPatientsForNurseAsync(query, UserId, 1, 20), Times.Once);
        CollectionAssert.AreEquivalent(
            new[] { "PatientId", "FirstName", "LastName", "Email" },
            typeof(NursePatientSearchResultDto).GetProperties().Select(property => property.Name).ToArray());
    }

    [TestMethod]
    public async Task NurseRecordSummary_ReturnsOnlyNameAndEmailIdentityFields()
    {
        var expected = new PatientRecordPatientDto(PatientId, "Mila", "Jansen", "patient@example.test");
        var patientService = new Mock<IPatientService>(MockBehavior.Strict);
        patientService.Setup(service => service.GetPatientRecordPatientAsync(PatientId, UserId))
            .ReturnsAsync(expected);
        var controller = CreatePatientController(patientService.Object, "Nurse");

        var result = await controller.GetRecordSummary(PatientId);

        var ok = result.Result as OkObjectResult;
        Assert.IsNotNull(ok);
        Assert.AreSame(expected, ok.Value);
        patientService.Verify(service => service.GetPatientRecordPatientAsync(PatientId, UserId), Times.Once);
        CollectionAssert.AreEquivalent(
            new[] { "PatientId", "FirstName", "LastName", "Email" },
            typeof(PatientRecordPatientDto).GetProperties().Select(property => property.Name).ToArray());
    }

    [TestMethod]
    public void NurseCanOpenOnlyTheAddRouteAndCannotReadRecordEndpoints()
    {
        AssertRoles<PatientController>(nameof(PatientController.SearchForNurse), "Nurse");
        AssertRoles<PatientController>(nameof(PatientController.GetRecordSummary),
            "GeneralPractitioner", "Specialist", "Nurse");

        AssertRoles<PatientRecordItemsController>(nameof(PatientRecordItemsController.Add),
            "GeneralPractitioner", "Specialist", "Nurse");
        AssertRoles<PatientRecordItemsController>(nameof(PatientRecordItemsController.AddWithDocument),
            "GeneralPractitioner", "Specialist", "Nurse");

        AssertRoles<PatientRecordItemsController>(nameof(PatientRecordItemsController.Get),
            "Patient", "GeneralPractitioner", "Specialist");
        AssertRoles<PatientRecordItemsController>(nameof(PatientRecordItemsController.GetTreatmentHistory),
            "GeneralPractitioner", "Specialist");
        AssertRoles<PatientRecordDocumentsController>(nameof(PatientRecordDocumentsController.Get),
            "Patient", "GeneralPractitioner", "Specialist");
        AssertRoles<PatientRecordDocumentsController>(nameof(PatientRecordDocumentsController.GetContent),
            "Patient", "GeneralPractitioner", "Specialist");
        AssertRoles<PatientMedicationController>(nameof(PatientMedicationController.GetAll),
            "Patient", "GeneralPractitioner", "Specialist");
        AssertRoles<PatientAllergyController>(nameof(PatientAllergyController.GetAll),
            "Patient", "GeneralPractitioner", "Specialist");
    }

    private PatientRecordItemsController CreateItemsController(string role) => new(_items.Object)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = CreateHttpContext(role)
        }
    };

    private static PatientController CreatePatientController(IPatientService service, string role)
    {
        var registration = new Mock<IPatientRegistrationService>(MockBehavior.Strict);
        var email = new Mock<IEmailService>(MockBehavior.Strict);
        var logger = new Mock<ILogger<PatientController>>();
        return new PatientController(service, registration.Object, email.Object, logger.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = CreateHttpContext(role)
            }
        };
    }

    private static DefaultHttpContext CreateHttpContext(string role) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, UserId.ToString()),
            new Claim(ClaimTypes.Role, role)
        ], authenticationType: "UnitTest"))
    };

    private static void AssertRoles<TController>(string actionName, params string[] expectedRoles)
    {
        var action = typeof(TController).GetMethod(actionName, BindingFlags.Instance | BindingFlags.Public);
        Assert.IsNotNull(action, $"Action {typeof(TController).Name}.{actionName} ontbreekt.");
        var roles = action.GetCustomAttribute<AuthorizeAttribute>()?.Roles;
        Assert.IsNotNull(roles, $"Action {actionName} mist expliciete rolbeveiliging.");
        CollectionAssert.AreEquivalent(expectedRoles, roles.Split(',', StringSplitOptions.TrimEntries));
    }
}
