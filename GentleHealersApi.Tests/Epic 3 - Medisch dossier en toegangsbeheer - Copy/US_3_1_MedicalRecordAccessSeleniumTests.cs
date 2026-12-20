using System.Data;
using System.Text.Json;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Infrastructure;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace GentleHealersApi.Tests.US_3_1;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
public sealed class US_3_1_MedicalRecordAccessSeleniumTests : TestBase
{
    private static string ConnectionString => TestConfiguration.Configuration
        .GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection ontbreekt in de Testing-configuratie.");

    [TestMethod]
    [TestCategory("AC-3.1.1")]
    public void PatientOpentViaMenuEigenDossierEnZietEigenDocument()
    {
        var patient = CreatePatientScenario();
        const string documentTitle = "US 3.1 eigen dossier document";
        int recordItemId = InsertDocument(patient, documentTitle);

        SignIn(patient.PatientUser);
        _driver.FindElement(By.CssSelector(".menu-trigger")).Click();
        WaitForElement(By.CssSelector(".nav-menu-link"));
        _driver.FindElements(By.CssSelector(".nav-menu-link"))
            .Single(link => link.Text.Trim() == "Medisch dossier")
            .Click();

        AssertPatientDossier(patient);
        AssertDocumentLink(patient, recordItemId, documentTitle);
    }

    [TestMethod]
    [TestCategory("AC-3.1.1")]
    public void PatientZietMedicatieEnAllergieInEigenDossier()
    {
        var patient = CreatePatientScenario();
        const string medicationName = "US 3.1 testmedicatie zichtbaar";
        const string allergySubstance = "US 3.1 testallergie zichtbaar";

        SignInFresh(patient.GeneralPractitioner);
        AddMedicationAndAllergy(patient.Patient.PatientId, medicationName, allergySubstance);

        SignInFresh(patient.PatientUser);
        OpenOwnDossier(patient);

        Assert.IsTrue(WaitForText(By.CssSelector("td"), medicationName));
        Assert.IsTrue(WaitForText(By.CssSelector("td"), "500 mg"));
        Assert.IsTrue(WaitForText(By.CssSelector("td"), "2x per dag"));
        Assert.IsTrue(WaitForText(By.CssSelector("td"), allergySubstance));
        Assert.IsTrue(WaitForText(By.CssSelector("td"), "Matig"));
    }

    [TestMethod]
    [TestCategory("AC-3.1.2")]
    public void PatientZietBijgewerkteMedicatieEnAllergieNaOpnieuwOpenen()
    {
        var patient = CreatePatientScenario();
        const string initialMedication = "US 3.1 startmedicatie";
        const string initialAllergy = "US 3.1 startallergie";
        const string updatedMedication = "US 3.1 bijgewerkte medicatie";
        const string updatedAllergy = "US 3.1 bijgewerkte allergie";

        SignInFresh(patient.GeneralPractitioner);
        AddMedicationAndAllergy(patient.Patient.PatientId, initialMedication, initialAllergy);

        SignInFresh(patient.PatientUser);
        OpenOwnDossier(patient);
        Assert.IsTrue(WaitForText(By.CssSelector("td"), initialMedication));
        Assert.IsTrue(WaitForText(By.CssSelector("td"), initialAllergy));

        SignInFresh(patient.GeneralPractitioner);
        AddMedicationAndAllergy(patient.Patient.PatientId, updatedMedication, updatedAllergy);

        SignInFresh(patient.PatientUser);
        OpenOwnDossier(patient);
        Assert.IsTrue(WaitForText(By.CssSelector("td"), updatedMedication));
        Assert.IsTrue(WaitForText(By.CssSelector("td"), updatedAllergy));
    }

