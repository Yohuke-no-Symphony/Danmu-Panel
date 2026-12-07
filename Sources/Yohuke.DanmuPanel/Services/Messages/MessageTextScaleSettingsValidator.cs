using Yohuke.DanmuPanel.Models.State;

namespace Yohuke.DanmuPanel.Services.Messages;

internal static class MessageTextScaleSettingsValidator
{
    internal static void Validate(PanelSettings settings)
    {
        if (!double.IsFinite(settings.MessageTextScale) ||
            settings.MessageTextScale is < PanelSettings.MIN_MESSAGE_TEXT_SCALE or > PanelSettings.MAX_MESSAGE_TEXT_SCALE)
        {
            throw new InvalidDataException("The message text scale is outside the supported range.");
        }
        if (!double.IsFinite(settings.PinyinTextScale) ||
            settings.PinyinTextScale is < PanelSettings.MIN_PINYIN_TEXT_SCALE or > PanelSettings.MAX_PINYIN_TEXT_SCALE)
        {
            throw new InvalidDataException("The Pinyin text scale is outside the supported range.");
        }
    }
}
