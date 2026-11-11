using System.Runtime.CompilerServices;
using XADatabase.Localization;
using XADatabase.Services;

namespace XADatabase.Windows;

public partial class MainWindow
{
    // Associate presentation only with explicitly authored strings, never with equal user/game text.
    // The original string preserves snapshots, comparisons, logging and IPC contracts.
    private static readonly ConditionalWeakTable<string, UiMessage> DisplayMessages = new();

    private static string RememberUiMessage(UiMessage message)
    {
        DisplayMessages.AddOrUpdate(message.Original, message);
        return message.Original;
    }

    private static UiMessage CaptureUiMessage(string original)
        => DisplayMessages.TryGetValue(original, out var message) ? message : UiMessage.Capture(original);

    private static UiMessage CaptureTriggerDetail(string original)
        => DisplayMessages.TryGetValue(original, out var message) ? message : UiMessage.Authored(original);

    private static string DisplayUiMessage(string original) => CaptureUiMessage(original).Display;

    private static string RememberAddonTriggerDetail(AddonTriggerEvent trigger)
        => RememberUiMessage(UiMessage.Concat(UiMessage.Authored(trigger.Category),
            UiMessage.Raw(":" + (string.IsNullOrEmpty(trigger.AddonDetail) ? trigger.AddonName : trigger.AddonDetail))));
}