    [TestMethod]
    [TestCategory("AC-3.1.2")]
    public void PatientZietNieuwDocumentNaVernieuwen()
    {
        var patient = CreatePatientScenario();
        InsertDocument(patient, "US 3.1 bestaand document");

        SignIn(patient.PatientUser);
        OpenOwnDossier(patient);
        Assert.IsTrue(WaitForText(By.CssSelector("li"), "US 3.1 bestaand document"));

        const string updatedTitle = "US 3.1 bijgewerkt document";
        InsertDocument(patient, updatedTitle);
        _driver.Navigate().Refresh();

        Assert.IsTrue(WaitForText(By.CssSelector("li"), updatedTitle));
    }

    [TestMethod]
    [TestCategory("AC-3.1.3")]
    public void PatientKanAnderDossierNietOpenenEnKrijgtGeenAnderDocumentViaApi()
    {
        var patientA = CreatePatientScenario();
        var patientB = CreatePatientScenario();
        const string privateDocumentTitle = "US 3.1 privé document andere patiënt";
        InsertDocument(patientB, privateDocumentTitle);

        SignIn(patientA.PatientUser);
        _driver.Navigate().GoToUrl($"{BaseUrl}/patienten/{patientB.Patient.PatientId}/dossier");

        Assert.IsTrue(WaitForUrlContains("/access-denied"), "Een patiënt mag geen patiënt-ID in de staffroute gebruiken.");
        var response = RequestApi("GET", $"/api/patient/{patientB.Patient.PatientId}/documents");
        Assert.IsFalse(response.Body.Contains(privateDocumentTitle, StringComparison.Ordinal),
            "De documenten-API mag geen document van een andere patiënt teruggeven.");
        Assert.IsTrue(response.StatusCode is 200 or 403 or 404,
            $"Onverwachte responsecode voor een ander patiëntdossier: {response.StatusCode}.");
    }

