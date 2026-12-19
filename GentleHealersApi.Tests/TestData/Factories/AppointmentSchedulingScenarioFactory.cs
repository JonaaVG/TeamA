using System.Data;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Tests.TestData.Factories;

public sealed record AppointmentSchedulingSpecialist(int SpecialistId, TestUserAccount Account, string FullName);
public sealed record AdditionalSchedulingPatient(TestUserAccount Account, CreatedTestPatient Patient, int ReferralTreatmentId);
public sealed record StoredAppointment(int AppointmentId, int SpecialistId, DateTime StartTime, DateTime EndTime, int LocationId);

public sealed record AppointmentSchedulingScenario(
    TestPracticeInfo Practice,
    TestUserAccount Practitioner,
    int PractitionerProfileId,
    TestUserAccount PatientAccount,
    CreatedTestPatient Patient,
    int LocationId,
    int SpecialtyId,
    string SpecialtyName,
    int TreatmentCodeId,
    string CareCode,
    int StandardDurationQuarters,
    int ReferralTreatmentId,
    int ReferralDurationQuarters,
    IReadOnlyList<AppointmentSchedulingSpecialist> Specialists,
    AppointmentSchedulingSpecialist? OtherSpecialtySpecialist);

/// <summary>
/// Creates isolated appointment-scheduling fixtures. Generated rows are intentionally retained
/// in the local test database; every call uses unique accounts, practice, location, specialty,
/// treatment code and referral data.
/// </summary>
public sealed class AppointmentSchedulingScenarioFactory
{
    private readonly string _connectionString;
    private readonly TestPracticeFactory _practiceFactory;
    private readonly TestUserFactory _userFactory;
    private readonly TestPatientFactory _patientFactory;

    public AppointmentSchedulingScenarioFactory(string connectionString)
    {
        _connectionString = connectionString;
        _practiceFactory = new TestPracticeFactory(connectionString);
        _userFactory = new TestUserFactory(connectionString);
        _patientFactory = new TestPatientFactory(connectionString);
    }

    public AppointmentSchedulingScenario Create(
        int specialistCount = 2,
        bool createOtherSpecialtySpecialist = false,
        IReadOnlyDictionary<int, (TimeSpan Open, TimeSpan Close)>? openingHours = null,
        bool closeWholeWeek = false,
        int standardDurationQuarters = 2,
        int? referralDurationQuarters = null)
    {
        if (specialistCount < 0) throw new ArgumentOutOfRangeException(nameof(specialistCount));
        if (standardDurationQuarters <= 0) throw new ArgumentOutOfRangeException(nameof(standardDurationQuarters));

        EnsureRoles();
        var nonce = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var practice = _practiceFactory.CreatePractice($"Appointment test practice {nonce}");
        var practitioner = _userFactory.CreateGeneralPractitioner();
        int practitionerProfileId = InsertPractitioner(practitioner.UserId, practice.PracticeId);

        var patientAccount = _userFactory.CreateUser(RoleType.Patient, $"e2_patient_{nonce}");
        var patient = _patientFactory.CreateAsync(
            patientAccount.UserId,
            practice.PracticeId,
            practitioner.UserId,
            dateOfBirth: new DateOnly(1990, 5, 14)).GetAwaiter().GetResult();
        SetDisplayName(patientAccount.UserId, "Mila", $"DeVries-{nonce}");

        int locationId = InsertLocation(nonce);
        string specialtyName = $"E2 Specialty {nonce}";
        int specialtyId = InsertSpecialty(specialtyName, locationId);
        CreateOpeningHours(locationId, openingHours, closeWholeWeek);

        string careCode = $"E2-{nonce}";
        int treatmentCodeId = InsertTreatmentCode(careCode, specialtyId, standardDurationQuarters);
        int durationQuarters = referralDurationQuarters ?? standardDurationQuarters;
        int referralTreatmentId = InsertOpenReferralTreatment(
            practitioner.UserId, practitionerProfileId, patient.PatientId, treatmentCodeId, durationQuarters);

        var specialists = new List<AppointmentSchedulingSpecialist>();
        for (int index = 0; index < specialistCount; index++)
        {
            string firstName = index == 0 ? "Noor" : "Samira";
            var user = _userFactory.CreateUser(RoleType.Specialist, $"e2_specialist_{nonce}_{index + 1}");
            SetDisplayName(user.UserId, firstName, $"Specialist-{nonce}-{index + 1}");
            int specialistId = InsertSpecialist(user.UserId, specialtyId);
            specialists.Add(new AppointmentSchedulingSpecialist(
                specialistId, user, $"{firstName} Specialist-{nonce}-{index + 1}"));
        }

        AppointmentSchedulingSpecialist? otherSpecialtySpecialist = null;
        if (createOtherSpecialtySpecialist)
        {
            string otherSpecialtyName = $"E2 Unrelated Specialty {nonce}";
            int otherSpecialtyId = InsertSpecialty(otherSpecialtyName, locationId);
            var user = _userFactory.CreateUser(RoleType.Specialist, $"e2_other_specialist_{nonce}");
            SetDisplayName(user.UserId, "Alex", $"Unrelated-{nonce}");
            int specialistId = InsertSpecialist(user.UserId, otherSpecialtyId);
            otherSpecialtySpecialist = new AppointmentSchedulingSpecialist(
                specialistId, user, $"Alex Unrelated-{nonce}");
        }

        return new AppointmentSchedulingScenario(
            practice, practitioner, practitionerProfileId, patientAccount, patient,
            locationId, specialtyId, specialtyName, treatmentCodeId, careCode,
            standardDurationQuarters, referralTreatmentId, durationQuarters,
            specialists, otherSpecialtySpecialist);
    }

