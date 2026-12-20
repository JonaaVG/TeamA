using System.Data;
using System.Globalization;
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

namespace GentleHealersApi.Tests.US_11_1;

/// <summary>
/// Selenium acceptance tests for location details and weekly opening hours.
/// Test locations and accounts are retained in the local test database, matching the existing test-suite convention.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory("Selenium")]
public sealed class US_11_1_LocationOpeningHoursSeleniumTests : TestBase
{
    private static readonly TimeSpan WaitTime = TimeSpan.FromSeconds(15);

    private static IConfiguration Configuration => TestConfiguration.Configuration;
    private static string ConnectionString => Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException(
            "ConnectionStrings:DefaultConnection ontbreekt in appsettings.Testing.json of de omgevingsvariabelen.");

    private WebDriverWait Wait => new(_driver, WaitTime);

    [TestMethod]
    [TestCategory("AC-11.1.1")]
    [TestCategory("TC-11.1.1-01-Locatie-selecteren")]
    public void TC_11_1_1_01_AdminCanSelectLocationAndSeeAllWeekdays()
    {
        RequireLocalTestDatabase();
        _logger.Info("TC-11.1.1-01 gestart: beheerder selecteert een ziekenhuislocatie.");

        var administrator = CreateUser(RoleType.SystemAdministrator);
        var firstLocation = CreateLocation();
        var secondLocation = CreateLocation();

        _logger.Info($"Testlocaties aangemaakt: {firstLocation.Name} en {secondLocation.Name}.");
        LoginFresh(administrator);
        OpenLocationManagement();
        SelectLocation(secondLocation.Name);

        Assert.AreEqual(secondLocation.Name, Wait.Until(_ =>
            _driver.FindElement(By.Id("loc-name")).GetAttribute("value")));
        var dayNames = GetOpeningHoursRows()
            .Select(row => row.FindElement(By.TagName("span")).Text.Trim())
            .ToArray();
        CollectionAssert.AreEqual(
            new[] { "Maandag", "Dinsdag", "Woensdag", "Donderdag", "Vrijdag", "Zaterdag", "Zondag" },
            dayNames,
            "De openingstijden moeten voor alle zeven weekdagen zichtbaar zijn.");

        _logger.Info("Controle geslaagd: de geselecteerde locatie en alle zeven weekdagen worden getoond.");
    }

    [TestMethod]
    [TestCategory("AC-11.1.2")]
    [TestCategory("AC-11.1.3")]
    [TestCategory("AC-11.1.4")]
    [TestCategory("TC-11.1.2-01-Locatie-en-openingstijden-opslaan")]
    public void TC_11_1_2_01_AdminCanUpdateOpeningHours()
    {
        RequireLocalTestDatabase();
        _logger.Info("TC-11.1.2-01 gestart: beheerder wijzigt locatiegegevens en openingstijden.");

        var administrator = CreateUser(RoleType.SystemAdministrator);
        var location = CreateLocation();
        LoginFresh(administrator);
        OpenLocationManagement();
        SelectLocation(location.Name);

        var monday = GetDayRow("Maandag");
        SetDayClosed(monday, isClosed: false);
        SetDayTimes(monday, "10:00", "18:00");
        SetDayClosed(GetDayRow("Zondag"), isClosed: true);

        _logger.Info("Aangepaste openingstijden ingevuld; wijzigingen worden opgeslagen.");
        SaveChanges();

        var savedLocation = ReadLocation(location.LocationId);
        Assert.AreEqual(location.Name, savedLocation.Name, "Het opslaan van openingstijden mag de locatienaam niet wijzigen.");

        var savedHours = ReadOpeningHours(location.LocationId);
        Assert.AreEqual(TimeSpan.FromHours(10), savedHours[1].OpeningTime);
        Assert.AreEqual(TimeSpan.FromHours(18), savedHours[1].ClosingTime);
        Assert.IsTrue(savedHours[7].IsClosed, "Zondag hoort als gesloten opgeslagen te zijn.");
        Assert.IsNull(savedHours[7].OpeningTime);
        Assert.IsNull(savedHours[7].ClosingTime);

        _logger.Info("Controle geslaagd: de gewijzigde openingstijden zijn opgeslagen.");
    }

