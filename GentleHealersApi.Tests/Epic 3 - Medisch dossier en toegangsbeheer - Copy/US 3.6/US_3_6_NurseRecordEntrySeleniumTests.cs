using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GentleHealersApi.Tests.TestData;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
[TestCategory("US3.6")]
public sealed class US_3_6_NurseRecordEntrySeleniumTests : Epic3TestBase
{
    private const int MaximumFileSize = 10 * 1024 * 1024;
    private const string SuccessMessage = "De gegevens zijn aan het dossier toegevoegd.";
    private DirectoryInfo? files;

    private string Record => $"/patienten/{PatientId}/dossier";
    private string Api => $"/api/patient/{PatientId}";

    [TestCleanup]
    public void DeleteTemporaryFiles() => files?.Delete(recursive: true);

    [TestMethod(DisplayName = "TC-3.6.1-01 Verpleegkundige voegt verslag toe zonder dossierinzage")]
    [TestCategory("AC-3.6.1")]
    [TestCategory("AC-3.6.3")]
    public async Task NurseAddsRecordAndCannotReadExistingHistory()
    {
        const string existingTitle = "Vertrouwelijk bestaand verslag";
        const string existingContent = "Historische inhoud die de verpleegkundige niet mag zien.";
        const string newTitle = "Verpleegkundige observatie";
        const string newContent = "Patiënt geeft aan zich beter te voelen.";
        SeedNote(Patient, Gp, existingTitle, existingContent);

        await NurseSearchPatientAndOpenAddForm();
        Assert.IsFalse(Browser.FindElement(By.TagName("body")).Text.Contains(existingTitle));
        Assert.IsFalse(Browser.FindElement(By.TagName("body")).Text.Contains(existingContent));

        ((IJavaScriptExecutor)Browser).ExecuteScript("""
            const select = arguments[0];
            select.value = 'TreatmentReport';
            select.dispatchEvent(new Event('change', { bubbles: true }));
            """, Find("#record-type"));
        Find("#record-title").SendKeys(newTitle);
        Find("#record-content").SendKeys(newContent);
        var start = Now(Patient);
        Find("form button[type='submit']").Click();
        WaitForSavedConfirmation();
        var end = Now(Patient);

        using var patient = await Client(Patient);
        var items = await patient.GetFromJsonAsync<RecordItem[]>($"{Api}/record-items");
        Assert.IsNotNull(items);
        var created = items.Single(item => item.Title == newTitle);
        Assert.AreEqual("TreatmentReport", created.Type);
        Assert.AreEqual(newContent, created.Content);
        Assert.AreEqual(FullName(Nurse), created.AuthorName);
        Assert.AreEqual("Nurse", created.AuthorRole);
        Assert.IsTrue(created.CreatedAt >= start.AddSeconds(-1) && created.CreatedAt <= end.AddSeconds(1),
            $"De registratietijd {created.CreatedAt:O} valt buiten de opslagactie ({start:O}–{end:O}).");
        Assert.IsTrue(items.Any(item => item.Title == existingTitle), "Het bestaande dossieritem moet behouden blijven.");
    }

    [TestMethod(DisplayName = "TC-3.6.2-01 Verpleegkundige uploadt geldig document")]
    [TestCategory("AC-3.6.1")]
    [TestCategory("AC-3.6.2")]
    public async Task NurseUploadsAllowedDocument()
    {
        const string title = "Verpleegkundige PDF-verslag";
        const string fileName = "verpleegkundige-verslag.pdf";
        byte[] expected = Pdf(4096);

        await NurseSearchPatientAndOpenAddForm();
        Find("#record-title").SendKeys(title);
        var path = WriteTemporaryFile(fileName, expected);
        Find("#record-file").SendKeys(path);
        StringAssert.Contains(Find("main").Text, fileName);

        var start = Now(Patient);
        Find("form button[type='submit']").Click();
        WaitForSavedConfirmation();
        var end = Now(Patient);

        using var patient = await Client(Patient);
        var items = await patient.GetFromJsonAsync<RecordItem[]>($"{Api}/record-items");
        Assert.IsNotNull(items);
        var created = items.Single(item => item.Title == title);
        Assert.AreEqual("Document", created.Type);
        Assert.AreEqual(fileName, created.FileName);
        Assert.AreEqual(FullName(Nurse), created.AuthorName);
        Assert.AreEqual("Nurse", created.AuthorRole);
        Assert.IsTrue(created.CreatedAt >= start.AddSeconds(-1) && created.CreatedAt <= end.AddSeconds(1));

        var bytes = await patient.GetByteArrayAsync($"{Api}/documents/{created.RecordItemId}/content");
        CollectionAssert.AreEqual(expected, bytes, "De geüploade bestandsinhoud moet ongewijzigd zijn opgeslagen.");
    }

