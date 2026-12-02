using System.Data;
using System.Text.RegularExpressions;
using GentleHealersApi.Exceptions;
using GentleHealersApi.DTOs.SystemAdministrator;
using GentleHealersApi.Services.Interfaces;
using Microsoft.Data.SqlClient;
// Add the namespace of ISqlConnectionFactory here if it lives elsewhere

namespace GentleHealersApi.Services
{
    public class LocationAdminService : ILocationAdminService
    {
        // Dutch postal code: 4 digits (not starting with 0) + 2 letters, optional space
        private static readonly Regex PostalCodeRegex = new(@"^[1-9][0-9]{3}\s?[A-Za-z]{2}$", RegexOptions.Compiled);

        private readonly ISqlConnectionFactory _connectionFactory;

        public LocationAdminService(ISqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<List<LocationAdminDto>> GetAllAsync(int userId)
        {
            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);
            return await LoadLocationsAsync(connection, null, null);
        }

        public async Task<LocationAdminDto?> UpdateAsync(int userId, int locationId, UpdateLocationRequest request)
        {
            Validate(request);

            using var connection = await _connectionFactory.GetAuthenticatedConnectionAsync(userId);

            // Without Commit() the transaction is rolled back on dispose, so a failure leaves no partial update
            using var transaction = connection.BeginTransaction();

            const string updateLocationSql = @"
                UPDATE dbo.Location
                SET Name = @Name,
                    Street = @Street,
                    HouseNumber = @HouseNumber,
                    HouseNumberAddition = @HouseNumberAddition,
                    PostalCode = @PostalCode,
                    City = @City
                WHERE LocationId = @LocationId";

            using (var command = new SqlCommand(updateLocationSql, connection, transaction))
            {
                command.Parameters.Add("@Name", SqlDbType.NVarChar).Value = request.Name.Trim();
                command.Parameters.Add("@Street", SqlDbType.NVarChar).Value = request.Street.Trim();
                command.Parameters.Add("@HouseNumber", SqlDbType.Int).Value = request.HouseNumber;
                command.Parameters.Add("@HouseNumberAddition", SqlDbType.NVarChar).Value =
                    string.IsNullOrWhiteSpace(request.HouseNumberAddition)
                        ? DBNull.Value
                        : request.HouseNumberAddition.Trim();
                command.Parameters.Add("@PostalCode", SqlDbType.NVarChar).Value = request.PostalCode.Trim().ToUpperInvariant();
                command.Parameters.Add("@City", SqlDbType.NVarChar).Value = request.City.Trim();
                command.Parameters.Add("@LocationId", SqlDbType.Int).Value = locationId;

                int rowsAffected = await command.ExecuteNonQueryAsync();
                if (rowsAffected == 0)
                {
                    return null; // location does not exist, transaction rolls back
                }
            }

            // Upsert one row per weekday: try an update first, insert when the row does not exist yet
            const string upsertHoursSql = @"
                UPDATE dbo.LocationOpeningHours
                SET OpeningTime = @OpeningTime,
                    ClosingTime = @ClosingTime,
                    IsClosed = @IsClosed
                WHERE LocationId = @LocationId AND DayOfWeek = @DayOfWeek;

                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.LocationOpeningHours (LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed)
                    VALUES (@LocationId, @DayOfWeek, @OpeningTime, @ClosingTime, @IsClosed);";

            foreach (var day in request.OpeningHours)
            {
                using var command = new SqlCommand(upsertHoursSql, connection, transaction);
                command.Parameters.Add("@LocationId", SqlDbType.Int).Value = locationId;
                command.Parameters.Add("@DayOfWeek", SqlDbType.Int).Value = day.DayOfWeek;
                // Closed days never store times, so they cannot leak into the schedule
                command.Parameters.Add("@OpeningTime", SqlDbType.Time).Value =
                    day.IsClosed ? DBNull.Value : day.OpeningTime!.Value;
                command.Parameters.Add("@ClosingTime", SqlDbType.Time).Value =
                    day.IsClosed ? DBNull.Value : day.ClosingTime!.Value;
                command.Parameters.Add("@IsClosed", SqlDbType.Bit).Value = day.IsClosed;

                await command.ExecuteNonQueryAsync();
            }

            transaction.Commit();

            var updated = await LoadLocationsAsync(connection, locationId, null);
            return updated.Count > 0 ? updated[0] : null;
        }

