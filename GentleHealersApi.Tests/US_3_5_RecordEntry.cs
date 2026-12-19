using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
[TestCategory("US3.5")]
public sealed class US_3_5_RecordEntry : Epic3TestBase
{
    // De twee uploadroutes en het formulier hanteren voor deze versie 10 MiB.
    private const int Limit = 10 * 1024 * 1024;
    private const string Confirmation = "De gegevens zijn aan het dossier toegevoegd.";
    private const string Documents = "section[aria-labelledby='documents-heading']";
    private static readonly string[] Formats =
        ["pdf", "jpg", "jpeg", "png", "gif", "bmp", "webp", "doc", "docx", "xls", "xlsx", "ppt", "pptx"];

    private string Record => $"/patienten/{PatientId}/dossier";
    private string Api => $"/api/patient/{PatientId}";
    private DirectoryInfo? files;

    [TestCleanup]
    public void DeleteUploads()
    {
        files?.Delete(recursive: true);
    }

    // De specialist bewaart een verslag via Document toevoegen. Controleer herkomst, inhoud en tijd.
    [TestCategory("TC-3.5.1-01")]
    [TestMethod(DisplayName = "TC-3.5.1-01 Behandelverslag met auteur, rol en tijd bewaren")]
    public async Task TreatmentReport()
    {
        StartSpecialist();
        const string title = "Controle A";
        const string content = "De controle is afgerond.";
        Find($"{Documents} a[href='{Record}/toevoegen']").Click();
        Wait.Until(d => d.FindElement(By.CssSelector("[aria-labelledby=selected-patient-heading]")).Text.Contains(Email(Patient)));
        Find("#record-title").SendKeys(title);
        Find("#record-content").SendKeys(content);
        var start = Now();
        SubmitAndConfirm();
        var end = Now();
        var link = DocumentRow(title).FindElement(By.TagName("a"));
        var path = link.GetDomAttribute("href");
        link.Click();
        var detail = Find("article");
        Assert.AreEqual(title, detail.FindElement(By.TagName("h1")).Text);
        Assert.AreEqual(content, detail.FindElement(By.CssSelector("[aria-labelledby=note-heading] p")).Text);
        StringAssert.Contains(detail.Text, FullName(Specialist) + " (Specialist)");
        using var api = await Client(Specialist);
        var items = await Items(api);
        // Dit formulier bewaart de tekst als Document. De diagnose en uitslag in -02 hebben eigen typen.
        CheckEntry(items, "Document", title, content, start, end);
        var entry = items.Single(item => item.Title == title);
        Assert.AreEqual($"{Record}/documenten/{entry.RecordItemId}", path);
        StringAssert.Contains(detail.Text, entry.CreatedAt.ToString("d-M-yyyy"));
        Open(Record);
        Assert.AreEqual(path, DocumentRow(title).FindElement(By.TagName("a")).GetDomAttribute("href"));
    }

    // Bewaar twee afzonderlijke typen via de API en controleer ook wat de specialist op de pagina terugziet.
    [TestCategory("TC-3.5.1-02")]
    [TestMethod(DisplayName = "TC-3.5.1-02 Diagnose en uitslag onder het juiste type tonen")]
    public async Task DiagnosisAndResult()
    {
        StartSpecialist();
        using var api = await Client(Specialist);
        var start = Now();
        using var diagnosis = await api.PostAsJsonAsync($"{Api}/record-items",
            new { type = "Diagnosis", title = "Diagnose A", content = "Testdiagnose A" });
        var middle = Now();
        using var result = await api.PostAsJsonAsync($"{Api}/record-items",
            new { type = "TestResult", title = "Onderzoek A", content = "Resultaat A" });
        var end = Now();
        Assert.AreEqual(HttpStatusCode.Created, diagnosis.StatusCode, "Diagnose opslaan");
        Assert.AreEqual(HttpStatusCode.Created, result.StatusCode, "Uitslag opslaan");
        var items = await Items(api);
        CheckEntry(items, "Diagnosis", "Diagnose A", "Testdiagnose A", start, middle);
        CheckEntry(items, "TestResult", "Onderzoek A", "Resultaat A", middle, end);
        Open(Record);
        WaitForDocuments();
        string page = Find("main").Text;
        Assert.IsTrue(page.Contains("Diagnose A") && page.Contains("Onderzoek A"),
            "De specialist ziet de opgeslagen diagnose en uitslag niet allebei in het dossier.");
    }

