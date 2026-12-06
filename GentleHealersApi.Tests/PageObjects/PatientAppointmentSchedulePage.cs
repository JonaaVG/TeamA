using System.Globalization;
using GentleHealersApi.Tests.TestData;
using OpenQA.Selenium;

namespace GentleHealersApi.Tests.PageObjects;

public sealed record DisplayedScheduleSlot(DateOnly Date, TimeOnly StartTime);

/// <summary>Page object for the patient specialist and weekly slot selection screen.</summary>
public sealed class PatientAppointmentSchedulePage : BasePage
{
    private static readonly By Title = By.Id("page-title");
    private static readonly By SpecialistSelect = By.Id("specialist");
    private static readonly By DayColumns = By.CssSelector("section[aria-labelledby^='day-']");
    private static readonly By SlotOptions = By.CssSelector("button[role='option']");
    private static readonly By ScheduleError = By.CssSelector("#schedule-heading ~ p[role='alert']");
    private static readonly By StatusMessages = By.CssSelector("main p[role='status']");
    private static readonly By WeekLabel = By.CssSelector("nav[aria-label='Weekselectie'] span");
    private static readonly By NextWeekButton = By.CssSelector("button[aria-label='Volgende week bekijken']");

    public PatientAppointmentSchedulePage(IWebDriver driver) : base(driver)
    {
    }

    public string WaitForTitle() => CreateWait().Until(driver =>
        driver.FindElements(Title).FirstOrDefault(element => element.Displayed)?.Text.Trim());

    public IReadOnlyList<(string Id, string Name)> WaitForSpecialists()
    {
        CreateWait().Until(driver =>
            driver.FindElements(SpecialistSelect).Any(element => element.Displayed) ||
            HasVisibleText(driver, "Er zijn geen specialisten beschikbaar voor deze behandeling."));

        var select = Driver.FindElements(SpecialistSelect).FirstOrDefault(element => element.Displayed);
        if (select is null) return [];

        return select.FindElements(By.TagName("option"))
            // Exclude the disabled "Kies een specialist" placeholder; Vue may expose its
            // null value as the literal string "null" through WebDriver.
            .Where(option => option.Enabled && !string.IsNullOrWhiteSpace(option.GetDomProperty("value")))
            .Select(option => (option.GetDomProperty("value")!, option.Text.Trim()))
            .ToArray();
    }

    public bool HasNoSpecialistsMessage() =>
        HasVisibleText(Driver, "Er zijn geen specialisten beschikbaar voor deze behandeling.");

    public void SelectSpecialist(string specialistId)
    {
        var select = CreateWait().Until(driver => driver.FindElements(SpecialistSelect)
            .FirstOrDefault(element => element.Displayed && element.Enabled));
        select.FindElements(By.TagName("option"))
            .Single(option => option.GetDomProperty("value") == specialistId)
            .Click();
        CreateWait().Until(driver =>
            driver.FindElement(SpecialistSelect).GetDomProperty("value") == specialistId);
        WaitForScheduleSettled();
    }

    public string SelectedSpecialistId() =>
        Driver.FindElement(SpecialistSelect).GetDomProperty("value") ?? string.Empty;

    public IReadOnlyList<DisplayedScheduleSlot> WaitForSlots()
    {
        WaitForScheduleSettled();
        return ReadSlots();
    }

