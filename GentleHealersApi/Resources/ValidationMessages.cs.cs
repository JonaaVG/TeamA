using System.Resources;

namespace GentleHealersApi.Resources;

// Gives typed access to the texts in ValidationMessages.resx
public static class ValidationMessages
{
    private static readonly ResourceManager ResourceManager =
        new(typeof(ValidationMessages).FullName!, typeof(ValidationMessages).Assembly);

    // The property name must match the "name" attribute in the .resx file
    public static string SeverityRequired =>
        ResourceManager.GetString(nameof(SeverityRequired))!;
}