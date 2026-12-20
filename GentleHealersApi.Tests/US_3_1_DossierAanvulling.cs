using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GentleHealersApi.Tests.PageObjects;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Infrastructure;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests.US_3_1;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
public sealed class US_3_1_DossierAanvulling : StorySeleniumTestBase
{
    private static string Sql => Environment.GetEnvironmentVariable("GH_STORY_SQL")!;
    private static readonly By Medication = By.CssSelector("section[aria-labelledby='medication-heading']");
    private static readonly By Allergy = By.CssSelector("section[aria-labelledby='allergy-heading']");
    private static readonly By Documents = By.CssSelector("section[aria-labelledby='documents-heading']");

    // TC 3.1.1-01: Bekijken moet het eigen bestand daadwerkelijk openen, ook als er een ander dossier bestaat.
    [TestMethod]
    [TestCategory("AC-3.1.1")]
    [TestCategory("TC-3.1.1-01")]
    public void TC_3_1_1_01_PatientOpentDeJuisteBestandsinhoud()
    {
        var own = CreateRecord();
        var other = CreateRecord();
        OpenPatientMenu(own);

        Assert.IsFalse(Browser.FindElement(Documents).Text.Contains(other.Title));
        OpenAndCheckFile(own);
        WaitForRecord(own);
        Assert.IsFalse(Browser.FindElement(Medication).Text.Contains(other.Medication));
        Assert.IsFalse(Browser.FindElement(Allergy).Text.Contains(other.Allergy));
    }

    // TC 3.1.2-01: Bij een wijziging door de huisarts vervangt het portaal na verversen de oude waarde.
    [TestMethod]
    [TestCategory("AC-3.1.2")]
    [TestCategory("TC-3.1.2-01")]
    public async Task TC_3_1_2_01_HuisartsWijzigtBestaandeMedicatieTerwijlPatientDossierOpenHeeft()
    {
        var record = CreateRecord();
        Login(record.Practitioner.Email, record.Practitioner.Password);
        using var practitioner = PatientApi(record);
        OpenPatientMenu(record);
        Wait.Until(d => d.FindElement(Medication).Text.Contains(record.Medication));

        var updated = $"Nieuwe naam {record.Key}";
        using var response = await practitioner.PutAsJsonAsync($"medications/{record.MedicationId}",
            new { medicationName = updated, dosage = "2 mg", frequency = "Dagelijks", isActive = true });
        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);

