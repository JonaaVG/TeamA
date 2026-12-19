using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
[TestCategory("US3.4")]
public sealed class US_3_4_RecordView : Epic3TestBase
{
    private string Api => $"/api/patient/{PatientId}";
    private string Record => $"/patienten/{PatientId}/dossier";
    private string Treatment => $"Behandeling {Suffix}";
    private string Medicine => $"Testmiddel A {Suffix}";
    private string Contents(string title) => $"{title} voor testpatiënt {Suffix}";
    private readonly byte[] pdf = Pdf(1024);

    // TC 3.4.1-01: De specialist ziet met toestemming ook de voorgeschiedenis en de inhoud van de drie stukken.
    [TestCategory("TC-3.4.1-01")]
    [TestMethod(DisplayName = "TC-3.4.1-01 Specialist ziet na toestemming het volledige dossier")]
    public async Task TC_3_4_1_01_SpecialistWithPermission()
    {
        SeedAppointments(false);
        var record = await PrepareRecord();
        Grant(Patient, Specialist);
        LoginAs(Specialist);
        Open(Record);
        await CheckCompleteRecord(Specialist, record);
    }

    // TC 3.4.1-02: Toestemming bij de boeking geeft al vóór de afspraak toegang.
    [TestCategory("TC-3.4.1-02")]
    [TestMethod(DisplayName = "TC-3.4.1-02 Specialist opent het dossier via een afspraak")]
    public async Task TC_3_4_1_02_SpecialistBeforeAppointment()
    {
        SeedAppointments(true);
        var record = await PrepareRecord("Controle A", "Test A", "Scan A.pdf");
        LoginAs(Specialist);
        Open("/specialist/agenda");
        Wait.Until(d => d.FindElement(By.Id("day-panel")).FindElements(By.CssSelector("[role=status]")).Count == 0);
        Browser.FindElement(By.CssSelector("main [role=tablist] + button")).Click();
        var panel = Wait.Until(d => d.FindElements(By.CssSelector("#day-panel li, #day-panel [role=alert]"))
            .FirstOrDefault(e => e.Text.Contains(FullName(Patient)) || e.GetDomAttribute("role") == "alert"));
        string? agendaIssue = null;
        if (panel.GetDomAttribute("role") == "alert")
        {
            agendaIssue = $"Agenda niet geladen: {panel.Text}";
            Open(Record);
        }
        else
        {
            // De agenda toont de patiëntnaam. De specialist opent die patiënt via Patiënt zoeken.
            var name = panel.FindElements(By.TagName("dd")).Single(e => e.Text == FullName(Patient)).Text;
            SearchAndOpen(name, Record);
        }
        await CheckCompleteRecord(Specialist, record, agendaIssue);
    }

    // TC 3.4.1-03: De eigen huisarts heeft zonder aparte toestemming inzage na het zoeken op BSN.
    [TestCategory("TC-3.4.1-03")]
    [TestMethod(DisplayName = "TC-3.4.1-03 Huisarts bekijkt het volledige dossier van een eigen patiënt")]
    public async Task TC_3_4_1_03_PracticeDoctor()
    {
        SeedAppointments(false);
        var record = await PrepareRecord("Consult A");
        LoginAs(Gp);
        SearchAndOpen(Bsn(Patient), Record);
        await CheckCompleteRecord(Gp, record);
    }

