using System.Reflection;
using System.Security.Claims;
using GentleHealersApi.Controllers.Patient;
using GentleHealersApi.DTOs.Patient;
using GentleHealersApi.Services.Interfaces.Patient;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Moq;

namespace GentleHealersApi.Tests.US_3_1;

[TestClass]
public sealed class US_3_1_PatientRecordDocumentsControllerTests
{
    private const int UserId = 824;
    private const int PatientId = 164;
    private const int RecordItemId = 73;
    private Mock<IPatientRecordDocumentService> _documents = null!;
    private PatientRecordDocumentsController _controller = null!;

    [TestInitialize]
    public void Setup()
    {
        _documents = new Mock<IPatientRecordDocumentService>(MockBehavior.Strict);
        _controller = new PatientRecordDocumentsController(_documents.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, UserId.ToString())],
                        authenticationType: "UnitTest"))
                }
            }
        };
    }

    [TestMethod]
    public async Task Get_PassesRoutePatientAndAuthenticatedUserToService()
    {
        IReadOnlyList<PatientRecordDocumentDto> expected =
        [new PatientRecordDocumentDto(RecordItemId, "Testverslag", DateTime.Today, "test.pdf")];
        _documents.Setup(x => x.GetDocumentsAsync(PatientId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await _controller.Get(PatientId, CancellationToken.None);

        Assert.IsInstanceOfType<OkObjectResult>(result.Result);
        var ok = (OkObjectResult)result.Result!;
        Assert.AreSame(expected, ok.Value);
        _documents.Verify(x => x.GetDocumentsAsync(PatientId, UserId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task GetContent_WhenDocumentIsVisible_ReturnsFileContent()
    {
        byte[] content = [37, 80, 68, 70];
        _documents.Setup(x => x.GetContentAsync(PatientId, UserId, RecordItemId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PatientRecordDocumentContent(content, "application/pdf", "test.pdf"));

        var result = await _controller.GetContent(PatientId, RecordItemId, CancellationToken.None);

        Assert.IsInstanceOfType<FileContentResult>(result);
        var file = (FileContentResult)result;
        CollectionAssert.AreEqual(content, file.FileContents);
        Assert.AreEqual("application/pdf", file.ContentType);
        _documents.Verify(x => x.GetContentAsync(PatientId, UserId, RecordItemId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task GetContent_WhenDocumentIsNotVisible_ReturnsNotFound()
    {
        _documents.Setup(x => x.GetContentAsync(PatientId, UserId, RecordItemId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PatientRecordDocumentContent?)null);

        var result = await _controller.GetContent(PatientId, RecordItemId, CancellationToken.None);

        Assert.IsInstanceOfType<NotFoundResult>(result);
    }

    [TestMethod]
    public void ControllerRequiresAuthenticationAndExposesReadOnlyActions()
    {
        Assert.IsNotNull(typeof(PatientRecordDocumentsController).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());

        var actions = typeof(PatientRecordDocumentsController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.AreEqual(2, actions.Length, "The document API should expose only list and content actions.");
        Assert.IsTrue(actions.All(action => action.GetCustomAttribute<HttpGetAttribute>() is not null));
        Assert.IsFalse(actions.Any(action => action.GetCustomAttribute<HttpPostAttribute>() is not null));
        Assert.IsFalse(actions.Any(action => action.GetCustomAttribute<HttpPutAttribute>() is not null));
        Assert.IsFalse(actions.Any(action => action.GetCustomAttribute<HttpDeleteAttribute>() is not null));
    }
}