    [TestMethod]
    [TestCategory("AC-11.1.4")]
    [TestCategory("TC-11.1.4-01-Ongeldige-tijden-weigeren")]
    public void TC_11_1_4_01_EndTimeBeforeStartTimeIsRejected()
    {
        RequireLocalTestDatabase();
        _logger.Info("TC-11.1.4-01 gestart: ongeldige openingstijden moeten worden geweigerd.");

        var administrator = CreateUser(RoleType.SystemAdministrator);
        var location = CreateLocation();
        var originalMonday = ReadOpeningHours(location.LocationId)[1];

        LoginFresh(administrator);
        OpenLocationManagement();
        SelectLocation(location.Name);
        SetDayTimes(GetDayRow("Maandag"), "18:00", "09:00");
        _logger.Info("Ongeldige maandaguren 18:00-09:00 ingevuld.");
        _driver.FindElement(By.CssSelector("form button[type='submit']")).Click();

        var validationMessage = Wait.Until(driver => driver.FindElements(By.CssSelector("form .form-error"))
            .FirstOrDefault(element => element.Displayed)?.Text);
        Assert.IsTrue(validationMessage is not null &&
            validationMessage.Contains("sluitingstijd moet na de openingstijd", StringComparison.OrdinalIgnoreCase),
            $"De verwachte validatiemelding ontbreekt. Getoond: {validationMessage}");

        var storedMonday = ReadOpeningHours(location.LocationId)[1];
        Assert.AreEqual(originalMonday.OpeningTime, storedMonday.OpeningTime);
        Assert.AreEqual(originalMonday.ClosingTime, storedMonday.ClosingTime);
        _logger.Info("Controle geslaagd: ongeldige tijden zijn niet opgeslagen en de foutmelding is zichtbaar.");
    }

    [TestMethod]
    [TestCategory("AC-11.1.5")]
    [TestCategory("TC-11.1.5-01-Bestaande-en-ontbrekende-dagrecords")]
    public void TC_11_1_5_01_ExistingRowsAreUpdatedAndMissingRowsAreAddedWithoutDeletingRows()
    {
        RequireLocalTestDatabase();
        _logger.Info("TC-11.1.5-01 gestart: bestaande en ontbrekende dagrecords worden gecontroleerd.");

        var administrator = CreateUser(RoleType.SystemAdministrator);
        var location = CreateLocation(openingHoursRowCount: 6);
        var before = ReadOpeningHours(location.LocationId);
        Assert.AreEqual(6, before.Count, "De testlocatie moet vóór opslaan zes dagrecords hebben.");

        LoginFresh(administrator);
        OpenLocationManagement();
        SelectLocation(location.Name);
        SetDayTimes(GetDayRow("Maandag"), "10:00", "17:00");
        _logger.Info("Maandag aangepast; de pagina verstuurt alle zeven weekdagen bij het opslaan.");
        SaveChanges();

        var after = ReadOpeningHours(location.LocationId);
        Assert.AreEqual(7, after.Count, "Na opslaan hoort ook het ontbrekende zondagrecord te bestaan.");
        Assert.IsTrue(before.Keys.All(after.ContainsKey), "Bestaande dagrecords mogen niet zijn verwijderd.");
        Assert.AreEqual(TimeSpan.FromHours(10), after[1].OpeningTime);
        Assert.AreEqual(TimeSpan.FromHours(17), after[1].ClosingTime);
        Assert.IsTrue(after[7].IsClosed, "Het ontbrekende record voor zondag hoort als gesloten te zijn aangemaakt.");

        _logger.Info("Controle geslaagd: bestaande records zijn behouden en bijgewerkt; het ontbrekende record is toegevoegd.");
    }

