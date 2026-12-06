using GentleHealersApi.Tests.PageObjects;
using Microsoft.Data.SqlClient;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Support.UI;

namespace GentleHealersApi.Tests;

public abstract class StorySeleniumTestBase
{
    private IWebDriver? browser;
    private Uri? site;
    private SqlConnectionStringBuilder? database;

    protected IWebDriver Browser => browser ?? throw new InvalidOperationException("The test browser is not running.");
    protected WebDriverWait Wait { get; private set; } = null!;
    public TestContext TestContext { get; set; } = null!;

    [TestInitialize]
    public void StartStoryBrowser()
    {
        var siteSetting = Environment.GetEnvironmentVariable("GH_STORY_SITE_URL");
        var sqlSetting = Environment.GetEnvironmentVariable("GH_STORY_SQL");
        if (string.IsNullOrWhiteSpace(siteSetting) || string.IsNullOrWhiteSpace(sqlSetting))
        {
            Assert.Inconclusive("Set GH_STORY_SITE_URL and GH_STORY_SQL for an isolated local story test run.");
            return;
        }

        if (!Uri.TryCreate(siteSetting, UriKind.Absolute, out site) ||
            !site.IsLoopback || site.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Story tests require a loopback web application.");

        database = new SqlConnectionStringBuilder(sqlSetting);
        if (database.DataSource != "127.0.0.1,14338" ||
            !database.InitialCatalog.StartsWith("TestGentleHealersStory", StringComparison.Ordinal) ||
            database.InitialCatalog == "TestGentleHealersStory")
            throw new InvalidOperationException("Story tests require a disposable TestGentleHealersStory database in the local test container.");

        var options = new ChromeOptions();
        options.AddArguments("--headless", "--window-size=1440,1000", "--disable-background-networking");
        var chrome = Environment.GetEnvironmentVariable("GH_STORY_CHROME_BINARY");
        if (!string.IsNullOrWhiteSpace(chrome))
            options.BinaryLocation = chrome;

        var driverFolder = Environment.GetEnvironmentVariable("GH_STORY_CHROMEDRIVER_DIR");
        var service = string.IsNullOrWhiteSpace(driverFolder)
            ? ChromeDriverService.CreateDefaultService()
            : ChromeDriverService.CreateDefaultService(driverFolder);
        browser = new ChromeDriver(service, options, TimeSpan.FromSeconds(25));
        Wait = new WebDriverWait(browser, TimeSpan.FromSeconds(5));
        Wait.IgnoreExceptionTypes(typeof(StaleElementReferenceException));
    }

    [TestCleanup]
    public void CloseStoryBrowser()
    {
        browser?.Dispose();
    }

    protected void Open(string path)
    {
        var target = new Uri(site!, path);
        if (target.GetLeftPart(UriPartial.Authority) != site!.GetLeftPart(UriPartial.Authority))
            throw new InvalidOperationException("Story tests may only navigate within the local application.");
        Browser.Navigate().GoToUrl(target);
    }

    protected void Login(string email, string password)
    {
        Open("/");
        ((IJavaScriptExecutor)Browser).ExecuteScript("window.localStorage.removeItem('token');");
        Open("/");
        var login = new LoginPage(Browser);
        login.Login(email, password);
        Assert.IsFalse(login.HasErrorMessage(), "The synthetic test user could not log in.");
    }

    protected SqlConnection OpenConnection()
    {
        var connection = new SqlConnection(database!.ConnectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    protected static bool PassesElfproef(string bsn) =>
        bsn.Take(8).Select((digit, index) => (digit - '0') * (9 - index)).Sum() % 11 == bsn[8] - '0';

    protected static string RandomSuffix() => Guid.NewGuid().ToString("N")[..8];
}