    [TestMethod]
    [TestCategory("AC-3.1.4")]
    public void NietIngelogdeGebruikerWordtNaarLoginGestuurd()
    {
        _driver.Navigate().GoToUrl($"{BaseUrl}/patient/medisch-dossier");

        Assert.IsTrue(WaitForUrlContains("/login"));
        Assert.IsFalse(_driver.PageSource.Contains("Medicijn", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(_driver.PageSource.Contains("Allergieën", StringComparison.OrdinalIgnoreCase));
        var apiResponse = RequestApi("GET", "/api/patient/1/documents");
        Assert.AreEqual(401, apiResponse.StatusCode, "De documenten-API moet een niet-ingelogde gebruiker weigeren.");
    }

    [TestMethod]
    [DataRow(RoleType.Specialist)]
    [DataRow(RoleType.Nurse)]
    [DataRow(RoleType.AdministrativeStaff)]
    [DataRow(RoleType.SystemAdministrator)]
    [TestCategory("AC-3.1.4")]
    public void NietBevoegdeZorgrolKanDossierNietOpenen(RoleType role)
    {
        var patient = CreatePatientScenario();
        var user = new TestUserFactory(ConnectionString).CreateUser(role, $"us31_{role}");

        SignIn(user);
        _driver.Navigate().GoToUrl($"{BaseUrl}/patienten/{patient.Patient.PatientId}/dossier");

        Assert.IsTrue(WaitForUrlContains("/access-denied"), $"De rol {role} mag het dossier niet openen.");
        Assert.IsFalse(_driver.PageSource.Contains("US 3.1", StringComparison.Ordinal));
    }

    [TestMethod]
    [TestCategory("AC-3.1.4")]
    public void HuisartsZonderRelatieKrijgtGeenDossiergegevens()
    {
        var patient = CreatePatientScenario();
        const string privateDocumentTitle = "US 3.1 gekoppelde huisarts document";
        InsertDocument(patient, privateDocumentTitle);
        var unrelatedPractice = new TestPracticeFactory(ConnectionString).CreatePractice();
        var unrelatedGp = new TestUserFactory(ConnectionString).CreateGeneralPractitioner();
        LinkGeneralPractitioner(unrelatedGp.UserId, unrelatedPractice.PracticeId);

        SignIn(unrelatedGp);
        _driver.Navigate().GoToUrl($"{BaseUrl}/patienten/{patient.Patient.PatientId}/dossier");

        Assert.IsTrue(WaitForUrlContains($"/patienten/{patient.Patient.PatientId}/dossier"));
        var response = RequestApi("GET", $"/api/patient/{patient.Patient.PatientId}/documents");
        Assert.IsFalse(response.Body.Contains(privateDocumentTitle, StringComparison.Ordinal),
            "De API mag geen dossierdocumenten aan een niet-gekoppelde huisarts geven.");
        Assert.IsTrue(response.StatusCode is 200 or 403 or 404,
            $"Onverwachte responsecode voor een niet-gekoppelde huisarts: {response.StatusCode}.");
        Assert.IsFalse(_driver.PageSource.Contains(privateDocumentTitle, StringComparison.Ordinal));
    }

    [TestMethod]
    [TestCategory("AC-3.1.4")]
    public void GekoppeldeHuisartsKanDocumentenAlleenBekijken()
    {
        var patient = CreatePatientScenario();
        const string documentTitle = "US 3.1 gekoppelde huisarts document";
        int recordItemId = InsertDocument(patient, documentTitle);

        SignIn(patient.GeneralPractitioner);
        _driver.Navigate().GoToUrl($"{BaseUrl}/patienten/{patient.Patient.PatientId}/dossier");

        AssertPatientDossier(patient);
        AssertDocumentLink(patient, recordItemId, documentTitle);

        var documents = $"/api/patient/{patient.Patient.PatientId}/documents";
        var contentPath = $"{documents}/{recordItemId}/content";
        var contentResponse = RequestApi("GET", contentPath);
        Assert.AreEqual(200, contentResponse.StatusCode, "De gekoppelde huisarts mag de bestandsinhoud bekijken.");

        // US 3.5 staat een nieuwe upload toe. De bestaande bijlage blijft alleen-lezen.
        var upload = RequestApi("POST", documents, "%PDF-1.4 nieuw", "us31-nieuw.pdf");
        Assert.AreEqual(201, upload.StatusCode, "De gekoppelde huisarts mag een nieuw document toevoegen.");
        var putResponse = RequestApi("PUT", contentPath, "{}");
        var deleteResponse = RequestApi("DELETE", contentPath);
        Assert.IsTrue(putResponse.StatusCode is 404 or 405);
        Assert.IsTrue(deleteResponse.StatusCode is 404 or 405);
        Assert.AreEqual(contentResponse, RequestApi("GET", contentPath), "De bestaande bijlage moet ongewijzigd blijven.");
    }

    [TestMethod]
    [TestCategory("AC-3.1.5")]
    public void PatientKanDossierAlleenLezenEnSchrijfverzoekenWordenGeweigerd()
    {
        var patient = CreatePatientScenario();
        SignIn(patient.PatientUser);
        OpenOwnDossier(patient);

        Assert.IsFalse(_driver.FindElements(By.CssSelector("main button, main a")).Any(button =>
            button.Text.Contains("toevoegen", StringComparison.OrdinalIgnoreCase) ||
            button.Text.Contains("wijzigen", StringComparison.OrdinalIgnoreCase) ||
            button.Text.Contains("verwijderen", StringComparison.OrdinalIgnoreCase)));

        var documentWrite = RequestApi("POST", $"/api/patient/{patient.Patient.PatientId}/documents",
            "%PDF-1.4 nieuw", "us31-nieuw.pdf");
        var medicationWrite = RequestApi("POST",
            $"/api/patient/{patient.Patient.PatientId}/medications",
            "{\"medicationName\":\"Verboden testmedicatie\",\"dosage\":\"1\",\"frequency\":\"Dagelijks\"}");
        var allergyWrite = RequestApi("POST",
            $"/api/patient/{patient.Patient.PatientId}/allergies",
            "{\"substance\":\"Verboden testallergie\",\"severity\":\"Mild\"}");
        Assert.AreEqual(403, documentWrite.StatusCode);
        Assert.AreEqual(403, medicationWrite.StatusCode);
        Assert.AreEqual(403, allergyWrite.StatusCode);
    }

    private static PatientScenario CreatePatientScenario()
    {
        var connectionString = new SqlConnectionStringBuilder(ConnectionString);
        if (!connectionString.InitialCatalog.StartsWith("Test", StringComparison.OrdinalIgnoreCase))
            Assert.Inconclusive($"Dossier-Seleniumtests mogen alleen in een testdatabase schrijven, niet in '{connectionString.InitialCatalog}'.");

        var roles = new RoleSeeder(ConnectionString);
        roles.EnsureAllRolesExist();

        var practice = new TestPracticeFactory(ConnectionString).CreatePractice();
        var users = new TestUserFactory(ConnectionString);
        var gp = users.CreateGeneralPractitioner();
        var administrator = users.CreateUser(RoleType.SystemAdministrator, "us31_record_admin");
        LinkGeneralPractitioner(gp.UserId, practice.PracticeId);
        var patientUser = users.CreateUser(RoleType.Patient, "us31_patient");
        var patient = new TestPatientFactory(ConnectionString).CreateAsync(
            patientUser.UserId,
            practice.PracticeId,
            gp.UserId,
            new DateOnly(1992, 4, 12)).GetAwaiter().GetResult();

        string firstName = "Dossier";
        string lastName = $"Patient{Guid.NewGuid():N}"[..15];
        using (var connection = new SqlConnection(ConnectionString))
        {
            connection.Open();
            using var command = new SqlCommand(
                "UPDATE dbo.AppUser SET FirstName = @FirstName, LastName = @LastName WHERE UserId = @UserId;",
                connection);
            command.Parameters.Add("@FirstName", SqlDbType.NVarChar, 100).Value = firstName;
            command.Parameters.Add("@LastName", SqlDbType.NVarChar, 100).Value = lastName;
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = patientUser.UserId;
            command.ExecuteNonQuery();
        }

        return new PatientScenario(gp, patientUser, administrator, patient, practice.PracticeId, $"{firstName} {lastName}");
    }

    private static void LinkGeneralPractitioner(int userId, int practiceId)
    {
        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            "INSERT INTO dbo.GeneralPractitioner (UserId, PracticeId) VALUES (@UserId, @PracticeId);",
            connection);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        command.Parameters.Add("@PracticeId", SqlDbType.Int).Value = practiceId;
        command.ExecuteNonQuery();
    }

    private static int InsertDocument(PatientScenario scenario, string title)
    {
        byte[] content = [37, 80, 68, 70, 45, 49, 46, 52]; // %PDF-1.4 test payload
        const string sql = """
            EXEC sys.sp_set_session_context @key = N'UserId', @value = @CreatedByUserId;
            INSERT INTO dbo.RecordItem
                (PatientId, Type, Title, FileName, FileType, FileSizeBytes, FileContent, CreatedByUserId)
            OUTPUT INSERTED.RecordItemId
            VALUES
                (@PatientId, N'Document', @Title, N'us31-test.pdf', N'application/pdf', @Size, @Content, @CreatedByUserId);
            """;

        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@CreatedByUserId", SqlDbType.Int).Value = scenario.TestAdministrator.UserId;
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = scenario.Patient.PatientId;
        command.Parameters.Add("@Title", SqlDbType.NVarChar, 200).Value = title;
        command.Parameters.Add("@Size", SqlDbType.BigInt).Value = content.Length;
        command.Parameters.Add("@Content", SqlDbType.VarBinary, -1).Value = content;
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private void SignIn(TestUserAccount user)
    {
        var login = new LoginPage(_driver);
        login.Login(user.Email, user.Password);
        Assert.IsFalse(login.HasErrorMessage(), login.GetErrorMessage());
    }

    private void SignInFresh(TestUserAccount user)
    {
        ((IJavaScriptExecutor)_driver).ExecuteScript(
            "window.localStorage.removeItem('token'); window.localStorage.removeItem('userRole');");
        _driver.Navigate().GoToUrl($"{BaseUrl}/login");
        SignIn(user);
    }

    private void AddMedicationAndAllergy(int patientId, string medicationName, string allergySubstance)
    {
        var medicationBody = JsonSerializer.Serialize(new
        {
            medicationName,
            dosage = "500 mg",
            frequency = "2x per dag",
            isActive = true
        });
        var allergyBody = JsonSerializer.Serialize(new
        {
            substance = allergySubstance,
            severity = "Matig",
            isActive = true
        });

        var medicationResponse = RequestApi("POST", $"/api/patient/{patientId}/medications", medicationBody);
        Assert.AreEqual(201, medicationResponse.StatusCode,
            $"Testmedicatie kon niet worden aangemaakt: {medicationResponse.Body}");

        var allergyResponse = RequestApi("POST", $"/api/patient/{patientId}/allergies", allergyBody);
        Assert.AreEqual(201, allergyResponse.StatusCode,
            $"Testallergie kon niet worden aangemaakt: {allergyResponse.Body}");
    }

    private void OpenOwnDossier(PatientScenario patient)
    {
        _driver.Navigate().GoToUrl($"{BaseUrl}/patient/medisch-dossier");
        AssertPatientDossier(patient);
    }

    private void AssertPatientDossier(PatientScenario patient)
    {
        Assert.IsTrue(WaitForText(By.Id("page-title"), "Medisch dossier"));
        Assert.IsTrue(WaitForText(By.CssSelector("section[aria-labelledby='record-patient-heading'] p"), patient.DisplayName));
    }

    private void AssertDocumentLink(PatientScenario patient, int recordItemId, string title)
    {
        var path = $"/patienten/{patient.Patient.PatientId}/dossier/documenten/{recordItemId}";
        var link = By.CssSelector($"section[aria-labelledby='documents-heading'] li a[href='{path}']");
        Assert.IsTrue(WaitForText(link, "Bekijken"));
        var row = _driver.FindElement(link).FindElement(By.XPath("ancestor::li[1]"));
        StringAssert.Contains(row.Text, title);
    }

    private bool WaitForText(By selector, string text) => new WebDriverWait(_driver, TimeSpan.FromSeconds(10))
        .Until(driver => driver.FindElements(selector).Any(element =>
            element.Displayed && element.Text.Contains(text, StringComparison.Ordinal)));

    private bool WaitForUrlContains(string fragment) => new WebDriverWait(_driver, TimeSpan.FromSeconds(10))
        .Until(driver => driver.Url.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private void WaitForElement(By selector) => new WebDriverWait(_driver, TimeSpan.FromSeconds(10))
        .Until(driver => driver.FindElements(selector).Any(element => element.Displayed));

    private ApiResponse RequestApi(string method, string path, string body = "", string? fileName = null)
    {
        const string script = """
            const done = arguments[arguments.length - 1];
            const method = arguments[0];
            const path = arguments[1];
            let body = arguments[2];
            const fileName = arguments[3];
            const token = localStorage.getItem('token');
            const headers = {};
            if (fileName) {
              const form = new FormData();
              form.append('file', new Blob([body], { type: 'application/pdf' }), fileName);
              body = form;
            } else if (body) {
              headers['Content-Type'] = 'application/json';
            }
            if (token) headers.Authorization = `Bearer ${token}`;
            fetch(path, {
              method,
              headers,
              ...(body && method !== 'GET' ? { body } : {})
            }).then(async response => done({ status: response.status, body: await response.text() }))
              .catch(error => done({ status: 0, body: String(error) }));
            """;
        var result = ((IJavaScriptExecutor)_driver).ExecuteAsyncScript(script, method, path, body, fileName)
            as Dictionary<string, object>
            ?? throw new InvalidOperationException("The browser did not return an API response.");
        return new ApiResponse(Convert.ToInt32(result["status"]), result["body"]?.ToString() ?? string.Empty);
    }

    private sealed record PatientScenario(
        TestUserAccount GeneralPractitioner,
        TestUserAccount PatientUser,
        TestUserAccount TestAdministrator,
        CreatedTestPatient Patient,
        int PracticeId,
        string DisplayName);

    private sealed record ApiResponse(int StatusCode, string Body);
}