    [TestMethod]
    [TestCategory("AC-11.1.6")]
    [TestCategory("TC-11.1.6-01-Tijdsloten-volgen-nieuwe-openingstijden")]
    public void TC_11_1_6_01_NewAppointmentSlotsUseSavedOpeningHours()
    {
        RequireLocalTestDatabase();
        _logger.Info("TC-11.1.6-01 gestart: nieuw getoonde tijdsloten volgen de opgeslagen openingstijden.");

        var administrator = CreateUser(RoleType.SystemAdministrator);
        var scheduleFactory = new AppointmentSchedulingScenarioFactory(ConnectionString);
        var scenario = scheduleFactory.Create(
            specialistCount: 1,
            openingHours: new Dictionary<int, (TimeSpan Open, TimeSpan Close)>
            {
                [1] = (TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
            });
        string locationName = ReadLocation(scenario.LocationId).Name;

        LoginFresh(administrator);
        OpenLocationManagement();
        SelectLocation(locationName);
        SetDayTimes(GetDayRow("Maandag"), "10:00", "11:00");
        _logger.Info($"Openingstijden van {locationName} gewijzigd naar maandag 10:00-11:00.");
        SaveChanges();

        var storedMonday = ReadOpeningHours(scenario.LocationId)[1];
        Assert.AreEqual(TimeSpan.FromHours(10), storedMonday.OpeningTime);
        Assert.AreEqual(TimeSpan.FromHours(11), storedMonday.ClosingTime);

        LoginFresh(scenario.PatientAccount);
        _logger.Info("Beschikbare tijdsloten voor de testlocatie ophalen via de locatiebewuste afspraak-API.");
        var slotsResponse = RequestApiResponse(
            $"/api/patient/referral-treatments/{scenario.ReferralTreatmentId}/slots");
        Assert.AreEqual(200, slotsResponse.Status,
            $"De afspraken-API moet beschikbare tijdsloten retourneren. Antwoord: {slotsResponse.Body}");

        using var slotsDocument = JsonDocument.Parse(slotsResponse.Body);
        var bookableMonday = AppointmentSchedulingTestDates.NextBookableMonday();
        var locationSlots = slotsDocument.RootElement.EnumerateArray()
            .Where(slot => slot.GetProperty("locationId").GetInt32() == scenario.LocationId)
            .Select(slot => DateTime.Parse(
                slot.GetProperty("startTime").GetString()!, CultureInfo.InvariantCulture))
            .ToArray();
        var mondaySlots = locationSlots
            .Where(slot => DateOnly.FromDateTime(slot) == bookableMonday)
            .Select(TimeOnly.FromDateTime)
            .OrderBy(time => time)
            .ToArray();

        CollectionAssert.AreEqual(
            new[] { new TimeOnly(10, 0), new TimeOnly(10, 15), new TimeOnly(10, 30) },
            mondaySlots,
            "Na het opslaan horen alleen tijdsloten tussen 10:00 en 11:00 beschikbaar te zijn.");
        Assert.IsTrue(locationSlots.All(slot => slot.DayOfWeek == DayOfWeek.Monday),
            "Dagen waarop de testlocatie gesloten is mogen geen beschikbare tijdsloten opleveren.");

        _logger.Info("Controle geslaagd: de locatiebewuste afspraak-API gebruikt de zojuist opgeslagen openingstijden.");
    }

    [TestMethod]
    [TestCategory("AC-11.1.7")]
    [TestCategory("TC-11.1.7-01-Alleen-systeembeheerder-toegang")]
    public void TC_11_1_7_01_OtherRolesDoNotSeeOrAccessLocationSettings()
    {
        RequireLocalTestDatabase();
        _logger.Info("TC-11.1.7-01 gestart: toegangsrechten voor niet-systeembeheerders worden gecontroleerd.");

        var location = CreateLocation();
        var roles = new[]
        {
            RoleType.Patient,
            RoleType.Specialist,
            RoleType.GeneralPractitioner,
            RoleType.Nurse,
            RoleType.AdministrativeStaff,
            RoleType.HealthInsurer,
        };

        foreach (var role in roles)
        {
            var user = CreateUser(role);
            _logger.Info($"Toegang testen voor rol {role}.");
            LoginFresh(user);

            _driver.FindElement(By.CssSelector(".menu-trigger")).Click();
            Wait.Until(driver => driver.FindElement(By.Id("navigation-drawer")).Displayed);
            Assert.IsFalse(_driver.FindElements(By.CssSelector("#navigation-drawer a[href='/admin/locaties']"))
                    .Any(element => element.Displayed),
                $"De rol {role} mag Locatiebeheer niet in het menu zien.");

            _driver.Navigate().GoToUrl($"{BaseUrl}/admin/locaties");
            Wait.Until(driver => driver.Url.Contains("/access-denied", StringComparison.OrdinalIgnoreCase));

            var getStatus = RequestApi("GET", "/api/admin/locations");
            var putStatus = RequestApi("PUT", $"/api/admin/locations/{location.LocationId}", "{}");
            Assert.AreEqual(403, getStatus, $"GET /api/admin/locations moet rol {role} weigeren.");
            Assert.AreEqual(403, putStatus, $"PUT /api/admin/locations moet rol {role} weigeren.");

            _logger.Info($"Controle geslaagd voor rol {role}: menu, pagina en API zijn afgeschermd.");
        }
    }

    [TestMethod]
    [TestCategory("AC-11.1.7")]
    [TestCategory("TC-11.1.7-02-Niet-ingelogd")]
    public void TC_11_1_7_02_UnauthenticatedUserCannotOpenLocationSettings()
    {
        _logger.Info("TC-11.1.7-02 gestart: toegang zonder login wordt gecontroleerd.");

        _driver.Navigate().GoToUrl($"{BaseUrl}/admin/locaties");
        Wait.Until(driver => driver.Url.Contains("/login", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(_driver.PageSource.Contains("Openingstijden", StringComparison.OrdinalIgnoreCase));

        var getStatus = RequestApi("GET", "/api/admin/locations");
        Assert.AreEqual(401, getStatus, "De locaties-API moet een gebruiker zonder login weigeren.");
        _logger.Info("Controle geslaagd: zonder login worden pagina en API geweigerd.");
    }

    private void RequireLocalTestDatabase()
    {
        var connection = new SqlConnectionStringBuilder(ConnectionString);
        string host = connection.DataSource.Split(',')[0]
            .Replace("tcp:", "", StringComparison.OrdinalIgnoreCase);
        if (!connection.InitialCatalog.Equals("TestGentleHealers", StringComparison.OrdinalIgnoreCase) ||
            host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
        {
            Assert.Inconclusive(
                "Deze Selenium-tests maken blijvende testrecords aan. Gebruik de lokale database TestGentleHealers.");
        }
    }

    private static TestUserAccount CreateUser(RoleType role)
    {
        var seeder = new RoleSeeder(ConnectionString);
        seeder.EnsureAllRolesExist();
        return new TestUserFactory(ConnectionString)
            .CreateUser(role, $"us111_{role.ToString().ToLowerInvariant()}");
    }

    private static TestLocation CreateLocation(int openingHoursRowCount = 7)
    {
        if (openingHoursRowCount is < 0 or > 7)
            throw new ArgumentOutOfRangeException(nameof(openingHoursRowCount));

        string name = $"US 11.1 Testlocatie {Guid.NewGuid():N}"[..30];
        int locationId;
        using (var connection = new SqlConnection(ConnectionString))
        {
            connection.Open();
            using (var command = new SqlCommand("""
                INSERT INTO dbo.Location (Name, Street, HouseNumber, HouseNumberAddition, PostalCode, City)
                OUTPUT INSERTED.LocationId
                VALUES (@Name, N'Teststraat', 10, NULL, N'1234AB', N'Best');
                """, connection))
            {
                command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = name;
                locationId = Convert.ToInt32(command.ExecuteScalar());
            }

            for (int day = 1; day <= openingHoursRowCount; day++)
            {
                bool isClosed = day > 5;
                using var command = new SqlCommand("""
                    INSERT INTO dbo.LocationOpeningHours
                        (LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed)
                    VALUES (@LocationId, @DayOfWeek, @OpeningTime, @ClosingTime, @IsClosed);
                    """, connection);
                command.Parameters.Add("@LocationId", SqlDbType.Int).Value = locationId;
                command.Parameters.Add("@DayOfWeek", SqlDbType.Int).Value = day;
                command.Parameters.Add("@OpeningTime", SqlDbType.Time).Value = isClosed
                    ? DBNull.Value
                    : TimeSpan.FromHours(9);
                command.Parameters.Add("@ClosingTime", SqlDbType.Time).Value = isClosed
                    ? DBNull.Value
                    : TimeSpan.FromHours(17);
                command.Parameters.Add("@IsClosed", SqlDbType.Bit).Value = isClosed;
                command.ExecuteNonQuery();
            }
        }

        return new TestLocation(locationId, name);
    }

    private static TestLocation ReadLocation(int locationId)
    {
        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        using var command = new SqlCommand("""
            SELECT Name, Street, HouseNumber, PostalCode, City
            FROM dbo.Location
            WHERE LocationId = @LocationId;
            """, connection);
        command.Parameters.Add("@LocationId", SqlDbType.Int).Value = locationId;
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new AssertFailedException($"Testlocatie {locationId} ontbreekt.");
        return new TestLocation(
            locationId,
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetString(4));
    }

    private static Dictionary<int, TestOpeningHours> ReadOpeningHours(int locationId)
    {
        var result = new Dictionary<int, TestOpeningHours>();
        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        using var command = new SqlCommand("""
            SELECT DayOfWeek, OpeningTime, ClosingTime, IsClosed
            FROM dbo.LocationOpeningHours
            WHERE LocationId = @LocationId
            ORDER BY DayOfWeek;
            """, connection);
        command.Parameters.Add("@LocationId", SqlDbType.Int).Value = locationId;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            int day = reader.GetInt32(0);
            result[day] = new TestOpeningHours(
                reader.IsDBNull(1) ? null : reader.GetTimeSpan(1),
                reader.IsDBNull(2) ? null : reader.GetTimeSpan(2),
                reader.GetBoolean(3));
        }
        return result;
    }

    private void LoginFresh(TestUserAccount user)
    {
        ((IJavaScriptExecutor)_driver).ExecuteScript("window.localStorage.clear();");
        _driver.Navigate().GoToUrl($"{BaseUrl}/login");
        _logger.Info($"Inloggen als testgebruiker met rol {user.Role}.");
        var loginPage = new LoginPage(_driver);
        loginPage.Login(user.Email, user.Password);
        Assert.IsFalse(loginPage.HasErrorMessage(), loginPage.GetErrorMessage());
        Wait.Until(driver => !string.IsNullOrWhiteSpace(
            (string?)((IJavaScriptExecutor)driver).ExecuteScript("return localStorage.getItem('token');")));
        _logger.Info($"Ingelogd als {user.Role}.");
    }

    private void OpenLocationManagement()
    {
        _logger.Info("Locatiebeheer openen via het systeembeheerdersmenu.");
        Wait.Until(driver => driver.FindElements(By.CssSelector(".menu-trigger"))
            .FirstOrDefault(element => element.Displayed)).Click();
        Wait.Until(driver => driver.FindElement(By.Id("navigation-drawer")).Displayed);

        var locationsGroup = Wait.Until(driver => driver
            .FindElements(By.CssSelector("#navigation-drawer details.nav-menu-group"))
            .FirstOrDefault(group => group.FindElements(By.TagName("summary"))
                .Any(summary => summary.Text.Trim() == "Locaties")));
        if (locationsGroup.GetDomAttribute("open") is null)
        {
            _logger.Info("Menuonderdeel Locaties uitklappen.");
            locationsGroup.FindElement(By.TagName("summary")).Click();
        }

        var link = Wait.Until(driver => driver.FindElements(By.CssSelector("#navigation-drawer a[href='/admin/locaties']"))
            .FirstOrDefault(element => element.Displayed));
        link.Click();
        Wait.Until(driver => new Uri(driver.Url).AbsolutePath.Equals(
            "/admin/locaties", StringComparison.OrdinalIgnoreCase));
        Assert.AreEqual("Locatiebeheer", Wait.Until(driver => driver.FindElement(By.TagName("h1")).Text.Trim()));
        Wait.Until(driver => driver.FindElements(By.CssSelector("nav[aria-label='Locaties'] button")).Any());
    }

    private void SelectLocation(string locationName)
    {
        var locationButton = Wait.Until(driver => driver
            .FindElements(By.CssSelector("nav[aria-label='Locaties'] button"))
            .FirstOrDefault(button => button.Text.Contains(locationName, StringComparison.Ordinal)));
        _logger.Info($"Locatie selecteren: {locationName}.");
        locationButton.Click();
        Wait.Until(driver => driver.FindElement(By.Id("loc-name")).GetAttribute("value") == locationName);
    }

    private IReadOnlyList<IWebElement> GetOpeningHoursRows()
    {
        var fieldset = Wait.Until(driver => driver.FindElements(By.TagName("fieldset"))
            .FirstOrDefault(element => element.FindElements(By.TagName("legend"))
                .Any(legend => legend.Text.Trim() == "Openingstijden")));
        return fieldset.FindElements(By.TagName("li"));
    }

    private IWebElement GetDayRow(string dayName) => GetOpeningHoursRows()
        .Single(row => row.FindElement(By.TagName("span")).Text.Trim() == dayName);

    private void SetDayClosed(IWebElement row, bool isClosed)
    {
        var checkbox = row.FindElement(By.CssSelector("input[type='checkbox']"));
        if (checkbox.Selected != isClosed) checkbox.Click();
    }

    private void SetDayTimes(IWebElement row, string openingTime, string closingTime)
    {
        SetDayClosed(row, isClosed: false);
        var timeInputs = row.FindElements(By.CssSelector("input[type='time']"));
        Assert.AreEqual(2, timeInputs.Count, "Een open dag moet een begin- en eindtijdveld tonen.");
        SetTime(timeInputs[0], openingTime);
        SetTime(timeInputs[1], closingTime);
    }

    private void SetTime(IWebElement input, string value)
    {
        ((IJavaScriptExecutor)_driver).ExecuteScript("""
            const input = arguments[0];
            const value = arguments[1];
            const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
            setter.call(input, value);
            input.dispatchEvent(new Event('input', { bubbles: true }));
            input.dispatchEvent(new Event('change', { bubbles: true }));
            """, input, value);
    }

    private void SaveChanges()
    {
        var save = _driver.FindElement(By.CssSelector("form button[type='submit']"));
        Assert.IsTrue(save.Enabled, "De knop Opslaan hoort actief te zijn na een wijziging.");
        save.Click();
        var result = Wait.Until(driver => driver.FindElements(By.CssSelector("form p[aria-live] span"))
            .FirstOrDefault(element => element.Displayed &&
                (element.Text.Contains("opgeslagen", StringComparison.OrdinalIgnoreCase) ||
                 element.Text.Contains("mislukt", StringComparison.OrdinalIgnoreCase)))?.Text.Trim());
        Assert.IsTrue(result!.Contains("opgeslagen", StringComparison.OrdinalIgnoreCase),
            $"Locatiebeheer bevestigde het opslaan niet. Bericht op de pagina: '{result}'. " +
            $"Formuliervalidatie: {string.Join(" | ", _driver.FindElements(By.CssSelector("form .form-error"))
                .Where(element => element.Displayed).Select(element => element.Text.Trim()))}");
        _logger.Info("De pagina meldt dat de wijzigingen zijn opgeslagen.");
    }

    private int RequestApi(string method, string path, string body = "")
    {
        const string script = """
            const done = arguments[arguments.length - 1];
            const method = arguments[0];
            const path = arguments[1];
            const body = arguments[2];
            const token = localStorage.getItem('token');
            const headers = { 'Content-Type': 'application/json' };
            if (token) headers.Authorization = `Bearer ${token}`;
            fetch(path, {
              method,
              headers,
              ...(body && method !== 'GET' ? { body } : {})
            }).then(response => done(response.status)).catch(() => done(0));
            """;
        var result = ((IJavaScriptExecutor)_driver).ExecuteAsyncScript(script, method, path, body);
        return Convert.ToInt32(result);
    }

    private (int Status, string Body) RequestApiResponse(string path)
    {
        const string script = """
            const done = arguments[arguments.length - 1];
            const path = arguments[0];
            const token = localStorage.getItem('token');
            const headers = token ? { Authorization: `Bearer ${token}` } : {};
            fetch(path, { headers })
              .then(async response => done(JSON.stringify({ status: response.status, body: await response.text() })))
              .catch(error => done(JSON.stringify({ status: 0, body: String(error) })));
            """;
        var raw = ((IJavaScriptExecutor)_driver).ExecuteAsyncScript(script, path)?.ToString()
            ?? throw new InvalidOperationException("De afspraken-API gaf geen antwoord terug.");
        using var document = JsonDocument.Parse(raw);
        var result = document.RootElement;
        return (result.GetProperty("status").GetInt32(), result.GetProperty("body").GetString() ?? string.Empty);
    }

    private sealed record TestLocation(
        int LocationId,
        string Name,
        string Street = "",
        int HouseNumber = 0,
        string PostalCode = "",
        string City = "");

    private sealed record TestOpeningHours(TimeSpan? OpeningTime, TimeSpan? ClosingTime, bool IsClosed);
}