    // Controleer wat de huisarts ziet en aan welke gebruiker en welk tijdstip de medicatie gekoppeld is.
    [TestCategory("TC-3.5.1-03")]
    [TestMethod(DisplayName = "TC-3.5.1-03 Medicatie met de juiste huisarts en tijd registreren")]
    public void Medication()
    {
        LoginAs(Gp);
        Open($"{Record}/medicatie/nieuw");
        Find("#medication-name").SendKeys("Testmiddel A");
        Find("#medication-dosage").SendKeys("1 testeenheid");
        Find("#medication-frequency").SendKeys("eenmaal per dag");
        var start = Now();
        Submit();
        var row = Find("section[aria-labelledby='medication-heading'] tbody tr").Text;
        var end = Now();
        StringAssert.Contains(row, "Testmiddel A");
        StringAssert.Contains(row, "1 testeenheid");
        StringAssert.Contains(row, "eenmaal per dag");
        var matches = Scalar<int>(Gp, """
            SELECT COUNT(*) FROM dbo.PatientMedication m
            JOIN dbo.AppUser u ON m.CreatedByUserId = u.UserId
            JOIN dbo.Role r ON r.RoleId = u.RoleId
            WHERE m.PatientId = @patient AND m.MedicationName = N'Testmiddel A'
              AND u.UserId = @gp AND r.Name = 'GeneralPractitioner'
              AND m.PrescribedAt BETWEEN @start AND @end
            """, ("@patient", PatientId), ("@gp", Gp), ("@start", start), ("@end", end));
        Assert.AreEqual(1, matches, "Onjuiste voorschrijver, rol of registratietijd.");
    }

    // Upload elk formaat via het formulier en vergelijk de gedownloade bytes met het origineel.
    [TestCategory("TC-3.5.2-01")]
    [TestMethod(DisplayName = "TC-3.5.2-01 Alle dertien toegestane bestandstypen teruglezen")]
    public async Task AllowedFiles()
    {
        StartSpecialist();
        using var api = await Client(Specialist);
        foreach (var ext in Formats)
        {
            string name = $"Bijlage A.{ext}";
            var bytes = Sample(ext);
            Assert.IsTrue(bytes.Length is > 0 and < 1024 * 1024, name);
            Fill(name, file: bytes);
            SubmitAndConfirm();
            Open(Record);
            DocumentRow(name).FindElement(By.TagName("a")).Click();
            StringAssert.Contains(Find("article a[href^='blob:']").Text, name);
            var document = await SingleFile(api, name);
            var download = await api.GetByteArrayAsync($"{Api}/documents/{document.RecordItemId}/content");
            CollectionAssert.AreEqual(bytes, download, $"Inhoud wijkt af voor {name}");
        }
    }

    // Vergelijk de bestandstypen naast de foutmelding en controleer ook de servervalidatie.
    [TestCategory("TC-3.5.3-01")]
    [TestMethod(DisplayName = "TC-3.5.3-01 Tekstbestand weigeren en toegestane typen tonen")]
    public async Task DisallowedFile()
    {
        StartSpecialist();
        using var api = await Client(Specialist);
        var before = await Snapshot(api);
        var text = Encoding.ASCII.GetBytes(new string('A', 2048));
        Fill("Notitie A.txt", file: text);
        StringAssert.Contains(Find("#record-form-error").Text, "niet toegestaan");
        string help = Find("main form").Text;
        using var reply = await Upload(api, "Notitie A.txt", text);
        Assert.AreEqual(HttpStatusCode.BadRequest, reply.StatusCode);
        string error = await reply.Content.ReadAsStringAsync();
        foreach (var ext in Formats)
        {
            StringAssert.Matches(help, new Regex($@"\b{ext}\b", RegexOptions.IgnoreCase));
            StringAssert.Matches(error, new Regex($@"\b{ext}\b", RegexOptions.IgnoreCase));
        }
        AssertUnchanged(before, await Snapshot(api), "Notitie A.txt");
    }

    // De grens zelf mag worden opgeslagen en komt na verversen één keer terug.
    [TestCategory("TC-3.5.4-01")]
    [TestMethod(DisplayName = "TC-3.5.4-01 Pdf van exact 10 MB accepteren")]
    public async Task ExactLimit()
    {
        StartSpecialist();
        using var api = await Client(Specialist);
        Fill("Grens.pdf", file: Pdf(Limit));
        SubmitAndConfirm();
        Assert.IsFalse(Find("body").Text.Contains("te groot"));
        Open(Record);
        DocumentRow("Grens.pdf");
        await SingleFile(api, "Grens.pdf");
    }