    public IReadOnlyList<DisplayedScheduleSlot> ReadSlots()
    {
        var result = new List<DisplayedScheduleSlot>();
        foreach (var day in Driver.FindElements(DayColumns).Where(element => element.Displayed))
        {
            var labelledBy = day.GetDomAttribute("aria-labelledby") ?? string.Empty;
            if (!labelledBy.StartsWith("day-", StringComparison.Ordinal)) continue;

            var dateText = labelledBy[4..];
            if (!DateOnly.TryParseExact(dateText[..Math.Min(dateText.Length, 10)], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
            {
                continue;
            }

            foreach (var option in day.FindElements(SlotOptions).Where(element => element.Displayed))
            {
                if (TimeOnly.TryParse(option.Text.Trim(), CultureInfo.GetCultureInfo("nl-NL"),
                        DateTimeStyles.None, out var start))
                {
                    result.Add(new DisplayedScheduleSlot(date, start));
                }
            }
        }

        return result;
    }

    public IReadOnlyList<DateOnly> ReadOpenDays()
    {
        return Driver.FindElements(DayColumns).Where(element => element.Displayed)
            .Select(element => element.GetDomAttribute("aria-labelledby") ?? string.Empty)
            .Where(value => value.StartsWith("day-", StringComparison.Ordinal))
            .Select(value => DateOnly.TryParseExact(value[4..Math.Min(value.Length, 14)], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) ? date : (DateOnly?)null)
            .Where(date => date.HasValue)
            .Select(date => date!.Value)
            .ToArray();
    }

    public IReadOnlyList<string> ReadNoTimesMessages() => Driver
        .FindElements(By.CssSelector("section[aria-labelledby^='day-'] p"))
        .Where(element => element.Displayed)
        .Select(element => element.Text.Trim())
        .Where(text => !string.IsNullOrWhiteSpace(text))
        .ToArray();

    public void SelectSlot(DateOnly date, TimeOnly startTime)
    {
        var day = CreateWait().Until(driver => FindDayColumn(driver, date));
        var options = day.FindElements(By.CssSelector("button[role='option']"));
        int targetIndex = options.ToList().FindIndex(button =>
            button.Text.Trim() == startTime.ToString("HH:mm", CultureInfo.InvariantCulture));
        if (targetIndex < 0)
            throw new NoSuchElementException($"Tijdslot {date:yyyy-MM-dd} {startTime:HH:mm} staat niet in het weekschema.");

        // Use the listbox keyboard controls. The development toolbar can overlay the lower
        // corner of the page and intercept pointer clicks on a slot.
        options[0].SendKeys(targetIndex == 0 ? Keys.Enter : Keys.ArrowDown);
        for (int index = 1; index < targetIndex; index++)
            Driver.SwitchTo().ActiveElement().SendKeys(Keys.ArrowDown);

        Driver.SwitchTo().ActiveElement().SendKeys(Keys.Enter);
        CreateWait().Until(driver =>
        {
            var currentDay = FindDayColumn(driver, date);
            var currentOptions = currentDay?.FindElements(By.CssSelector("button[role='option']"));
            return currentOptions is not null && currentOptions.Count > targetIndex &&
                   currentOptions[targetIndex].GetDomAttribute("aria-selected") == "true";
        });
    }

    private static IWebElement? FindDayColumn(IWebDriver driver, DateOnly date) =>
        driver.FindElements(DayColumns).FirstOrDefault(element => element.Displayed &&
            TryReadDayDate(element.GetDomAttribute("aria-labelledby"), out var dayDate) && dayDate == date);

    private static bool TryReadDayDate(string? labelledBy, out DateOnly date)
    {
        date = default;
        if (labelledBy is null || !labelledBy.StartsWith("day-", StringComparison.Ordinal)) return false;

        var dateText = labelledBy[4..];
        return dateText.Length >= 10 && DateOnly.TryParseExact(
            dateText[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    public void SubmitBookingAndAcceptPrivacy()
    {
        Driver.FindElement(By.CssSelector("button[aria-label^='Inplannen:']")).Click();
        var confirmation = CreateWait().Until(driver => driver.FindElements(By.CssSelector("[role='dialog'] button"))
            .FirstOrDefault(button => button.Displayed && button.Text.Trim() == "Akkoord en afspraak inplannen"));
        confirmation.Click();
    }

    public string WaitForSubmitError(string expectedMessage) => CreateWait().Until(driver =>
        driver.FindElements(By.CssSelector("main p[role='alert']"))
            .FirstOrDefault(element => element.Displayed && element.Text.Contains(expectedMessage, StringComparison.Ordinal))
            ?.Text.Trim());

    public void ClickPlanWithoutSelectingSlot() =>
        Driver.FindElement(By.CssSelector("button[aria-label^='Inplannen']")).Click();

    public string WaitForClosedWeekMessage() => CreateWait().Until(driver =>
        driver.FindElements(StatusMessages).FirstOrDefault(element => element.Displayed &&
            element.Text.Contains("De locatie is deze week gesloten.", StringComparison.Ordinal))?.Text.Trim());

    public string WaitForScheduleError(string expectedMessage) => CreateWait().Until(driver =>
        driver.FindElements(ScheduleError).FirstOrDefault(element => element.Displayed &&
            element.Text.Contains(expectedMessage, StringComparison.Ordinal))?.Text.Trim());

    public string ReadAvailabilityHeading() =>
        Driver.FindElements(By.Id("schedule-heading")).FirstOrDefault(element => element.Displayed)?.Text.Trim() ?? string.Empty;

    public string ReadDurationSummary() =>
        Driver.FindElements(By.Id("referral-summary")).FirstOrDefault(element => element.Displayed)?.Text ?? string.Empty;

    public string ReadSelectedSlotSummary() => CreateWait().Until(driver =>
        driver.FindElements(By.CssSelector("main p.mt-6.text-sm.font-semibold"))
            .FirstOrDefault(element => element.Displayed && element.Text.StartsWith("Geselecteerd:", StringComparison.Ordinal))
            ?.Text.Trim());

    public void OpenPrivacyConfirmation() =>
        Driver.FindElement(By.CssSelector("button[aria-label^='Inplannen:']")).Click();

    public string ReadPrivacyDialogText() => CreateWait().Until(driver =>
        driver.FindElements(By.CssSelector("[role='dialog']"))
            .FirstOrDefault(dialog => dialog.Displayed)?.Text.Trim());

    public void ConfirmPrivacyConfirmation()
    {
        var confirmation = CreateWait().Until(driver => driver.FindElements(By.CssSelector("[role='dialog'] button"))
            .FirstOrDefault(button => button.Displayed && button.Text.Trim() == "Akkoord en afspraak inplannen"));
        confirmation.Click();
    }

    public void CancelPrivacyConfirmation()
    {
        var cancel = CreateWait().Until(driver => driver.FindElements(By.CssSelector("[role='dialog'] button"))
            .FirstOrDefault(button => button.Displayed &&
                button.GetDomAttribute("aria-label") == "Annuleren, de afspraak wordt niet ingepland"));
        cancel.Click();
        CreateWait().Until(driver => !driver.FindElements(By.CssSelector("[role='dialog']"))
            .Any(dialog => dialog.Displayed));
    }

    public void AdvanceToNextWeek()
    {
        var previousLabel = Driver.FindElement(WeekLabel).Text;
        Driver.FindElement(NextWeekButton).Click();
        CreateWait().Until(driver => driver.FindElements(WeekLabel).Any(element =>
            element.Displayed && element.Text != previousLabel));
        WaitForScheduleSettled();
    }

    public void AdvanceFromCurrentWeekTo(DateOnly date)
    {
        var browserDate = ((IJavaScriptExecutor)Driver).ExecuteScript(
            "return new Date().toLocaleDateString('sv-SE');") as string
            ?? throw new InvalidOperationException("De browserdatum kon niet worden uitgelezen.");
        var currentMonday = AppointmentSchedulingTestDates.MondayOf(
            DateOnly.ParseExact(browserDate, "yyyy-MM-dd", CultureInfo.InvariantCulture));
        var targetMonday = AppointmentSchedulingTestDates.MondayOf(date);
        for (var monday = currentMonday; monday < targetMonday; monday = monday.AddDays(7))
            AdvanceToNextWeek();
    }

    private void WaitForScheduleSettled()
    {
        CreateWait().Until(driver =>
        {
            if (driver.FindElements(ScheduleError).Any(element => element.Displayed)) return true;

            var days = driver.FindElements(DayColumns).Where(element => element.Displayed).ToArray();
            if (days.Length > 0)
            {
                var grid = days[0].FindElement(By.XPath("./ancestor::div[@aria-busy][1]"));
                return grid.GetDomAttribute("aria-busy") != "true";
            }

            return HasVisibleText(driver, "Er zijn geen specialisten beschikbaar voor deze behandeling.") ||
                   HasVisibleText(driver, "De locatie is deze week gesloten.");
        });
    }

    private static bool HasVisibleText(IWebDriver driver, string text) =>
        driver.FindElements(By.XPath($"//*[normalize-space()='{text}']"))
            .Any(element => element.Displayed);
}