    // TC 3.4.2-01: De huisarts slaat wijzigingen op terwijl het dossier van de specialist open blijft.
    [TestCategory("TC-3.4.2-01")]
    [TestMethod(DisplayName = "TC-3.4.2-01 Nieuwe uitslag en gewijzigde gegevens verschijnen na vernieuwen")]
    public async Task TC_3_4_2_01_RefreshUpdatedRecord()
    {
        Grant(Patient, Specialist);
        using var gp = await Client(Gp);
        var medication = new { medicationName = Medicine, dosage = "2 mg", frequency = "Dagelijks", isActive = true };
        using var added = await gp.PostAsJsonAsync($"{Api}/medications", medication);
        var medicationId = await CreatedId(added, "medicationId");
        // De huisarts gebruikt hetzelfde formulier als in het portaal, in een aparte sessie.
        var first = await SaveForm(gp, "Onderzoek A", "Uitslag van het eerste onderzoek.");

        LoginAs(Specialist);
        Open(Record);
        CheckMedication("Ja");
        CheckDocumentList(first);
        var before = RecordText();
        Assert.IsFalse(before.Contains("Onderzoek B") || before.Contains("Controle B"));

        using var stopped = await gp.PutAsJsonAsync($"{Api}/medications/{medicationId}", medication with { isActive = false });
        Assert.AreEqual(HttpStatusCode.NoContent, stopped.StatusCode);
        var report = await SaveForm(gp, "Controle B", "Behandelverslag van de tweede controle.");
        var result = await SaveForm(gp, "Onderzoek B", "Uitslag van het tweede onderzoek.");

        Browser.Navigate().Refresh();
        CheckMedication("Nee");
        CheckDocumentList(first, report, result);
        Open("/");
        Open(Record);
        CheckMedication("Nee");
        CheckDocumentList(first, report, result);

        using var specialist = await Client(Specialist);
        var saved = await specialist.GetFromJsonAsync<JsonElement[]>($"{Api}/record-items");
        Assert.IsNotNull(saved);
        foreach (var note in new[] { report, result })
        {
            var item = saved.Single(i => i.GetProperty("title").GetString() == note.Title);
            Assert.AreEqual(note.Id, item.GetProperty("recordItemId").GetInt32());
            Assert.AreEqual(note.Content, item.GetProperty("content").GetString());
            Wait.Until(d => d.FindElement(By.CssSelector($"a[href='{Record}/documenten/{note.Id}']"))).Click();
            var detail = Wait.Until(d => d.FindElement(By.TagName("article")));
            Assert.AreEqual(note.Title, detail.FindElement(By.TagName("h1")).Text);
            Assert.AreEqual(note.Content, detail.FindElement(By.CssSelector("[aria-labelledby=note-heading] p")).Text);
            StringAssert.Contains(detail.Text, FullName(Gp));
            Open(Record);
        }
    }

    private sealed record FormNote(int Id, string Title, string Content);

