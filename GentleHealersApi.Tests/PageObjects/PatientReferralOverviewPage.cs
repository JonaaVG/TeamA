using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace GentleHealersApi.Tests.PageObjects;

public sealed record DisplayedReferralRow(
    string CreatedAt,
    string Department,
    string Treatment,
    string ReferredBy,
    string ExpiresAt);

/// <summary>Page object for the patient's open referral overview.</summary>
public sealed class PatientReferralOverviewPage : BasePage
{
    private static readonly By Title = By.Id("page-title");
    // App.vue wraps routed pages in #main-content; this view itself has no <main> element.
    private static readonly By BodyRows = By.CssSelector("#main-content table tbody tr");
    private static readonly By EmptyMessage = By.CssSelector("#main-content table tbody [role='status']");
    private static readonly By ErrorMessage = By.CssSelector("#main-content table tbody [role='alert']");

    public PatientReferralOverviewPage(IWebDriver driver) : base(driver)
    {
    }

    public string WaitForTitle() => new WebDriverWait(Driver, TimeSpan.FromSeconds(15)).Until(driver =>
        driver.FindElements(Title).FirstOrDefault(element => element.Displayed)?.Text.Trim());

    public IReadOnlyList<DisplayedReferralRow> WaitForRows(int minimumCount = 1)
    {
        var wait = new WebDriverWait(Driver, TimeSpan.FromSeconds(15));
        wait.IgnoreExceptionTypes(typeof(StaleElementReferenceException));
        return wait.Until<IReadOnlyList<DisplayedReferralRow>>(driver =>
        {
            var rows = ReadRows(driver);
            return rows.Count >= minimumCount ? rows : null!;
        });
    }

    public string WaitForEmptyMessage() => new WebDriverWait(Driver, TimeSpan.FromSeconds(15)).Until(driver =>
        driver.FindElements(EmptyMessage).FirstOrDefault(element =>
            element.Displayed && element.Text.Contains("geen openstaande", StringComparison.OrdinalIgnoreCase))?.Text.Trim());

    public string WaitForErrorOrLoadedState()
    {
        var wait = new WebDriverWait(Driver, TimeSpan.FromSeconds(15));
        wait.IgnoreExceptionTypes(typeof(StaleElementReferenceException));
        return wait.Until(driver =>
        {
            var error = driver.FindElements(ErrorMessage).FirstOrDefault(element => element.Displayed);
            if (error is not null) return error.Text.Trim();

            // Return an empty value as soon as the page reached a valid non-error state. This makes
            // a missed request interception fail as an assertion instead of another Selenium timeout.
            if (ReadRows(driver).Count > 0) return string.Empty;
            bool emptyState = driver.FindElements(EmptyMessage).Any(element =>
                element.Displayed && element.Text.Contains("geen openstaande", StringComparison.OrdinalIgnoreCase));
            return emptyState ? string.Empty : null!;
        });
    }

    public IReadOnlyList<DisplayedReferralRow> ReadRows() => ReadRows(Driver);

    private static IReadOnlyList<DisplayedReferralRow> ReadRows(IWebDriver driver)
    {
        try
        {
            return driver.FindElements(BodyRows)
                .Where(row => row.Displayed)
                .Select(row => row.FindElements(By.TagName("td")))
                .Where(cells => cells.Count == 6)
                .Select(cells => new DisplayedReferralRow(
                    cells[0].Text.Trim(),
                    cells[1].Text.Trim(),
                    cells[2].Text.Trim(),
                    cells[3].Text.Trim(),
                    cells[4].Text.Trim()))
                .ToArray();
        }
        catch (StaleElementReferenceException)
        {
            // Vue can replace table rows between FindElements and reading their text while reloading.
            // The explicit wait will retry and fetch fresh elements on its next poll.
            return [];
        }
    }
}
