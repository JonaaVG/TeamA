using System.Security.Claims;
using GentleHealersApi.Controllers;
using GentleHealersApi.DTOs.Referral;
using GentleHealersApi.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace GentleHealersApi.Tests.Epic2.US_2_1;

[TestClass]
public sealed class US_2_1_ReferralOverviewControllerTests
{
    private const int PatientUserId = 26014;

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    public async Task GetPatientReferralsGeeftLijstVanDeIngelogdePatientTerug()
    {
        var referrals = new List<ReferralOverviewDto>
        {
            new()
            {
                ReferralTreatmentId = 81021,
                CreatedAt = new DateTime(2026, 12, 1),
                Department = "Dermatologie",
                TreatmentDescription = "Dermatologisch consult",
                GeneralPractitionerName = "Dr. Test Huisarts",
                ExpiresAt = new DateTime(2026, 12, 15)
            }
        };
        var service = new Mock<IReferralService>(MockBehavior.Strict);
        service.Setup(x => x.GetOpenReferralsAsync(PatientUserId)).ReturnsAsync(referrals);

        var result = await CreateController(service.Object).GetPatientReferrals();

        var response = result as OkObjectResult;
        Assert.IsNotNull(response);
        Assert.AreSame(referrals, response.Value);
        service.Verify(x => x.GetOpenReferralsAsync(PatientUserId), Times.Once);
        service.VerifyNoOtherCalls();
    }

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    public async Task GetPatientReferralsGeeftEenLegeLijstTerugAlsErGeenActieveVerwijzingenZijn()
    {
        var referrals = new List<ReferralOverviewDto>();
        var service = new Mock<IReferralService>(MockBehavior.Strict);
        service.Setup(x => x.GetOpenReferralsAsync(PatientUserId)).ReturnsAsync(referrals);

        var result = await CreateController(service.Object).GetPatientReferrals();

        var response = result as OkObjectResult;
        Assert.IsNotNull(response);
        Assert.AreSame(referrals, response.Value);
        service.VerifyAll();
    }

    [TestMethod]
    [TestCategory("AC-2.1.1")]
    public async Task GetPatientReferralsGeeftForbidAlsDeServiceToegangWeigert()
    {
        var service = new Mock<IReferralService>(MockBehavior.Strict);
        service.Setup(x => x.GetOpenReferralsAsync(PatientUserId))
            .ThrowsAsync(new UnauthorizedAccessException("Geen toegang."));

        var result = await CreateController(service.Object).GetPatientReferrals();

        Assert.IsInstanceOfType<ForbidResult>(result);
        service.VerifyAll();
    }

    private static ReferralController CreateController(IReferralService service)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppSettings:PortalBaseUrl"] = "https://test.invalid"
            })
            .Build();

        return new ReferralController(
            service,
            Mock.Of<IEmailService>(),
            NullLogger<ReferralController>.Instance,
            configuration)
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
    }
}