    // PatientRecordAddPage verstuurt ook een verslag of uitslag zonder bijlage via deze route.
    private async Task<FormNote> SaveForm(HttpClient doctor, string title, string content)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Document"), "type" },
            { new StringContent(title), "title" },
            { new StringContent(content), "content" }
        };
        using var response = await doctor.PostAsync($"{Api}/record-items/with-document", form);
        return new FormNote(await CreatedId(response, "recordItemId"), title, content);
    }

    private void CheckDocumentList(params FormNote[] expected)
    {
        RecordText();
        var rows = Browser.FindElements(By.CssSelector("[aria-labelledby=documents-heading] li"));
        foreach (var note in expected)
        {
            var matches = rows.Where(row => row.FindElement(By.TagName("p")).Text == note.Title).ToArray();
            Assert.AreEqual(1, matches.Length, $"{note.Title} moet precies één keer zichtbaar zijn.");
            Assert.AreEqual($"{Record}/documenten/{note.Id}", matches[0].FindElement(By.TagName("a")).GetDomAttribute("href"));
        }
    }

    // TC 3.4.3-01: Ook via een directe aanvraag zien buitenstaanders de uitslag en bijlage niet.
    [TestCategory("TC-3.4.3-01")]
    [TestMethod(DisplayName = "TC-3.4.3-01 Zorgverlener zonder toegang vraagt losse dossieronderdelen op")]
    public async Task TC_3_4_3_01_UnrelatedProviders()
    {
        var record = await PrepareRecord();
        using var gp = await Client(Gp);
        await CheckReadable(gp, record);
        foreach (var user in new[] { SecondSpecialist, OtherGp })
        {
            LoginAs(user);
            using var outsider = await Client(user);
            Open(Record);
            await CheckRestricted(outsider, record);
        }
    }

    // TC 3.4.3-02: Intrekken via de patiëntensessie blokkeert ook de bestaande specialistensessie.
    [TestCategory("TC-3.4.3-02")]
    [TestMethod(DisplayName = "TC-3.4.3-02 Een open sessie geeft na intrekking geen toegang meer")]
    public async Task TC_3_4_3_02_RevokedWhileOpen()
    {
        var record = await PrepareRecord(result: "Test A", fileName: "Verslag A.pdf");
        Grant(Patient, Specialist);
        LoginAs(Specialist);
        Open(Record);
        StringAssert.Contains(RecordText(), record.Attachment);
        using var specialist = await Client(Specialist);
        await CheckReadable(specialist, record);
        using var patient = await Client(Patient);
        using var revoke = await patient.DeleteAsync($"/api/record-access/{Specialist}");
        Assert.AreEqual(HttpStatusCode.OK, revoke.StatusCode);
        Browser.Navigate().Refresh();
        await CheckRestricted(specialist, record);
    }

    // TC 3.4.4-01: De verpleegkundige mag een patiënt kiezen, maar ook haar eigen bijlage niet teruglezen.
    [TestCategory("TC-3.4.4-01")]
    [TestMethod(DisplayName = "TC-3.4.4-01 Verpleegkundige kan ook de eigen toevoeging niet teruglezen")]
    public async Task TC_3_4_4_01_NurseAddOnly()
    {
        var record = await PrepareRecord("Consult A", fileName: "Meting A.pdf", uploader: Nurse);
        using var gp = await Client(Gp);
        await CheckReadable(gp, record);
        LoginAs(Nurse);
        SearchAndOpen(Email(Patient), $"{Record}/toevoegen");
        Wait.Until(d => d.FindElement(By.Id("record-title")).Enabled && d.FindElement(By.TagName("main")).Text.Contains(Email(Patient)));
        Assert.IsFalse(Browser.FindElement(By.TagName("main")).Text.Contains(record.Report));
        Assert.IsFalse(Browser.FindElement(By.TagName("main")).Text.Contains(record.FileName));
        using var nurse = await Client(Nurse);
        Open(Record);
        await CheckRestricted(nurse, record);
        using var search = await nurse.GetAsync($"{Api}/record-items?query={Uri.EscapeDataString(record.Report)}");
        Assert.AreEqual(HttpStatusCode.Forbidden, search.StatusCode);
        Assert.IsFalse((await search.Content.ReadAsStringAsync()).Contains(record.Report));
    }

    private void SearchAndOpen(string query, string target)
    {
        Open("/patient/zoeken");
        var search = Wait.Until(d => d.FindElement(By.CssSelector("form button[type=submit]")).Enabled
            ? d.FindElement(By.CssSelector("form input[type=text]")) : null);
        search.SendKeys(query + Keys.Enter);
        Wait.Until(d => d.FindElement(By.CssSelector($"li a[href='{target}']"))).Click();
    }

    private string RecordText()
    {
        var main = Wait.Until(d => d.FindElements(By.CssSelector("main section[aria-labelledby='documents-heading'], main > div > [role=alert], #access-description")).FirstOrDefault());
        Assert.IsTrue(main.TagName == "section", $"Dossier niet geopend: {main.Text}");
        var text = Browser.FindElement(By.TagName("main")).Text;
        StringAssert.Contains(text, Email(Patient));
        return text;
    }

    private void CheckMedication(string active)
    {
        var row = Wait.Until(d => d.FindElements(By.CssSelector("[aria-labelledby=medication-heading] tbody tr"))
            .FirstOrDefault(r => r.Text.Contains(Medicine)));
        var cells = row.FindElements(By.TagName("td"));
        Assert.AreEqual(active, cells[3].Text);
        if (active == "Nee") Assert.IsTrue(cells[4].Text.Any(char.IsDigit), "Stopdatum ontbreekt.");
    }

    private async Task CheckCompleteRecord(int user, Details record, string? agendaIssue = null)
    {
        using var provider = await Client(user);
        await CheckReadable(provider, record);
        var text = RecordText();
        var missing = new[] { Treatment, record.Report, record.Result, record.Attachment }
            .Where(item => !text.Contains(item)).ToList();

        foreach (var title in new[] { record.Attachment, record.Report, record.Result })
        {
            if (missing.Contains(title)) continue;
            var link = Browser.FindElements(By.CssSelector("main li"))
                .First(e => e.Text.Contains(title)).FindElement(By.TagName("a"));
            link.Click();
            var article = Wait.Until(d => d.FindElement(By.TagName("article")));
            StringAssert.Contains(article.Text, Contents(title));
            if (title == record.Attachment)
            {
                var attachment = Wait.Until(d => d.FindElement(By.CssSelector("[aria-labelledby=attachment-heading] a")));
                StringAssert.Contains(attachment.Text, record.FileName);
                var actual = ((IJavaScriptExecutor)Browser).ExecuteAsyncScript("""
                    const [url, done] = arguments;
                    fetch(url).then(r => r.arrayBuffer()).then(buf =>
                        done(btoa(String.fromCharCode(...new Uint8Array(buf))))).catch(() => done(''));
                    """, attachment.GetDomAttribute("href")!) as string;
                Assert.AreEqual(Convert.ToBase64String(pdf), actual);
            }
            Open(Record);
            RecordText();
        }
        if (agendaIssue != null) missing.Add(agendaIssue);
        Assert.AreEqual(0, missing.Count, "Ontbrekend bij dossierinzage: " + string.Join(", ", missing));
    }

    // De detailpagina gebruikt de verzameling van de patiënt. Alleen de bijlage heeft een eigen download-URL.
    private async Task CheckReadable(HttpClient provider, Details record)
    {
        var items = await provider.GetFromJsonAsync<JsonElement[]>($"{Api}/record-items");
        Assert.IsNotNull(items);
        foreach (var title in new[] { record.Result, record.Report, record.Attachment })
            Assert.AreEqual(1, items.Count(i => i.GetProperty("patientId").GetInt32() == PatientId
                && i.GetProperty("title").GetString() == title && i.GetProperty("content").GetString() == Contents(title)), title);
        var actual = await provider.GetByteArrayAsync($"{Api}/documents/{record.FileId}/content");
        CollectionAssert.AreEqual(pdf, actual);
    }

    private async Task CheckRestricted(HttpClient provider, Details record)
    {
        AssertDeniedScreen(record);
        foreach (var path in new[] { "documents", "record-items", "medications", "allergies" })
        {
            using var response = await provider.GetAsync($"{Api}/{path}");
            var body = await response.Content.ReadAsStringAsync();
            if (response.StatusCode == HttpStatusCode.OK)
                Assert.AreEqual(0, JsonSerializer.Deserialize<JsonElement[]>(body)!.Length, path);
            else
                Assert.IsTrue(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, path);
            AssertNoDetails(body, record);
        }
        using var file = await provider.GetAsync($"{Api}/documents/{record.FileId}/content");
        Assert.IsTrue(file.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, "Bijlage niet afgeschermd.");
        AssertNoDetails(await file.Content.ReadAsStringAsync(), record);
        foreach (int id in new[] { record.ResultId, record.ReportId, record.FileId })
        {
            Open($"{Record}/documenten/{id}");
            AssertDeniedScreen(record);
        }
    }

    private void AssertDeniedScreen(Details record)
    {
        Wait.Until(d => d.FindElements(By.CssSelector("#access-description, main [role=alert], main article, #documents-heading")).Count > 0);
        AssertNoDetails(Browser.FindElement(By.TagName("body")).Text, record);
        Assert.AreEqual(0, Browser.FindElements(By.CssSelector("main article, #documents-heading")).Count, "Dossier toch geopend.");
    }

    private static void AssertNoDetails(string text, Details record)
    {
        foreach (var marker in new[] { record.Report, record.Result, record.FileName, record.Attachment, "%PDF-" })
            Assert.IsFalse(text.Contains(marker), $"Onbevoegde inzage in {marker}.");
    }

    private sealed record Details(string Report, int ReportId, string Result, int ResultId, string FileName, int FileId)
    {
        public string Attachment => Path.GetFileNameWithoutExtension(FileName);
    }

    private async Task<Details> PrepareRecord(string report = "Intake A", string result = "Onderzoek A",
        string fileName = "Bijlage A.pdf", int? uploader = null)
    {
        using var gp = await Client(Gp);
        var reportId = await AddItem(gp, "TreatmentReport", report);
        var resultId = await AddItem(gp, "TestResult", result);
        using var writer = uploader.HasValue ? await Client(uploader.Value) : null;
        var title = Path.GetFileNameWithoutExtension(fileName);
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Document"), "type" },
            { new StringContent(title), "title" },
            { new StringContent(Contents(title)), "content" },
            { new ByteArrayContent(pdf), "file", fileName }
        };
        using var response = await (writer ?? gp).PostAsync($"{Api}/record-items/with-document", form);
        return new Details(report, reportId, result, resultId, fileName, await CreatedId(response, "recordItemId"));
    }

    private async Task<int> AddItem(HttpClient gp, string type, string title)
    {
        using var response = await gp.PostAsJsonAsync($"{Api}/record-items", new { type, title, content = Contents(title) });
        return await CreatedId(response, "recordItemId");
    }

    private static async Task<int> CreatedId(HttpResponseMessage response, string key)
    {
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, $"Aanmaak testgegevens voor {key} mislukt.");
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty(key).GetInt32();
    }

    // Een eerdere behandeling bij een andere arts. De optionele nieuwe afspraak heeft de toestemming uit de boeking.
    private void SeedAppointments(bool future)
    {
        Execute(Staff, """
            INSERT dbo.Location (Name, Street, HouseNumber, PostalCode, City)
            VALUES (CONCAT(N'Locatie ', @key), N'Teststraat', 1, N'1234AB', N'Teststad');
            DECLARE @location int = SCOPE_IDENTITY();
            INSERT dbo.LocationOpeningHours(LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed)
            SELECT @location, d.nr, '08:00', '16:00', 0 FROM (VALUES (1),(2),(3),(4),(5),(6),(7)) d(nr);
            INSERT dbo.Specialty(Name, LocationId) VALUES (CONCAT(N'Afdeling ', @key), @location);
            DECLARE @specialty int = SCOPE_IDENTITY();
            DECLARE @previous int = (SELECT SpecialistId FROM dbo.Specialist WHERE UserId=@other);
            DECLARE @next int = (SELECT SpecialistId FROM dbo.Specialist WHERE UserId=@doctor);
            INSERT dbo.SpecialistSpecialty(SpecialistId, SpecialtyId)
            VALUES (@previous, @specialty), (@next, @specialty);
            INSERT dbo.TreatmentCode(CareCode, Description, SpecialtyId, DurationQuarters, Cost)
            VALUES (CONCAT(N'T34', @key), @description, @specialty, 2, 10.00);
            DECLARE @code int = SCOPE_IDENTITY();

            EXEC sys.sp_set_session_context @key=N'UserId', @value=@user;
            INSERT dbo.Appointment(PatientId, SpecialistId, SpecialtyId, StartTime, DurationQuarters, CreatedByUserId, Status)
            VALUES (@patient, @previous, @specialty, DATEADD(day, -14, @start), 2, @user, N'Completed');
            DECLARE @appointment int = SCOPE_IDENTITY();
            INSERT dbo.AppointmentTreatment(AppointmentId, TreatmentCodeId, AddedByUserId)
            VALUES (@appointment, @code, @user);
            IF @future = 1
            BEGIN
                INSERT dbo.Appointment(PatientId, SpecialistId, SpecialtyId, StartTime, DurationQuarters, CreatedByUserId)
                VALUES (@patient, @next, @specialty, @start, 2, @user);
                SET @appointment = SCOPE_IDENTITY();
                INSERT dbo.AppointmentTreatment(AppointmentId, TreatmentCodeId, AddedByUserId)
                VALUES (@appointment, @code, @user);
                INSERT dbo.RecordAccess(PatientId, UserId, GrantedVia) VALUES (@patient, @doctor, N'Patient');
            END
            """, ("@key", Suffix), ("@description", Treatment), ("@start", DateTime.Today.AddDays(7).AddHours(10)),
            ("@user", Patient), ("@patient", PatientId), ("@doctor", Specialist), ("@other", SecondSpecialist), ("@future", future));
    }
}
