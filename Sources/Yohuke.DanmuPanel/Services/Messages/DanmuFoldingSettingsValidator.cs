using Yohuke.DanmuPanel.Models.Messages;

namespace Yohuke.DanmuPanel.Services.Messages;

internal static class DanmuFoldingSettingsValidator
{
    internal static void Validate(DanmuFoldingSettings? settings)
    {
        if (settings is null || !IsValidWindow(settings.WindowSeconds) || !IsValidCount(settings.MinimumCount))
        {
            throw new InvalidDataException("The danmu folding window or minimum count is outside the supported range.");
        }
    }

    internal static bool IsValidWindow(decimal seconds)
    {
        return IsValidInteger(seconds, 1);
    }

    internal static bool IsValidCount(decimal count)
    {
        return IsValidInteger(count, 2);
    }

    private static bool IsValidInteger(decimal value, int minimum)
    {
        return value >= minimum && value <= int.MaxValue && value == decimal.Truncate(value);
    }
}