        Browser.Navigate().Refresh();
        Wait.Until(d => d.FindElement(Medication).Text.Contains(updated));
        Assert.IsFalse(Browser.FindElement(Medication).Text.Contains(record.Medication));
    }

    // TC 3.1.3-01: Ook de afzonderlijke dossier-API's mogen geen gegevens van patiënt B teruggeven.
    [TestMethod]
    [TestCategory("AC-3.1.3")]
    [TestCategory("TC-3.1.3-01")]
    public async Task TC_3_1_3_01_PatientZietGeenGegevensVanEenAnder()
    {
        var patientA = CreateRecord();
        var patientB = CreateRecord();
        await CheckRestrictedRecord(patientA.Account, patientB);
    }

    // TC 3.1.4-01: Zonder sessie blijven ook medicatie, allergieën en de bestandsinhoud afgeschermd.
    [TestMethod]
    [TestCategory("AC-3.1.4")]
    [TestCategory("TC-3.1.4-01")]
    public async Task TC_3_1_4_01_ZonderSessieGeenInzageInEenGevuldDossier()
    {
        var record = CreateRecord();
        Open("/patient/medisch-dossier");
        Wait.Until(d => new Uri(d.Url).AbsolutePath == "/login");
        Assert.IsFalse(Browser.PageSource.Contains(record.Key));
        using var api = PatientApi(record, anonymous: true);
        foreach (var path in RecordPaths(record))
        {
            using var response = await api.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode, path);
            Assert.IsFalse((await response.Content.ReadAsStringAsync()).Contains(record.Key), path);
        }
    }

    // TC 3.1.4-02: Een specialist zonder toestemming krijgt geen medicatie, allergieën of documenten.
    [TestMethod]
    [TestCategory("AC-3.1.4")]
    [TestCategory("TC-3.1.4-02")]
    public async Task TC_3_1_4_02_SpecialistZonderToestemmingOntvangtGeenDossiergegevens()
    {
        var record = CreateRecord();
        var specialist = new TestUserFactory(Sql).CreateUser(RoleType.Specialist, "us31_specialist");
        using var connection = OpenConnection();
        using var seed = new SqlCommand("INSERT dbo.Specialist(UserId) VALUES (@Id)", connection);
        seed.Parameters.Add("@Id", SqlDbType.Int).Value = specialist.UserId;
        seed.ExecuteNonQuery();
        await CheckRestrictedRecord(specialist, record);
    }

    // TC 3.1.4-03: De API schermt het hele dossier af voor een huisarts van een andere praktijk.
    [TestMethod]
    [TestCategory("AC-3.1.4")]
    [TestCategory("TC-3.1.4-03")]
    public async Task TC_3_1_4_03_AndereHuisartsOntvangtGeenDossiergegevens()
    {
        var record = CreateRecord();
        var other = CreatePractitioner();
        await CheckRestrictedRecord(other.Account, record);
    }

    // TC 3.1.4-04: De eigen huisarts bereikt het document via de patiëntzoeker en kan het alleen bekijken.
    [TestMethod]
    [TestCategory("AC-3.1.4")]
    [TestCategory("TC-3.1.4-04")]
    public void TC_3_1_4_04_HuisartsOpentBestandViaPatientZoeken()
    {
        var record = CreateRecord();
        Login(record.Practitioner.Email, record.Practitioner.Password);
        var search = new PatientSearchPage(Browser);
        search.NavigateTo(new Uri(Browser.Url).GetLeftPart(UriPartial.Authority));
        search.SearchFor(record.Patient.Bsn);
        search.WaitForPatientByBsn(record.Patient.Bsn);
        Click(By.CssSelector($"li a[href='/patienten/{record.Patient.PatientId}/dossier']"));

        OpenAndCheckFile(record);
    }

    // TC 3.1.5-01: Ook bestaande gegevens blijven na geweigerde wijziging en verwijdering ongewijzigd.
    [TestMethod]
    [TestCategory("AC-3.1.5")]
    [TestCategory("TC-3.1.5-01")]
    public async Task TC_3_1_5_01_PatientKanBestaandeDossiergegevensNietAanpassen()
    {
        var record = CreateRecord();
        OpenPatientMenu(record);
        var before = ReadOnlySections(record);
        using var api = PatientApi(record);
        await CheckWritesDenied(api, $"medications/{record.MedicationId}",
            new { medicationName = "Gewijzigd", dosage = "2 mg", frequency = "Dagelijks", isActive = true });
        await CheckWritesDenied(api, $"allergies/{record.AllergyId}",
            new { substance = "Gewijzigd", severity = "Ernstig", isActive = true });

        Browser.Navigate().Refresh();
        CollectionAssert.AreEqual(before, ReadOnlySections(record));
    }

    private void OpenPatientMenu(Record record)
    {
        Login(record.Account.Email, record.Account.Password);
        Click(By.CssSelector(".menu-trigger"));
        Click(By.LinkText("Medisch dossier"));
        Wait.Until(d => d.FindElement(Documents).Text.Contains(record.Title));
    }

    private void Click(By selector) =>
        Wait.Until(d => d.FindElements(selector).FirstOrDefault(e => e.Displayed && e.Enabled))!.Click();

    private void OpenAndCheckFile(Record record)
    {
        Wait.Until(d => d.FindElement(Documents).Text.Contains(record.Title));
        var patient = Browser.FindElements(By.CssSelector("section[aria-labelledby='record-patient-heading'] p"));
        CollectionAssert.Contains(patient.Select(p => p.Text).ToArray(), $"{record.Account.FirstName} {record.Account.LastName}");

        // De huisarts mag nieuwe documenten toevoegen, maar dit bestaande document alleen bekijken.
        var row = Browser.FindElement(Documents).FindElements(By.TagName("li"))
            .Single(item => item.FindElement(By.TagName("p")).Text == record.Title);
        var actions = By.CssSelector("button, a, input, select, textarea, [role='button'], [contenteditable='true']");
        var view = row.FindElements(actions).Single(e => e.Displayed);
        Assert.AreEqual("Bekijken", view.Text);
        Assert.AreEqual($"/patienten/{record.Patient.PatientId}/dossier/documenten/{record.DocumentId}", view.GetDomAttribute("href"));
        view.Click();

        var detail = Wait.Until(d => d.FindElement(By.CssSelector("main article")));
        Assert.AreEqual(record.Title, detail.FindElement(By.TagName("h1")).Text);
        var attachment = detail.FindElements(actions).Single(e => e.Displayed);
        StringAssert.Contains(attachment.Text, "test.txt");
        Assert.AreEqual("_blank", attachment.GetDomAttribute("target"));
        var original = Browser.CurrentWindowHandle;
        attachment.Click();
        var tab = Wait.Until(d => d.WindowHandles.SingleOrDefault(handle => handle != original));
        Browser.SwitchTo().Window(tab!);
        Wait.Message = "Het geopende bestand toont niet de inhoud van het bijbehorende testdocument.";
        Wait.Until(d => d.FindElement(By.TagName("body")).Text == record.FileText);
        Browser.Close();
        Browser.SwitchTo().Window(original);
        Click(By.XPath("//main//button[normalize-space(.)='Terug naar dossier']"));
    }

    private void WaitForRecord(Record record)
    {
        Wait.Message = "De opgeslagen medicatie, allergie en het document moeten zichtbaar zijn.";
        Wait.Until(d =>
        {
            var allergy = d.FindElement(Allergy);
            Assert.IsFalse(allergy.FindElements(By.CssSelector("[role='alert']")).Any(e => e.Displayed),
                "Het dossier meldt een fout bij het ophalen van allergieën.");
            return d.FindElement(Medication).Text.Contains(record.Medication)
                && allergy.Text.Contains(record.Allergy) && d.FindElement(Documents).Text.Contains(record.Title);
        });
    }

    private string[] ReadOnlySections(Record record)
    {
        WaitForRecord(record);
        var sections = new[] { Medication, Allergy, Documents }.Select(Browser.FindElement).ToArray();
        // Een link om een tabel over te slaan is geen bewerkoptie.
        var actions = sections.SelectMany(s => s.FindElements(By.CssSelector(
                "button, a:not([href^='#']), input, select, textarea, [role='button'], [contenteditable='true']")))
            .Where(e => e.Displayed).Select(e => e.Text).ToArray();
        CollectionAssert.AreEqual(new[] { "Bekijken" }, actions);
        return sections.Select(s => s.Text).ToArray();
    }

    private static async Task CheckWritesDenied(HttpClient api, string path, object change)
    {
        using var update = await api.PutAsJsonAsync(path, change);
        using var delete = await api.DeleteAsync(path);
        Assert.AreEqual(HttpStatusCode.Forbidden, update.StatusCode, $"PUT {path}");
        // De versie zonder verwijderroute geeft 405. Een bestaande route moet de patiënt weigeren.
        Assert.IsTrue(delete.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.MethodNotAllowed,
            $"DELETE {path} gaf HTTP {(int)delete.StatusCode}.");
    }

    private async Task CheckRestrictedRecord(TestUserAccount reader, Record record)
    {
        // Een fout pad of leeg dossier mag niet als een geslaagde toegangscontrole tellen.
        Assert.AreNotEqual(record.Account.UserId, reader.UserId);
        Login(record.Account.Email, record.Account.Password);
        using var owner = PatientApi(record);
        foreach (var path in RecordPaths(record))
        {
            using var response = await owner.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, $"Eigen dossier, {path}");
            Assert.IsTrue((await response.Content.ReadAsStringAsync()).Contains(record.Key),
                $"Het eigen testdossier mist de verwachte gegevens bij {path}.");
        }

        Login(reader.Email, reader.Password);
        using var api = PatientApi(record);
        Assert.AreNotEqual(owner.DefaultRequestHeaders.Authorization, api.DefaultRequestHeaders.Authorization,
            "De dossiercontrole moet met een andere sessie gebeuren.");
        var errors = new List<string>();
        foreach (var path in RecordPaths(record))
        {
            using var response = await api.GetAsync(path);
            var body = await response.Content.ReadAsStringAsync();
            if (body.Contains(record.Key))
                errors.Add($"{path} toont afgeschermde testgegevens.");
            else if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                continue;
            else if (response.StatusCode != HttpStatusCode.OK || path.EndsWith("/content", StringComparison.Ordinal)
                     || JsonSerializer.Deserialize<JsonElement[]>(body) is not { Length: 0 })
                errors.Add($"{path} geeft geen weigering of lege lijst (HTTP {(int)response.StatusCode}).");
        }
        Assert.AreEqual(0, errors.Count, string.Join(" ", errors));
    }

    private static string[] RecordPaths(Record record) =>
        ["medications", "allergies", "documents", $"documents/{record.DocumentId}/content"];

    private HttpClient PatientApi(Record record, bool anonymous = false)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(new Uri(Environment.GetEnvironmentVariable("GH_STORY_SITE_URL")!),
                $"/api/patient/{record.Patient.PatientId}/")
        };
        if (!anonymous)
        {
            var token = ((IJavaScriptExecutor)Browser).ExecuteScript("return localStorage.getItem('token')") as string;
            Assert.IsFalse(string.IsNullOrWhiteSpace(token));
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        }
        return client;
    }

    private (TestUserAccount Account, int PracticeId) CreatePractitioner()
    {
        var practice = new TestPracticeFactory(Sql).CreatePractice();
        var user = new TestUserFactory(Sql).CreateGeneralPractitioner();
        using var connection = OpenConnection();
        using var command = new SqlCommand(
            "INSERT dbo.GeneralPractitioner(UserId, PracticeId) VALUES (@UserId, @PracticeId)", connection);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = user.UserId;
        command.Parameters.Add("@PracticeId", SqlDbType.Int).Value = practice.PracticeId;
        command.ExecuteNonQuery();
        return (user, practice.PracticeId);
    }

    private Record CreateRecord()
    {
        new RoleSeeder(Sql).EnsureAllRolesExist();
        var doctor = CreatePractitioner();
        var users = new TestUserFactory(Sql);
        var account = users.CreateUser(RoleType.Patient, "us31_patient");
        var author = users.CreateUser(RoleType.Nurse, "us31_author");
        var patient = new TestPatientFactory(Sql).CreateAsync(account.UserId, doctor.PracticeId, doctor.Account.UserId)
            .GetAwaiter().GetResult();
        var key = RandomSuffix();
        var file = Encoding.UTF8.GetBytes($"Testinhoud {key}");
        using var connection = OpenConnection();
        using var command = new SqlCommand("""
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@Doctor;
            INSERT dbo.PatientMedication(PatientId, MedicationName, Dosage, Frequency, CreatedByUserId)
            VALUES (@Patient, N'Medicatie-' + @Key, N'1 mg', N'Dagelijks', @Doctor);
            DECLARE @MedicationId int = SCOPE_IDENTITY();
            INSERT dbo.PatientAllergy(PatientId, Substance, Severity, CreatedByUserId)
            VALUES (@Patient, N'Allergie-' + @Key, N'Mild', @Doctor);
            DECLARE @AllergyId int = SCOPE_IDENTITY();
            EXEC sys.sp_set_session_context @key=N'UserId', @value=@Author;
            INSERT dbo.RecordItem(PatientId, Type, Title, FileName, FileType, FileSizeBytes, FileContent, CreatedByUserId)
            VALUES (@Patient, N'Document', N'Verslag-' + @Key, N'test.txt', N'text/plain', DATALENGTH(@File), @File, @Author);
            SELECT @MedicationId, @AllergyId, CONVERT(int, SCOPE_IDENTITY());
            """, connection);
        command.Parameters.Add("@Doctor", SqlDbType.Int).Value = doctor.Account.UserId;
        command.Parameters.Add("@Author", SqlDbType.Int).Value = author.UserId;
        command.Parameters.Add("@Patient", SqlDbType.Int).Value = patient.PatientId;
        command.Parameters.Add("@Key", SqlDbType.NVarChar, 8).Value = key;
        command.Parameters.Add("@File", SqlDbType.VarBinary, -1).Value = file;
        using var row = command.ExecuteReader();
        Assert.IsTrue(row.Read());
        return new Record(account, patient, doctor.Account, key, row.GetInt32(0), row.GetInt32(1), row.GetInt32(2));
    }

    private sealed record Record(TestUserAccount Account, CreatedTestPatient Patient, TestUserAccount Practitioner,
        string Key, int MedicationId, int AllergyId, int DocumentId)
    {
        public string Title => $"Verslag-{Key}";
        public string FileText => $"Testinhoud {Key}";
        public string Medication => $"Medicatie-{Key}";
        public string Allergy => $"Allergie-{Key}";
    }
}