    public void AddSpecialistUnavailability(
        int specialistId, DateTime from, DateTime to, string reason = "Automatische Selenium-test")
    {
        const string sql = """
            INSERT INTO dbo.SpecialistUnavailability (SpecialistId, FromTime, ToTime, Reason)
            VALUES (@SpecialistId, @FromTime, @ToTime, @Reason);
            """;
        Execute(sql,
            ("@SpecialistId", specialistId),
            ("@FromTime", from),
            ("@ToTime", to),
            ("@Reason", reason));
    }

    public void AddExpiredGoogleCalendarConnection(int specialistUserId)
    {
        Execute("""
            INSERT INTO dbo.SpecialistCalendarConnection
                (SpecialistUserId, RefreshTokenProtected, Status, ConnectedAt)
            VALUES (@SpecialistUserId, N'test-expired-token-not-used', N'Expired', SYSUTCDATETIME());
            """, ("@SpecialistUserId", specialistUserId));
    }

    public void AddExistingAppointment(
        AppointmentSchedulingScenario scenario,
        AppointmentSchedulingSpecialist specialist,
        DateTime start,
        int durationQuarters,
        bool cancelled = false)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, scenario.PatientAccount.UserId);
        using var command = new SqlCommand("""
            INSERT INTO dbo.Appointment
                (ReferralTreatmentId, PatientId, SpecialistId, SpecialtyId, StartTime,
                 DurationQuarters, Status, CreatedByUserId, CancelledAt, CancelledByUserId)
            VALUES
                (@ReferralTreatmentId, @PatientId, @SpecialistId, @SpecialtyId, @StartTime,
                 @DurationQuarters, @Status, @CreatedByUserId, @CancelledAt, @CancelledByUserId);
            """, connection);
        command.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value = scenario.ReferralTreatmentId;
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = scenario.Patient.PatientId;
        command.Parameters.Add("@SpecialistId", SqlDbType.Int).Value = specialist.SpecialistId;
        command.Parameters.Add("@SpecialtyId", SqlDbType.Int).Value = scenario.SpecialtyId;
        command.Parameters.Add("@StartTime", SqlDbType.DateTime2).Value = start;
        command.Parameters.Add("@DurationQuarters", SqlDbType.Int).Value = durationQuarters;
        command.Parameters.Add("@Status", SqlDbType.NVarChar, 20).Value = cancelled ? "Cancelled" : "Not completed";
        command.Parameters.Add("@CreatedByUserId", SqlDbType.Int).Value = scenario.PatientAccount.UserId;
        command.Parameters.Add("@CancelledAt", SqlDbType.DateTime2).Value =
            cancelled ? DateTime.Now : DBNull.Value;
        command.Parameters.Add("@CancelledByUserId", SqlDbType.Int).Value =
            cancelled ? scenario.PatientAccount.UserId : DBNull.Value;
        command.ExecuteNonQuery();
    }

    public (int AppointmentCount, string ReferralTreatmentStatus) ReadBookingState(
        AppointmentSchedulingScenario scenario)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, scenario.PatientAccount.UserId);
        using var command = new SqlCommand("""
            SELECT
                (SELECT COUNT(*) FROM dbo.Appointment WHERE ReferralTreatmentId = @ReferralTreatmentId),
                (SELECT Status FROM dbo.ReferralTreatment WHERE ReferralTreatmentId = @ReferralTreatmentId);
            """, connection);
        command.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value = scenario.ReferralTreatmentId;
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("Boekingsstatus kon niet worden gelezen.");
        return (reader.GetInt32(0), reader.GetString(1));
    }

    public AdditionalSchedulingPatient CreateAdditionalPatientReferral(AppointmentSchedulingScenario scenario)
    {
        var nonce = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var user = _userFactory.CreateUser(RoleType.Patient, $"e2_observer_{nonce}");
        var patient = _patientFactory.CreateAsync(
            user.UserId,
            scenario.Practice.PracticeId,
            scenario.Practitioner.UserId,
            dateOfBirth: new DateOnly(1988, 8, 18)).GetAwaiter().GetResult();
        SetDisplayName(user.UserId, "Sam", $"DeBoer-{nonce}");
        int referralTreatmentId = InsertOpenReferralTreatment(
            scenario.Practitioner.UserId,
            scenario.PractitionerProfileId,
            patient.PatientId,
            scenario.TreatmentCodeId,
            scenario.ReferralDurationQuarters);
        return new AdditionalSchedulingPatient(user, patient, referralTreatmentId);
    }

    public TestUserAccount CreatePatientWithoutReferral(AppointmentSchedulingScenario scenario)
    {
        var nonce = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var user = _userFactory.CreateUser(RoleType.Patient, $"e2_empty_referrals_{nonce}");
        _patientFactory.CreateAsync(
            user.UserId,
            scenario.Practice.PracticeId,
            scenario.Practitioner.UserId,
            dateOfBirth: new DateOnly(1992, 4, 17)).GetAwaiter().GetResult();
        SetDisplayName(user.UserId, "Geen", $"Verwijzing-{nonce}");
        return user;
    }

    public int AddOpenReferralTreatment(AppointmentSchedulingScenario scenario, string treatmentDescription)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treatmentDescription);
        string careCode = $"E2-{Guid.NewGuid():N}"[..13].ToUpperInvariant();
        int treatmentCodeId = InsertTreatmentCode(
            careCode, scenario.SpecialtyId, scenario.ReferralDurationQuarters, treatmentDescription);
        return InsertOpenReferralTreatment(
            scenario.Practitioner.UserId,
            scenario.PractitionerProfileId,
            scenario.Patient.PatientId,
            treatmentCodeId,
            scenario.ReferralDurationQuarters);
    }

    public int AddOpenTreatmentToSameReferral(AppointmentSchedulingScenario scenario, string treatmentDescription)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treatmentDescription);
        string careCode = $"E2-{Guid.NewGuid():N}"[..13].ToUpperInvariant();
        int treatmentCodeId = InsertTreatmentCode(
            careCode, scenario.SpecialtyId, scenario.ReferralDurationQuarters, treatmentDescription);

        using var connection = OpenConnection();
        SetSessionUser(connection, scenario.Practitioner.UserId);
        using var command = new SqlCommand("""
            INSERT INTO dbo.ReferralTreatment (ReferralId, TreatmentCodeId, DurationQuarters, Status)
            OUTPUT INSERTED.ReferralTreatmentId
            SELECT ReferralId, @TreatmentCodeId, @DurationQuarters, N'Open'
            FROM dbo.ReferralTreatment
            WHERE ReferralTreatmentId = @ExistingReferralTreatmentId;
            """, connection);
        command.Parameters.Add("@TreatmentCodeId", SqlDbType.Int).Value = treatmentCodeId;
        command.Parameters.Add("@DurationQuarters", SqlDbType.Int).Value = scenario.ReferralDurationQuarters;
        command.Parameters.Add("@ExistingReferralTreatmentId", SqlDbType.Int).Value = scenario.ReferralTreatmentId;
        return Convert.ToInt32(command.ExecuteScalar()
            ?? throw new InvalidOperationException("Het extra openstaande behandelingrecord kon niet worden aangemaakt."));
    }

    public void SetReferralCreatedAt(AppointmentSchedulingScenario scenario, DateTime createdAt)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, scenario.Practitioner.UserId);
        using var command = new SqlCommand("""
            UPDATE referral
            SET referral.CreatedAt = @CreatedAt,
                referral.ExpiresAt = DATEADD(DAY, 14, @CreatedAt)
            FROM dbo.Referral AS referral
            INNER JOIN dbo.ReferralTreatment AS treatment ON treatment.ReferralId = referral.ReferralId
            WHERE treatment.ReferralTreatmentId = @ReferralTreatmentId;
            """, connection);
        command.Parameters.Add("@CreatedAt", SqlDbType.DateTime2).Value = createdAt;
        command.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value = scenario.ReferralTreatmentId;
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("De aanmaakdatum van de testdoorverwijzing kon niet worden aangepast.");
    }

    public (int AppointmentCount, string ReferralTreatmentStatus) ReadBookingState(
        int patientUserId, int referralTreatmentId)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, patientUserId);
        using var command = new SqlCommand("""
            SELECT
                (SELECT COUNT(*) FROM dbo.Appointment WHERE ReferralTreatmentId = @ReferralTreatmentId),
                (SELECT Status FROM dbo.ReferralTreatment WHERE ReferralTreatmentId = @ReferralTreatmentId);
            """, connection);
        command.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value = referralTreatmentId;
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("Boekingsstatus kon niet worden gelezen.");
        return (reader.GetInt32(0), reader.GetString(1));
    }

    public IReadOnlyList<StoredAppointment> ReadAppointmentsForReferral(int patientUserId, int referralTreatmentId)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, patientUserId);
        using var command = new SqlCommand("""
            SELECT a.AppointmentId, a.SpecialistId, a.StartTime, a.EndTime, s.LocationId
            FROM dbo.Appointment AS a
            INNER JOIN dbo.Specialty AS s ON s.SpecialtyId = a.SpecialtyId
            WHERE a.ReferralTreatmentId = @ReferralTreatmentId AND a.CancelledAt IS NULL
            ORDER BY a.AppointmentId;
            """, connection);
        command.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value = referralTreatmentId;
        using var reader = command.ExecuteReader();
        var appointments = new List<StoredAppointment>();
        while (reader.Read())
        {
            appointments.Add(new StoredAppointment(
                reader.GetInt32(0), reader.GetInt32(1), reader.GetDateTime(2), reader.GetDateTime(3), reader.GetInt32(4)));
        }
        return appointments;
    }

    public string ReadPatientName(int patientUserId)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, patientUserId);
        using var command = new SqlCommand(
            "SELECT FirstName + N' ' + LastName FROM dbo.AppUser WHERE UserId = @UserId;", connection);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = patientUserId;
        return command.ExecuteScalar() as string
            ?? throw new InvalidOperationException("De testpatiëntnaam kon niet worden gelezen.");
    }

    public int CountActiveAppointmentsForSlot(int specialistUserId, int specialistId, DateTime start, DateTime end)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, specialistUserId);
        using var command = new SqlCommand("""
            SELECT COUNT(*) FROM dbo.Appointment
            WHERE SpecialistId = @SpecialistId AND CancelledAt IS NULL
              AND StartTime < @EndTime AND EndTime > @StartTime;
            """, connection);
        command.Parameters.Add("@SpecialistId", SqlDbType.Int).Value = specialistId;
        command.Parameters.Add("@StartTime", SqlDbType.DateTime2).Value = start;
        command.Parameters.Add("@EndTime", SqlDbType.DateTime2).Value = end;
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public IReadOnlyList<int> ReadActiveRecordAccessUsers(int patientUserId, int patientId)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, patientUserId);
        using var command = new SqlCommand("""
            SELECT UserId FROM dbo.RecordAccess
            WHERE PatientId = @PatientId AND RevokedAt IS NULL
            ORDER BY UserId;
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;
        using var reader = command.ExecuteReader();
        var users = new List<int>();
        while (reader.Read()) users.Add(reader.GetInt32(0));
        return users;
    }

    public string AddTestRecordItem(AppointmentSchedulingScenario scenario)
    {
        var roleSeeder = new GentleHealersApi.Tests.TestData.Infrastructure.RoleSeeder(_connectionString);
        roleSeeder.EnsureRoleExists(RoleType.SystemAdministrator);
        var administrator = _userFactory.CreateUser(RoleType.SystemAdministrator, "e2_record_admin");
        string title = $"AC233-Dossier-{Guid.NewGuid():N}";

        using var connection = OpenConnection();
        SetSessionUser(connection, administrator.UserId);
        using var command = new SqlCommand("""
            INSERT INTO dbo.RecordItem
                (PatientId, Type, Title, Content, CreatedByUserId, CreatedAt)
            VALUES
                (@PatientId, N'TestResult', @Title, N'Fictieve dossierinhoud voor de autorisatietest.',
                 @CreatedByUserId, SYSUTCDATETIME());
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = scenario.Patient.PatientId;
        command.Parameters.Add("@Title", SqlDbType.NVarChar, 200).Value = title;
        command.Parameters.Add("@CreatedByUserId", SqlDbType.Int).Value = administrator.UserId;
        command.ExecuteNonQuery();
        return title;
    }

    public int CountVisibleTestRecordItems(int userId, int patientId, string title)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, userId);
        using var command = new SqlCommand("""
            SELECT COUNT(*) FROM dbo.RecordItem
            WHERE PatientId = @PatientId AND Title = @Title;
            """, connection);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;
        command.Parameters.Add("@Title", SqlDbType.NVarChar, 200).Value = title;
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private void EnsureRoles()
    {
        var seeder = new GentleHealersApi.Tests.TestData.Infrastructure.RoleSeeder(_connectionString);
        seeder.EnsureRoleExists(RoleType.Patient);
        seeder.EnsureRoleExists(RoleType.GeneralPractitioner);
        seeder.EnsureRoleExists(RoleType.Specialist);
    }

    private int InsertPractitioner(int userId, int practiceId) => Convert.ToInt32(Scalar("""
        INSERT INTO dbo.GeneralPractitioner (UserId, PracticeId)
        OUTPUT INSERTED.GeneralPractitionerId
        VALUES (@UserId, @PracticeId);
        """, ("@UserId", userId), ("@PracticeId", practiceId)));

    private int InsertLocation(string nonce) => Convert.ToInt32(Scalar("""
        INSERT INTO dbo.Location (Name, Street, HouseNumber, HouseNumberAddition, PostalCode, City)
        OUTPUT INSERTED.LocationId
        VALUES (@Name, @Street, @HouseNumber, NULL, @PostalCode, @City);
        """, ("@Name", $"E2 Test Location {nonce}"), ("@Street", "Teststraat"),
        ("@HouseNumber", 22), ("@PostalCode", "1234AB"), ("@City", "Best")));

    private int InsertSpecialty(string name, int locationId)
    {
        bool specialtyHasLocation = Convert.ToInt32(Scalar(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.Specialty', N'LocationId') IS NULL THEN 0 ELSE 1 END;")) == 1;
        string sql = specialtyHasLocation
            ? "INSERT INTO dbo.Specialty (Name, LocationId) OUTPUT INSERTED.SpecialtyId VALUES (@Name, @LocationId);"
            : "INSERT INTO dbo.Specialty (Name) OUTPUT INSERTED.SpecialtyId VALUES (@Name);";
        return Convert.ToInt32(Scalar(sql,
            ("@Name", name), ("@LocationId", locationId)));
    }

    private int InsertTreatmentCode(
        string careCode, int specialtyId, int durationQuarters, string? description = null) =>
        Convert.ToInt32(Scalar("""
            INSERT INTO dbo.TreatmentCode (CareCode, Description, SpecialtyId, DurationQuarters, Cost, IsActive)
            OUTPUT INSERTED.TreatmentCodeId
            VALUES (@CareCode, @Description, @SpecialtyId, @DurationQuarters, 1.00, 1);
            """, ("@CareCode", careCode), ("@Description", description ?? $"Appointment test treatment {careCode}"),
            ("@SpecialtyId", specialtyId), ("@DurationQuarters", durationQuarters)));

    private int InsertSpecialist(int userId, int specialtyId)
    {
        int specialistId = Convert.ToInt32(Scalar("""
            INSERT INTO dbo.Specialist (UserId)
            OUTPUT INSERTED.SpecialistId
            VALUES (@UserId);
            """, ("@UserId", userId)));
        Execute("INSERT INTO dbo.SpecialistSpecialty (SpecialistId, SpecialtyId) VALUES (@SpecialistId, @SpecialtyId);",
            ("@SpecialistId", specialistId), ("@SpecialtyId", specialtyId));
        return specialistId;
    }

    private int InsertOpenReferralTreatment(
        int practitionerUserId, int practitionerProfileId, int patientId, int treatmentCodeId, int durationQuarters)
    {
        using var connection = OpenConnection();
        SetSessionUser(connection, practitionerUserId);

        using var referralCommand = new SqlCommand("""
            INSERT INTO dbo.Referral (PatientId, GeneralPractitionerId)
            OUTPUT INSERTED.ReferralId
            VALUES (@PatientId, @GeneralPractitionerId);
            """, connection);
        referralCommand.Parameters.Add("@PatientId", SqlDbType.Int).Value = patientId;
        referralCommand.Parameters.Add("@GeneralPractitionerId", SqlDbType.Int).Value = practitionerProfileId;
        int referralId = Convert.ToInt32(referralCommand.ExecuteScalar());

        bool hasReferralCode = Convert.ToInt32(Scalar(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.ReferralTreatment', N'ReferralCode') IS NULL THEN 0 ELSE 1 END;")) == 1;
        string treatmentSql = hasReferralCode
            ? "INSERT INTO dbo.ReferralTreatment (ReferralId, TreatmentCodeId, DurationQuarters, Status, ReferralCode) " +
              "OUTPUT INSERTED.ReferralTreatmentId VALUES (@ReferralId, @TreatmentCodeId, @DurationQuarters, N'Open', @ReferralCode);"
            : "INSERT INTO dbo.ReferralTreatment (ReferralId, TreatmentCodeId, DurationQuarters, Status) " +
              "OUTPUT INSERTED.ReferralTreatmentId VALUES (@ReferralId, @TreatmentCodeId, @DurationQuarters, N'Open');";
        using var treatmentCommand = new SqlCommand(treatmentSql, connection);
        treatmentCommand.Parameters.Add("@ReferralId", SqlDbType.Int).Value = referralId;
        treatmentCommand.Parameters.Add("@TreatmentCodeId", SqlDbType.Int).Value = treatmentCodeId;
        treatmentCommand.Parameters.Add("@DurationQuarters", SqlDbType.Int).Value = durationQuarters;
        if (hasReferralCode)
            treatmentCommand.Parameters.Add("@ReferralCode", SqlDbType.NVarChar, 8).Value = Guid.NewGuid().ToString("N")[..8];
        return Convert.ToInt32(treatmentCommand.ExecuteScalar());
    }

    private void CreateOpeningHours(
        int locationId,
        IReadOnlyDictionary<int, (TimeSpan Open, TimeSpan Close)>? openingHours,
        bool closeWholeWeek)
    {
        var standardHours = openingHours ?? Enumerable.Range(1, 5)
            .ToDictionary(day => day, _ => (TimeSpan.FromHours(9), TimeSpan.FromHours(17)));

        for (int day = 1; day <= 7; day++)
        {
            bool hasHours = standardHours.TryGetValue(day, out var hours);
            bool isOpen = !closeWholeWeek && hasHours;
            using var connection = OpenConnection();
            using var command = new SqlCommand("""
                INSERT INTO dbo.LocationOpeningHours (LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed)
                VALUES (@LocationId, @DayOfWeek, @OpeningTime, @ClosingTime, @IsClosed);
                """, connection);
            command.Parameters.Add("@LocationId", SqlDbType.Int).Value = locationId;
            command.Parameters.Add("@DayOfWeek", SqlDbType.Int).Value = day;
            command.Parameters.Add("@OpeningTime", SqlDbType.Time).Value =
                isOpen ? (object)hours.Open : DBNull.Value;
            command.Parameters.Add("@ClosingTime", SqlDbType.Time).Value =
                isOpen ? (object)hours.Close : DBNull.Value;
            command.Parameters.Add("@IsClosed", SqlDbType.Bit).Value = !isOpen;
            command.ExecuteNonQuery();
        }
    }

    private void SetDisplayName(int userId, string firstName, string lastName) => Execute("""
        UPDATE dbo.AppUser SET FirstName = @FirstName, LastName = @LastName WHERE UserId = @UserId;
        """, ("@FirstName", firstName), ("@LastName", lastName), ("@UserId", userId));

    private static void SetSessionUser(SqlConnection connection, int userId)
    {
        using var command = new SqlCommand(
            "EXEC sys.sp_set_session_context @key = N'UserId', @value = @UserId;", connection);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        command.ExecuteNonQuery();
    }

    private SqlConnection OpenConnection()
    {
        var connection = new SqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void Execute(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = OpenConnection();
        using var command = CreateCommand(connection, sql, parameters);
        command.ExecuteNonQuery();
    }

    private object Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = OpenConnection();
        using var command = CreateCommand(connection, sql, parameters);
        return command.ExecuteScalar() ?? throw new InvalidOperationException("The SQL insert did not return an ID.");
    }

    private static SqlCommand CreateCommand(
        SqlConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }
}
