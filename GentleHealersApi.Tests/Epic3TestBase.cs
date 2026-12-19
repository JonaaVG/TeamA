using System.Text;
using GentleHealersApi.Tests.TestData.Factories;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;
using System.Net.Http.Json;
using System.Text.Json;

namespace GentleHealersApi.Tests;

// De basisklasse staat alleen een lokale site en een wegwerpkopie van de testdatabase toe.
// Elk scenario krijgt zijn eigen patiënten en zorgverleners. De beveiligingsregels blijven actief.
public abstract class Epic3TestBase : StorySeleniumTestBase
{
    private readonly Dictionary<int, TestUserAccount> accounts = new();
    private readonly Dictionary<int, CreatedTestPatient> patients = new();
    private TestUserFactory users = null!;
    private int? specialist, second, third, nurse, staff, admin;

    protected string Suffix { get; } = RandomSuffix();
    protected int Patient { get; private set; }
    protected int OtherPatient { get; private set; }
    protected int Gp { get; private set; }
    protected int OtherGp { get; private set; }
    protected int PartnerGp { get; private set; }
    protected int Specialist => specialist ??= AddSpecialist();
    protected int SecondSpecialist => second ??= AddSpecialist();
    protected int ThirdSpecialist => third ??= AddSpecialist();
    protected int Nurse => nurse ??= AddUser(RoleType.Nurse);
    protected int Staff => staff ??= AddUser(RoleType.AdministrativeStaff);
    protected int Admin => admin ??= AddUser(RoleType.SystemAdministrator);

    // Patient en OtherPatient zijn gebruikers-ID's, PatientId en OtherPatientId zijn dossier-ID's.
    protected int PatientId => patients[Patient].PatientId;
    protected int OtherPatientId => patients[OtherPatient].PatientId;
    protected string Bsn(int userId) => patients[userId].Bsn;
    protected string Email(int userId) => accounts[userId].Email;
    protected string FullName(int userId) => $"{accounts[userId].FirstName} {accounts[userId].LastName}";

    [TestInitialize]
    public async Task CreateEpic3Patients()
    {
        var sql = Environment.GetEnvironmentVariable("GH_STORY_SQL")!;
        var practices = new TestPracticeFactory(sql);
        var factory = new TestPatientFactory(sql);
        users = new TestUserFactory(sql, factory);
        var practice = practices.CreatePractice().PracticeId;
        Gp = AddGp(practice);
        PartnerGp = AddGp(practice);
        Patient = AddUser(RoleType.Patient);
        patients[Patient] = await factory.CreateAsync(Patient, practice, Gp);

        var otherPractice = practices.CreatePractice().PracticeId;
        OtherGp = AddGp(otherPractice);
        OtherPatient = AddUser(RoleType.Patient);
        patients[OtherPatient] = await factory.CreateAsync(OtherPatient, otherPractice, OtherGp);
    }

    private int AddUser(RoleType role)
    {
        var account = users.CreateUser(role, $"ep3_{role}");
        accounts.Add(account.UserId, account);
        return account.UserId;
    }

    private int AddGp(int practiceId)
    {
        var id = AddUser(RoleType.GeneralPractitioner);
        Execute(id, "INSERT dbo.GeneralPractitioner(UserId, PracticeId) VALUES (@id, @practice)",
            ("@id", id), ("@practice", practiceId));
        return id;
    }

    private int AddSpecialist()
    {
        var id = AddUser(RoleType.Specialist);
        Execute(id, "INSERT dbo.Specialist(UserId) VALUES (@id)", ("@id", id));
        return id;
    }

    protected void LoginAs(int userId) => Login(Email(userId), accounts[userId].Password);

    // Een nieuw ingelogde API-sessie per gebruiker, onafhankelijk van de geopende browser.
    protected async Task<HttpClient> Client(int userId)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(Environment.GetEnvironmentVariable("GH_STORY_SITE_URL")!)
        };
        try
        {
            var account = accounts[userId];
            using var response = await client.PostAsJsonAsync("/api/auth/login", new { account.Email, account.Password });
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            var token = result.GetProperty("token").GetString();
            Assert.IsFalse(string.IsNullOrWhiteSpace(token), "Geen token ontvangen voor het testaccount.");
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    // Alleen voor de beginsituatie of een wijziging door een andere gebruiker.
    protected void Grant(int patient, int provider) =>
        Execute(patient, """
            INSERT dbo.RecordAccess (PatientId, UserId, GrantedVia) VALUES (@patient, @provider, 'Patient')
            """, ("@patient", patients[patient].PatientId), ("@provider", provider));

    protected void Revoke(int patient, int provider) =>
        Execute(patient, """
            UPDATE dbo.RecordAccess SET RevokedAt = dbo.GetLocalTime()
            WHERE PatientId = @patient AND UserId = @provider AND RevokedAt IS NULL;
            IF @@ROWCOUNT <> 1 THROW 51000, 'Geen unieke actieve toestemming gevonden.', 1;
            """, ("@patient", patients[patient].PatientId), ("@provider", provider));

    protected int SeedNote(int patient, int author, string title, string content) =>
        Scalar<int>(author, """
            INSERT dbo.RecordItem(PatientId, Type, Title, Content, CreatedByUserId)
            VALUES (@patient, 'TreatmentReport', @title, @content, @author);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """, ("@patient", patients[patient].PatientId), ("@title", title),
            ("@content", content), ("@author", author));

    protected int Execute(int asUserId, string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = OpenConnection();
        using var command = Command(connection, asUserId, sql, parameters);
        return command.ExecuteNonQuery();
    }

    protected T Scalar<T>(int asUserId, string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = OpenConnection();
        using var command = Command(connection, asUserId, sql, parameters);
        var value = command.ExecuteScalar();
        Assert.IsNotNull(value, "De query op de testgegevens gaf geen rij terug.");
        return (T)value;
    }

    private static SqlCommand Command(SqlConnection connection, int userId, string sql,
        (string Name, object Value)[] parameters)
    {
        var command = new SqlCommand("EXEC sys.sp_set_session_context @key=N'UserId', @value=@EpicActor;\n" + sql, connection);
        command.Parameters.AddWithValue("@EpicActor", userId);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    // Eén lege pagina met geldige objectposities. Vul vóór de kruisverwijzing aan tot exact de gevraagde lengte.
    protected static byte[] Pdf(int size)
    {
        string[] objects = [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] >>"
        ];
        string body = "%PDF-1.4\n";
        string xref = "xref\n0 4\n0000000000 65535 f \n";
        for (int i = 0; i < objects.Length; i++)
        {
            xref += $"{body.Length:D10} 00000 n \n";
            body += $"{i + 1} 0 obj\n{objects[i]}\nendobj\n";
        }
        xref += "trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n";
        const string end = "\n%%EOF\n";
        int offset = size - xref.Length - 10 - end.Length;
        ArgumentOutOfRangeException.ThrowIfLessThan(offset, body.Length);
        var bytes = new byte[size];
        Array.Fill(bytes, (byte)' ');
        Encoding.ASCII.GetBytes(body, bytes.AsSpan());
        Encoding.ASCII.GetBytes($"{xref}{offset:D10}{end}", bytes.AsSpan(offset));
        return bytes;
    }
}