    // De eerste byte boven de grens moet in het formulier en aan de serverkant geweigerd worden.
    [TestCategory("TC-3.5.4-02")]
    [TestMethod(DisplayName = "TC-3.5.4-02 Pdf van 10 MB plus één byte weigeren")]
    public async Task OverLimit()
    {
        StartSpecialist();
        using var api = await Client(Specialist);
        var before = await Snapshot(api);
        var file = Pdf(Limit + 1);
        Fill("Te groot.pdf", file: file);
        StringAssert.Contains(Find("#record-form-error").Text, "10 MB");
        Assert.IsFalse(Find("body").Text.Contains(Confirmation));
        using var reply = await Upload(api, "Te groot.pdf", file);
        Assert.AreEqual(HttpStatusCode.BadRequest, reply.StatusCode);
        StringAssert.Contains(await reply.Content.ReadAsStringAsync(), "10 MB");
        AssertUnchanged(before, await Snapshot(api), "Te groot.pdf");
    }

    // Een tweede specialist zonder toestemming mag noch een verslag noch een bijlage opslaan.
    [TestCategory("TC-3.5.5-01")]
    [TestMethod(DisplayName = "TC-3.5.5-01 Zonder toegang geen dossiergegevens toevoegen")]
    public async Task NoAccess()
    {
        SeedNote(Patient, Gp, "Bestaand", "Bestaande tekst");
        LoginAs(SecondSpecialist);
        using var owner = await Client(Patient);
        using var stranger = await Client(SecondSpecialist);
        var before = await Snapshot(owner);
        Open($"{Record}/toevoegen");
        // Wacht tot de patiënt is opgehaald of geweigerd. Tijdens het laden bestaat het lege formulier al.
        var state = Wait.Until(d =>
        {
            if (d.FindElements(By.CssSelector("#access-description, main [role=alert]")).Any(e => e.Displayed))
                return "denied";
            return d.FindElements(By.CssSelector("section[aria-labelledby='selected-patient-heading']"))
                .Any(e => e.Text.Contains(Email(Patient))) ? "form" : null;
        });
        if (state == "form")
        {
            Find("#record-title").SendKeys("Onbevoegde invoer");
            Find("#record-content").SendKeys("Test A");
            Submit();
            Wait.Until(d => d.FindElements(By.Id("record-form-error")).Count > 0
                || d.FindElement(By.TagName("body")).Text.Contains(Confirmation));
            Assert.IsFalse(Find("body").Text.Contains(Confirmation), "Verslag zonder toestemming bevestigd.");
        }
        using var note = await stranger.PostAsJsonAsync($"{Api}/record-items",
            new { type = "TreatmentReport", title = "Onbevoegde invoer", content = "Test A" });
        using var file = await Upload(stranger, "Bijlage B.pdf", Pdf(100 * 1024));
        LoginAs(Patient);
        AssertUnchanged(before, await Snapshot(owner), "Onbevoegde invoer", "Bijlage B.pdf", own: true);
        Assert.AreEqual(HttpStatusCode.Forbidden, note.StatusCode, "Verslag zonder toestemming");
        Assert.AreEqual(HttpStatusCode.Forbidden, file.StatusCode, "Upload zonder toestemming");
    }

    // Trek toestemming via de patiëntensessie in terwijl de specialist twee concepten open heeft.
    [TestCategory("TC-3.5.5-02")]
    [TestMethod(DisplayName = "TC-3.5.5-02 Intrekken van toestemming blokkeert beide open formulieren")]
    public async Task RevokedWhileEditing()
    {
        StartSpecialist();
        using var owner = await Client(Patient);
        var before = await Snapshot(owner);
        Fill("Concept A", "Nog niet opgeslagen");
        string tab = Browser.CurrentWindowHandle;
        Browser.SwitchTo().NewWindow(WindowType.Tab);
        Fill("Concept A.pdf", file: Pdf(100 * 1024));
        using var response = await owner.DeleteAsync($"/api/record-access/{Specialist}");
        response.EnsureSuccessStatusCode();
        bool fileBlocked = SubmitAfterRevocation();
        Browser.SwitchTo().Window(tab);
        bool noteBlocked = SubmitAfterRevocation();
        LoginAs(Patient);
        AssertUnchanged(before, await Snapshot(owner), "Concept A", "Concept A.pdf", own: true);
        Assert.IsTrue(fileBlocked && noteBlocked, "Beide concepten moeten een weigering tonen.");
    }

    private sealed record Entry(int RecordItemId, string Type, string Title, string Content, string AuthorName,
        string AuthorRole, DateTime CreatedAt);
    private sealed record Attachment(int RecordItemId, string FileName);

