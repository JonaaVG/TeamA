using System.Data;
using GentleHealersApi.Tests.TestData.Models;
using Microsoft.Data.SqlClient;

namespace GentleHealersApi.Tests.TestData.Factories;

public sealed record AppointmentOverviewSeed(DateTime StartTime, string Status);

public sealed record CreatedOverviewAppointment(
    int AppointmentId,
    DateTime StartTime,
    DateTime EndTime,
    string Status,
    string LocationName,
    string SpecialtyName,
    string TreatmentName,
    string SpecialistName);

/// <summary>
/// Adds persistent appointment-overview test records to the local test database.
/// Every call creates fresh accounts and appointment rows; this factory never deletes test data.
/// </summary>
public sealed class AppointmentOverviewScenarioFactory(string connectionString)
{
    private readonly TestUserFactory _users = new(connectionString);

    public IReadOnlyList<CreatedOverviewAppointment> CreateAppointments(
        ReferralTestScenario scenario,
        IReadOnlyList<AppointmentOverviewSeed> seeds,
        int specialistCount = 1)
    {
        ArgumentNullException.ThrowIfNull(scenario.Patient);
        ArgumentNullException.ThrowIfNull(scenario.PatientUser);
        if (seeds.Count == 0) return [];
        if (specialistCount < 1) throw new ArgumentOutOfRangeException(nameof(specialistCount));

        var treatment = ReadTreatmentDetails(scenario.TreatmentCodeId, scenario.Practitioner.UserId);
        var specialists = Enumerable.Range(0, specialistCount)
            .Select(_ => CreateSpecialist(treatment.SpecialtyId, scenario.Practitioner.UserId))
            .ToArray();

        var created = new List<CreatedOverviewAppointment>();
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        SetSessionUser(connection, scenario.Practitioner.UserId);
        using var transaction = connection.BeginTransaction();

        try
        {
            bool hasSpecialtyId = HasColumn(connection, transaction, "SpecialtyId");
            bool hasLocationId = HasColumn(connection, transaction, "LocationId");
            bool hasDepartmentName = HasColumn(connection, transaction, "DepartmentName");

            foreach (var (seed, index) in seeds.Select((seed, index) => (seed, index)))
            {
                var specialist = specialists[index % specialists.Length];
                int referralTreatmentId = InsertReferralTreatment(
                    connection, transaction, scenario, treatment.DurationQuarters, seed.StartTime);

                var columns = new List<string>
                {
                    "ReferralTreatmentId", "PatientId", "SpecialistId", "StartTime",
                    "DurationQuarters", "Status", "CreatedAt", "CreatedByUserId"
                };
                var values = new List<string>
                {
                    "@ReferralTreatmentId", "@PatientId", "@SpecialistId", "@StartTime",
                    "@DurationQuarters", "@Status", "SYSDATETIME()", "@CreatedByUserId"
                };
                if (hasSpecialtyId)
                {
                    columns.Add("SpecialtyId");
                    values.Add("@SpecialtyId");
                }
                if (hasLocationId)
                {
                    columns.Add("LocationId");
                    values.Add("@LocationId");
                }
                if (hasDepartmentName)
                {
                    columns.Add("DepartmentName");
                    values.Add("@DepartmentName");
                }

                using var appointmentCommand = new SqlCommand($"""
                    INSERT INTO dbo.Appointment ({string.Join(", ", columns)})
                    VALUES ({string.Join(", ", values)});
                    SELECT CONVERT(int, SCOPE_IDENTITY());
                    """, connection, transaction);
                appointmentCommand.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value = referralTreatmentId;
                appointmentCommand.Parameters.Add("@PatientId", SqlDbType.Int).Value = scenario.Patient.PatientId;
                appointmentCommand.Parameters.Add("@SpecialistId", SqlDbType.Int).Value = specialist.SpecialistId;
                appointmentCommand.Parameters.Add("@StartTime", SqlDbType.DateTime2).Value = seed.StartTime;
                appointmentCommand.Parameters.Add("@DurationQuarters", SqlDbType.Int).Value = treatment.DurationQuarters;
                appointmentCommand.Parameters.Add("@Status", SqlDbType.NVarChar, 20).Value = seed.Status;
                appointmentCommand.Parameters.Add("@CreatedByUserId", SqlDbType.Int).Value = scenario.Practitioner.UserId;
                if (hasSpecialtyId)
                    appointmentCommand.Parameters.Add("@SpecialtyId", SqlDbType.Int).Value = treatment.SpecialtyId;
                if (hasLocationId)
                    appointmentCommand.Parameters.Add("@LocationId", SqlDbType.Int).Value = treatment.LocationId;
                if (hasDepartmentName)
                    appointmentCommand.Parameters.Add("@DepartmentName", SqlDbType.NVarChar, 100).Value = treatment.SpecialtyName;

                int appointmentId = Convert.ToInt32(appointmentCommand.ExecuteScalar());

                using (var linkTreatmentCommand = new SqlCommand("""
                    INSERT INTO dbo.AppointmentTreatment
                        (AppointmentId, TreatmentCodeId, IsExtra, AddedByUserId, AddedAt)
                    VALUES (@AppointmentId, @TreatmentCodeId, 0, @AddedByUserId, SYSDATETIME());
                    UPDATE dbo.ReferralTreatment SET Status = @TreatmentStatus
                    WHERE ReferralTreatmentId = @ReferralTreatmentId;
                    """, connection, transaction))
                {
                    linkTreatmentCommand.Parameters.Add("@AppointmentId", SqlDbType.Int).Value = appointmentId;
                    linkTreatmentCommand.Parameters.Add("@TreatmentCodeId", SqlDbType.Int).Value = scenario.TreatmentCodeId;
                    linkTreatmentCommand.Parameters.Add("@AddedByUserId", SqlDbType.Int).Value = scenario.Practitioner.UserId;
                    linkTreatmentCommand.Parameters.Add("@ReferralTreatmentId", SqlDbType.Int).Value = referralTreatmentId;
                    linkTreatmentCommand.Parameters.Add("@TreatmentStatus", SqlDbType.NVarChar, 20).Value =
                        seed.Status == "Completed" ? "Completed" : "Scheduled";
                    linkTreatmentCommand.ExecuteNonQuery();
                }

                created.Add(new CreatedOverviewAppointment(
                    appointmentId,
                    seed.StartTime,
                    seed.StartTime.AddMinutes(treatment.DurationQuarters * 15),
                    seed.Status,
                    treatment.LocationName,
                    treatment.SpecialtyName,
                    treatment.TreatmentName,
                    specialist.Account.FirstName + " " + specialist.Account.LastName));
            }

            transaction.Commit();
            return created;
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private TestSpecialist CreateSpecialist(int specialtyId, int actingUserId)
    {
        var account = _users.CreateUser(RoleType.Specialist, "overview_specialist");
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        SetSessionUser(connection, actingUserId);

        using var transaction = connection.BeginTransaction();
        try
        {
            int specialistId;
            using (var command = new SqlCommand("""
                INSERT INTO dbo.Specialist (UserId)
                VALUES (@UserId);
                SELECT CONVERT(int, SCOPE_IDENTITY());
                """, connection, transaction))
            {
                command.Parameters.Add("@UserId", SqlDbType.Int).Value = account.UserId;
                specialistId = Convert.ToInt32(command.ExecuteScalar());
            }

            using (var command = new SqlCommand("""
                INSERT INTO dbo.SpecialistSpecialty (SpecialistId, SpecialtyId)
                VALUES (@SpecialistId, @SpecialtyId);
                """, connection, transaction))
            {
                command.Parameters.Add("@SpecialistId", SqlDbType.Int).Value = specialistId;
                command.Parameters.Add("@SpecialtyId", SqlDbType.Int).Value = specialtyId;
                command.ExecuteNonQuery();
            }

            transaction.Commit();
            return new TestSpecialist(specialistId, account);
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private TreatmentDetails ReadTreatmentDetails(int treatmentCodeId, int actingUserId)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        SetSessionUser(connection, actingUserId);
        using var command = new SqlCommand("""
            SELECT code.SpecialtyId, code.DurationQuarters, code.Description,
                   specialty.Name, specialty.LocationId, location.Name
            FROM dbo.TreatmentCode code
            JOIN dbo.Specialty specialty ON specialty.SpecialtyId = code.SpecialtyId
            JOIN dbo.Location location ON location.LocationId = specialty.LocationId
            WHERE code.TreatmentCodeId = @TreatmentCodeId;
            """, connection);
        command.Parameters.Add("@TreatmentCodeId", SqlDbType.Int).Value = treatmentCodeId;
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("De behandelcode of bijbehorende locatie ontbreekt.");
        return new TreatmentDetails(
            reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2),
            reader.GetString(3), reader.GetInt32(4), reader.GetString(5));
    }

    private static int InsertReferralTreatment(
        SqlConnection connection,
        SqlTransaction transaction,
        ReferralTestScenario scenario,
        int durationQuarters,
        DateTime appointmentStart)
    {
        using var command = new SqlCommand("""
            DECLARE @ReferralId int;
            INSERT INTO dbo.Referral (PatientId, GeneralPractitionerId, CreatedAt)
            VALUES (@PatientId, @GeneralPractitionerId, @ReferralCreatedAt);
            SET @ReferralId = CONVERT(int, SCOPE_IDENTITY());

            INSERT INTO dbo.ReferralTreatment (ReferralId, TreatmentCodeId, DurationQuarters, Note)
            VALUES (@ReferralId, @TreatmentCodeId, @DurationQuarters, NULL);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """, connection, transaction);
        command.Parameters.Add("@PatientId", SqlDbType.Int).Value = scenario.Patient!.PatientId;
        command.Parameters.Add("@GeneralPractitionerId", SqlDbType.Int).Value = scenario.PractitionerProfileId;
        command.Parameters.Add("@TreatmentCodeId", SqlDbType.Int).Value = scenario.TreatmentCodeId;
        command.Parameters.Add("@DurationQuarters", SqlDbType.Int).Value = durationQuarters;
        command.Parameters.Add("@ReferralCreatedAt", SqlDbType.DateTime2).Value = appointmentStart > DateTime.Now
            ? DateTime.Now.AddDays(-1)
            : appointmentStart.AddDays(-5);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static bool HasColumn(SqlConnection connection, SqlTransaction transaction, string columnName)
    {
        using var command = new SqlCommand(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.Appointment', @ColumnName) IS NULL THEN 0 ELSE 1 END;",
            connection, transaction);
        command.Parameters.Add("@ColumnName", SqlDbType.NVarChar, 128).Value = columnName;
        return Convert.ToInt32(command.ExecuteScalar()) == 1;
    }

    private static void SetSessionUser(SqlConnection connection, int userId)
    {
        using var command = new SqlCommand(
            "EXEC sys.sp_set_session_context @key=N'UserId', @value=@UserId;", connection);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        command.ExecuteNonQuery();
    }

    private sealed record TreatmentDetails(
        int SpecialtyId, int DurationQuarters, string TreatmentName,
        string SpecialtyName, int LocationId, string LocationName);

    private sealed record TestSpecialist(int SpecialistId, TestUserAccount Account);
}
