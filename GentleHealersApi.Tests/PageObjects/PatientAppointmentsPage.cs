using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace GentleHealersApi.Tests.PageObjects;

public sealed class PatientAppointmentsPage(IWebDriver driver) : BasePage(driver)
{
    private static readonly By PageTitle = By.CssSelector("main h1#page-title");
    private static readonly By AppointmentCards = By.CssSelector("#appointments-panel article");
    private static readonly By AppointmentPanel = By.Id("appointments-panel");
    private static readonly By LoadAlert = By.CssSelector("main [role='alert'] p");

    public string WaitForTitle() => CreateWait().Until(d =>
    {
        var title = d.FindElements(PageTitle).FirstOrDefault(e => e.Displayed);
        return title?.Text.Trim();
    }) ?? throw new WebDriverTimeoutException("De titel van het afsprakenoverzicht werd niet getoond.");

    public IReadOnlyList<string> WaitForCards(int expectedCount) => CreateWait().Until(d =>
    {
        var cards = d.FindElements(AppointmentCards).Where(e => e.Displayed).Select(e => e.Text).ToArray();
        return cards.Length == expectedCount ? cards : null;
    }) ?? throw new WebDriverTimeoutException($"Verwacht {expectedCount} afsprakenkaarten.");

    public IReadOnlyList<string> ReadVisibleCards() => Driver.FindElements(AppointmentCards)
        .Where(e => e.Displayed)
        .Select(e => e.Text)
        .ToArray();

    public void SelectTab(string label)
    {
        var tab = By.XPath($"//button[@role='tab' and contains(normalize-space(.), '{label}')]");
        CreateWait().Until(d => d.FindElements(tab).FirstOrDefault(e => e.Displayed))?.Click();
        CreateWait().Until(d => d.FindElements(tab).FirstOrDefault(e => e.Displayed)
            ?.GetDomAttribute("aria-selected") == "true");
    }

    public string WaitForEmptyMessage(string expectedMessage) => CreateWait().Until(d =>
    {
        var panel = d.FindElements(AppointmentPanel).FirstOrDefault(e => e.Displayed);
        var message = panel?.FindElements(By.TagName("p")).FirstOrDefault(e => e.Displayed)?.Text.Trim();
        return message == expectedMessage ? message : null;
    }) ?? throw new WebDriverTimeoutException($"De lege melding '{expectedMessage}' werd niet getoond.");

    public string WaitForLoadError() => CreateWait().Until(d =>
    {
        var alert = d.FindElements(LoadAlert).FirstOrDefault(e => e.Displayed);
        return string.IsNullOrWhiteSpace(alert?.Text) ? null : alert.Text.Trim();
    }) ?? throw new WebDriverTimeoutException("De foutmelding bij het laden van afspraken werd niet getoond.");

    public void ClickRetry() => CreateWait().Until(d => d.FindElements(By.XPath(
        "//main//button[normalize-space()='Opnieuw proberen']")).FirstOrDefault(e => e.Displayed))?.Click();
}