    private DateTime Now() => Scalar<DateTime>(Patient, "SELECT dbo.GetLocalTime()");

    private async Task<Entry[]> Items(HttpClient api) =>
        await api.GetFromJsonAsync<Entry[]>($"{Api}/record-items") ?? throw new AssertFailedException("Geen dossierantwoord.");

    private void CheckEntry(Entry[] items, string type, string title, string content, DateTime start, DateTime end)
    {
        var found = items.Where(x => x.Title == title).ToArray();
        Assert.AreEqual(1, found.Length, title);
        var item = found[0];
        Assert.AreEqual(content, item.Content);
        Assert.AreEqual(FullName(Specialist), item.AuthorName);
        Assert.AreEqual("Specialist", item.AuthorRole);
        Assert.IsTrue(item.CreatedAt >= start && item.CreatedAt <= end, $"Registratietijd {item.CreatedAt:O} valt buiten {start:O} tot {end:O}.");
        Assert.AreEqual(type, item.Type, $"Onjuist type voor {title}.");
    }

    private async Task<Attachment> SingleFile(HttpClient api, string name)
    {
        var docs = await api.GetFromJsonAsync<Attachment[]>($"{Api}/documents");
        Assert.IsNotNull(docs);
        var matches = docs.Where(x => x.FileName == name).ToArray();
        Assert.AreEqual(1, matches.Length, name);
        return matches[0];
    }

    private async Task<HttpResponseMessage> Upload(HttpClient api, string name, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", name);
        return await api.PostAsync($"{Api}/documents", form);
    }

    private async Task<string> Snapshot(HttpClient api)
    {
        var items = await api.GetStringAsync($"{Api}/record-items");
        var documents = await api.GetStringAsync($"{Api}/documents");
        StringAssert.Contains(items, "Bestaande tekst");
        return items + "\n" + documents;
    }

    private void AssertUnchanged(string before, string after, string title, string? file = null, bool own = false)
    {
        Open(own ? "/patient/medisch-dossier" : Record);
        WaitForDocuments();
        string text = Find(Documents).Text;
        Assert.IsFalse(text.Contains(title), title);
        if (file != null) Assert.IsFalse(text.Contains(file), file);
        Assert.AreEqual(before, after, "De oorspronkelijke dossierregels en documenten moeten ongewijzigd blijven.");
    }

    private void StartSpecialist()
    {
        SeedNote(Patient, Gp, "Bestaand", "Bestaande tekst");
        Grant(Patient, Specialist);
        LoginAs(Specialist);
        Open(Record);
        WaitForDocuments();
    }

    private IWebElement Find(string css) => Wait.Until(d => d.FindElement(By.CssSelector(css)));

    private void WaitForDocuments()
    {
        Find(Documents);
        Wait.Until(d => d.FindElements(By.CssSelector($"{Documents} [role=status]")).Count == 0);
        Assert.IsEmpty(Browser.FindElements(By.CssSelector($"{Documents} [role=alert]")), "Dossier laden mislukt.");
    }

    private IWebElement DocumentRow(string title) => Wait.Until(d =>
        d.FindElements(By.CssSelector($"{Documents} li")).SingleOrDefault(e => e.Text.Contains(title)))!;

    private void Fill(string title, string? note = null, byte[]? file = null)
    {
        Open($"{Record}/toevoegen");
        Wait.Until(d => d.FindElement(By.CssSelector("section[aria-labelledby='selected-patient-heading']")).Text.Contains(Email(Patient)));
        Find("#record-title").SendKeys(title);
        if (note != null) Find("#record-content").SendKeys(note);
        if (file == null) return;
        files ??= Directory.CreateTempSubdirectory("epic3-");
        var path = Path.Combine(files.FullName, title);
        File.WriteAllBytes(path, file);
        Find("#record-file").SendKeys(path);
    }

    private void Submit() => Find("form button[type=submit]").Click();

    private void SubmitAndConfirm()
    {
        Submit();
        Wait.Until(d => d.FindElement(By.TagName("body")).Text.Contains(Confirmation)
            || d.FindElements(By.Id("record-form-error")).Count > 0);
        StringAssert.Contains(Find("body").Text, Confirmation);
        Find(Documents);
    }

    private bool SubmitAfterRevocation()
    {
        Submit();
        Wait.Until(d => d.FindElements(By.Id("record-form-error")).Count > 0 ||
            d.FindElement(By.TagName("body")).Text.Contains(Confirmation));
        return Browser.FindElements(By.Id("record-form-error")).Any(e => e.Text.Contains("toegang", StringComparison.OrdinalIgnoreCase));
    }