    [TestMethod(DisplayName = "TC-3.6.2-02 Niet-toegestaan bestandstype weigeren")]
    [TestCategory("AC-3.6.2")]
    public async Task NurseCannotUploadDisallowedFileType()
    {
        await NurseSearchPatientAndOpenAddForm();
        Find("#record-title").SendKeys("Ongeldig verpleegkundig bestand");
        var bytes = System.Text.Encoding.UTF8.GetBytes("geen toegestaan document");
        Find("#record-file").SendKeys(WriteTemporaryFile("niet-toegestaan.txt", bytes));
        StringAssert.Contains(Find("#record-form-error").Text, "niet toegestaan");

        using var nurse = await Client(Nurse);
        using var response = await Upload(nurse, "niet-toegestaan.txt", bytes, "Ongeldig verpleegkundig bestand");
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), "niet toegestaan");

        using var patient = await Client(Patient);
        var items = await patient.GetFromJsonAsync<RecordItem[]>($"{Api}/record-items");
        Assert.IsNotNull(items);
        Assert.IsFalse(items.Any(item => item.Title == "Ongeldig verpleegkundig bestand"));
    }

    [TestMethod(DisplayName = "TC-3.6.2-03 Bestand groter dan 10 MB weigeren")]
    [TestCategory("AC-3.6.2")]
    public async Task NurseCannotUploadOversizedFile()
    {
        await NurseSearchPatientAndOpenAddForm();
        Find("#record-title").SendKeys("Te groot verpleegkundig bestand");
        byte[] oversized = Pdf(MaximumFileSize + 1);
        Find("#record-file").SendKeys(WriteTemporaryFile("te-groot.pdf", oversized));
        StringAssert.Contains(Find("#record-form-error").Text, "10 MB");

        using var nurse = await Client(Nurse);
        using var response = await Upload(nurse, "te-groot.pdf", oversized, "Te groot verpleegkundig bestand");
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), "10 MB");

        using var patient = await Client(Patient);
        var items = await patient.GetFromJsonAsync<RecordItem[]>($"{Api}/record-items");
        Assert.IsNotNull(items);
        Assert.IsFalse(items.Any(item => item.Title == "Te groot verpleegkundig bestand"));
    }

    [TestMethod(DisplayName = "TC-3.6.3-01 Verpleegkundige krijgt geen toegang tot dossierhistorie")]
    [TestCategory("AC-3.6.3")]
    public async Task NurseCannotOpenRecordHistoryOrReadEndpoints()
    {
        const string secretTitle = "Alleen voor bevoegde behandelaren";
        const string secretContent = "Geheime historische dossierinhoud.";
        SeedNote(Patient, Gp, secretTitle, secretContent);
        LoginAs(Nurse);

        Open(Record);
        Wait.Until(driver => new Uri(driver.Url).AbsolutePath.Equals("/access-denied", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(Browser.FindElement(By.TagName("body")).Text.Contains(secretTitle));
        Assert.IsFalse(Browser.FindElement(By.TagName("body")).Text.Contains(secretContent));

        using var nurse = await Client(Nurse);
        var deniedPaths = new[]
        {
            $"{Api}/record-items",
            $"{Api}/record-items/treatment-history",
            $"{Api}/documents",
            $"{Api}/documents/999/content",
            $"{Api}/medications",
            $"{Api}/allergies",
        };

        foreach (var path in deniedPaths)
        {
            using var response = await nurse.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode,
                $"De verpleegkundige mag historische dossierdata niet lezen via {path}.");
        }
    }

    [TestMethod(DisplayName = "TC-3.6.4-01 Patiënt zoeken toont alleen naam en e-mailadres")]
    [TestCategory("AC-3.6.4")]
    public async Task NurseSearchReturnsOnlyMinimalPatientIdentity()
    {
        LoginAs(Nurse);
        using var nurse = await Client(Nurse);
        using var response = await nurse.GetAsync(
            $"/api/patient/nurse-search?query={Uri.EscapeDataString(Email(Patient))}&page=1&pageSize=20");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var match = document.RootElement.GetProperty("patients").EnumerateArray()
            .Single(patient => patient.GetProperty("patientId").GetInt32() == PatientId);
        CollectionAssert.AreEquivalent(
            new[] { "patientId", "firstName", "lastName", "email" },
            match.EnumerateObject().Select(property => property.Name).ToArray());

        Open("/patient/zoeken");
        var search = Find("input[aria-label='Zoek patiënt']");
        search.SendKeys(Email(Patient));
        Find("form button[type='submit']").Click();
        var row = Wait.Until(driver => driver.FindElements(By.CssSelector("ul > li"))
            .FirstOrDefault(element => element.Text.Contains(Email(Patient), StringComparison.OrdinalIgnoreCase)));
        StringAssert.Contains(row.Text, FullName(Patient));
        Assert.IsFalse(row.Text.Contains("BSN", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(row.Text.Contains("Geboortedatum", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(row.Text.Contains(Bsn(Patient)), "Het BSN mag niet in verpleegkundige zoekresultaten verschijnen.");
        Assert.AreEqual(1, row.FindElements(By.TagName("a")).Count,
            "De verpleegkundige krijgt alleen de actie om gegevens toe te voegen.");
        Assert.IsTrue(row.FindElement(By.TagName("a")).GetDomAttribute("href")!.EndsWith("/dossier/toevoegen"));
    }

    private async Task NurseSearchPatientAndOpenAddForm()
    {
        LoginAs(Nurse);
        Open("/patient/zoeken");
        Find("input[aria-label='Zoek patiënt']").SendKeys(Email(Patient));
        Find("form button[type='submit']").Click();
        var row = Wait.Until(driver => driver.FindElements(By.CssSelector("ul > li"))
            .FirstOrDefault(element => element.Text.Contains(Email(Patient), StringComparison.OrdinalIgnoreCase)));
        row.FindElement(By.CssSelector("a[href$='/dossier/toevoegen']")).Click();
        Wait.Until(driver => driver.FindElement(By.CssSelector("section[aria-labelledby='selected-patient-heading']"))
            .Text.Contains(Email(Patient), StringComparison.OrdinalIgnoreCase));
    }

    private void WaitForSavedConfirmation()
    {
        Wait.Until(driver => driver.FindElements(By.CssSelector("[role='status']"))
            .Any(element => element.Displayed && element.Text.Contains(SuccessMessage, StringComparison.Ordinal)));
        Wait.Until(driver => new Uri(driver.Url).AbsolutePath.Equals("/patient/zoeken", StringComparison.OrdinalIgnoreCase));
    }

    private DateTime Now(int asUser) => Scalar<DateTime>(asUser, "SELECT dbo.GetLocalTime()");

    private string WriteTemporaryFile(string name, byte[] content)
    {
        files ??= Directory.CreateTempSubdirectory("us3-6-");
        var path = Path.Combine(files.FullName, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private async Task<HttpResponseMessage> Upload(HttpClient client, string fileName, byte[] bytes, string title)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Document"), "type");
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent(string.Empty), "content");
        form.Add(new ByteArrayContent(bytes), "file", fileName);
        return await client.PostAsync($"{Api}/record-items/with-document", form);
    }

    private IWebElement Find(string css) => Wait.Until(driver => driver.FindElement(By.CssSelector(css)));

    private sealed record RecordItem(
        int RecordItemId,
        int PatientId,
        string Type,
        string Title,
        string? Content,
        string AuthorName,
        string AuthorRole,
        DateTime CreatedAt,
        string? FileName);
}