        /// <summary>
        /// Loads locations with their opening hours. Pass a locationId to load a single location, or null for all.
        /// </summary>
        private static async Task<List<LocationAdminDto>> LoadLocationsAsync(
            SqlConnection connection, int? locationId, SqlTransaction? transaction)
        {
            // First load all opening hours, grouped by location
            var hoursByLocation = new Dictionary<int, List<OpeningHoursDto>>();

            const string hoursSql = @"
                SELECT LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed
                FROM dbo.LocationOpeningHours
                WHERE (@LocationId IS NULL OR LocationId = @LocationId)
                ORDER BY LocationId, DayOfWeek";

            using (var command = new SqlCommand(hoursSql, connection, transaction))
            {
                command.Parameters.Add("@LocationId", SqlDbType.Int).Value = (object?)locationId ?? DBNull.Value;

                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    int id = reader.GetInt32(0);
                    if (!hoursByLocation.ContainsKey(id))
                    {
                        hoursByLocation[id] = new List<OpeningHoursDto>();
                    }

                    hoursByLocation[id].Add(new OpeningHoursDto(
                        reader.GetInt32(1),
                        reader.IsDBNull(2) ? null : reader.GetTimeSpan(2),
                        reader.IsDBNull(3) ? null : reader.GetTimeSpan(3),
                        reader.GetBoolean(4)));
                }
            }

            // Then load the locations and attach their hours
            var locations = new List<LocationAdminDto>();

            const string locationSql = @"
                SELECT LocationId, Name, Street, HouseNumber, HouseNumberAddition, PostalCode, City
                FROM dbo.Location
                WHERE (@LocationId IS NULL OR LocationId = @LocationId)
                ORDER BY Name";

            using (var command = new SqlCommand(locationSql, connection, transaction))
            {
                command.Parameters.Add("@LocationId", SqlDbType.Int).Value = (object?)locationId ?? DBNull.Value;

                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    int id = reader.GetInt32(0);
                    var hours = hoursByLocation.TryGetValue(id, out var found)
                        ? found
                        : new List<OpeningHoursDto>();

                    locations.Add(new LocationAdminDto(
                        id,
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetInt32(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4),
                        reader.GetString(5),
                        reader.GetString(6),
                        hours));
                }
            }

            return locations;
        }

        private static void Validate(UpdateLocationRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Name) ||
                string.IsNullOrWhiteSpace(request.Street) ||
                string.IsNullOrWhiteSpace(request.City) ||
                request.HouseNumber < 1)
            {
                throw new LocationValidationException("Name, street, house number and city are required.");
            }

            if (!PostalCodeRegex.IsMatch(request.PostalCode?.Trim() ?? string.Empty))
            {
                throw new LocationValidationException("Invalid postal code.");
            }

            if (request.OpeningHours == null || request.OpeningHours.Count != 7)
            {
                throw new LocationValidationException("Opening hours must contain exactly one entry for each day 1-7.");
            }

            // Every weekday 1-7 must appear exactly once
            var seenDays = new HashSet<int>();
            foreach (var hours in request.OpeningHours)
            {
                if (hours.DayOfWeek < 1 || hours.DayOfWeek > 7 || !seenDays.Add(hours.DayOfWeek))
                {
                    throw new LocationValidationException("Opening hours must contain exactly one entry for each day 1-7.");
                }

                if (hours.IsClosed) continue;

                if (hours.OpeningTime == null || hours.ClosingTime == null || hours.ClosingTime <= hours.OpeningTime)
                {
                    throw new LocationValidationException("Open days need an opening time and a later closing time.");
                }
            }
        }
    }
}