    // Kleine synthetische bijlagen, zonder Office-installatie of bestanden uit een persoonlijk dossier.
    private static byte[] Sample(string ext) => ext switch
    {
        "pdf" => Pdf(4096),
        "doc" => Encoding.ASCII.GetBytes(@"{\rtf1\ansi Test}"),
        "xls" => Convert.FromHexString("090004000200100004000C000000000000000004546573740A000000"),
        "ppt" => EmptyPresentation(),
        "docx" => Office("word/document.xml", "wordprocessingml.document", """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p/></w:body></w:document>
            """),
        "pptx" => Office("ppt/presentation.xml", "presentationml.presentation", """
            <p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"><p:notesSz cx="6858000" cy="9144000"/></p:presentation>
            """),
        "xlsx" => Office("xl/workbook.xml", "spreadsheetml.sheet", """
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
             xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets><sheet name="Test" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """),
        "jpg" or "jpeg" => Convert.FromBase64String("/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjL/wAARCAABAAEDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAf/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAFQEBAQAAAAAAAAAAAAAAAAAABAb/xAAUEQEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIRAxEAPwCHALkZ/9k="),
        "png" => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR42mNgYGgAAACEAIH3iD0+AAAAAElFTkSuQmCC"),
        "bmp" => Convert.FromBase64String("Qk06AAAAAAAAADYAAAAoAAAAAQAAAAEAAAABABgAAAAAAAQAAADEDgAAxA4AAAAAAAAAAAAAgAAAAA=="),
        "gif" => Convert.FromBase64String("R0lGODdhAQABAIEAAAAAgAAAAAAAAAAAACwAAAAAAQABAAAIBAABBAQAOw=="),
        "webp" => Convert.FromBase64String("UklGRjgAAABXRUJQVlA4ICwAAABwAQCdASoBAAEAAUAmJaACdAFAAAD+/HaP/7B3//nAf/84D+mDyzOFefAAAA=="),
        _ => throw new ArgumentOutOfRangeException(nameof(ext))
    };

    // Leeg samengesteld OLE-bestand met de streams Current User en PowerPoint Document.
    private static byte[] EmptyPresentation()
    {
        const string data = "H4sIAAAAAAACCu3YT0oDMRgF8DcTq63/pgWpUAS7cNFTuFH3RSq4cyEFXagwUxF3XsEjeARv4A30CBU36kpE3en4kkntICjjQrTwfuVr0k6SL01KFrm6rPXPzhvX+GQZBm9pBeO57wIfThV8nqa2OiitVEbKK8Pun+HejTFKDLvnE4wyo+L3d4rlNGOGMcuIsr8Aav65jKZ1HPDVQxNr2GcZ4xg/UUcpGIwVFOyTPy9WcMicMbouexMbSFiPC+dvIHT5Q3/2FOkT+vPLavPXH7mMtrbrZ7HK+jZntufn9bUWR8uvZ5H8k7n8f+8lWuL7HGPr4vRmx50DT8aeB51u0rNnQIerkHy7CiIiIiIiIiLyn0W4NW3Ye90702J5Ugf61Sxs3d7phLn2wUe/R3tFgEU8RNnnrATuTVbG82XXfnDR8RwtDIdxbTYxHD/QVoiIiIiIiIj8mncu9ACTACYAAA==";
        using var source = new MemoryStream(Convert.FromBase64String(data));
        using var uncompressed = new GZipStream(source, CompressionMode.Decompress);
        using var result = new MemoryStream();
        uncompressed.CopyTo(result);
        return result.ToArray();
    }

    private static byte[] Office(string path, string format, string xml)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Write(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            static string Link(string type, string target) => $"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/{type}" Target="{target}"/>
                </Relationships>
                """;
            string sheet = "";
            if (path == "xl/workbook.xml")
            {
                Write("xl/_rels/workbook.xml.rels", Link("worksheet", "worksheets/sheet1.xml"));
                Write("xl/worksheets/sheet1.xml", """
                    <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData/></worksheet>
                    """);
                sheet = """
                    <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                    """;
            }
            Write("[Content_Types].xml", $"""
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Override PartName="/{path}" ContentType="application/vnd.openxmlformats-officedocument.{format}.main+xml"/>
                  {sheet}
                </Types>
                """);
            Write("_rels/.rels", Link("officeDocument", path));
            Write(path, xml);
        }
        return bytes.ToArray();
    }
}
