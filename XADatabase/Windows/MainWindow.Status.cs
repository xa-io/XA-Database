using XADatabase.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using XADatabase.Core.Quality;
using XADatabase.Database;
using XADatabase.Services;

namespace XADatabase.Windows;

public partial class MainWindow
{
    private const int MaxSaveHistoryEntries = 50;
    private const double SnapshotStaleThresholdMinutes = 60.0;
    private bool saveHistoryEnabled;
    private readonly List<string> saveHistoryEntries = new();
    private AddonTriggerEvent? lastAddonTrigger;
    private readonly HashSet<string> pendingCollectorWarnings = new();

    private void DrawDatabaseHealthSection()
    {
        if (UiNative.Button(UiLocale.Native("SC65D265A9C88ECAC")))
            plugin.DatabaseService.RunHealthCheck();

        var health = plugin.DatabaseService.LastHealthCheck;
        if (string.IsNullOrWhiteSpace(health.CheckedAtUtc))
        {
            ImGui.TextDisabled(UiLocale.Get("S9EC602358BBD02A3"));
            return;
        }

        ImGui.SameLine();
        ImGui.TextColored(health.Success ? new Vector4(0.4f, 1.0f, 0.4f, 1.0f) : new Vector4(1.0f, 0.75f, 0.3f, 1.0f),
            health.Success ? UiLocale.Get("S7F1E323B6272C620") : UiLocale.Get("S62DA74D0E1AC5A15"));
        ImGui.TextDisabled(UiLocale.FormatKey("S76757A198361CD6F", health.CheckedAtUtc));
        ImGui.TextWrapped(health.SummaryDisplay);

        if (!string.IsNullOrWhiteSpace(health.Error))
            ImGui.TextWrapped(UiLocale.FormatKey("SEE55294545B15231", health.ErrorDisplay));
    }

    private void DrawLatestSnapshotStatusPanel()
    {
        if (lastSnapshotResult == null)
            return;

        var quality = UiLocale.T(GetSnapshotQualityLabel(lastSnapshotResult));
        var qualityColor = GetSnapshotQualityColor(lastSnapshotResult);

        ImGui.Spacing();
        ImGui.TextColored(qualityColor, UiLocale.FormatKey("S40DE32B4B252D6EC", quality));
        ImGui.SameLine();
        ImGui.TextDisabled($"{UiLocale.T(lastSnapshotResult.Trigger.ToString())} • {lastSnapshotResult.SavedAtUtc}");
        ImGui.TextWrapped(DisplayUiMessage(lastSnapshotResult.Summary));

        if (!string.IsNullOrWhiteSpace(lastSnapshotResult.TriggerDetail))
            ImGui.TextDisabled(UiLocale.FormatKey("SABB2E54884775F3C", CaptureTriggerDetail(lastSnapshotResult.TriggerDetail).Display));

        if (lastAddonTrigger != null && lastSnapshotResult.Trigger == SnapshotTrigger.AddonWatcher)
            ImGui.TextDisabled(UiLocale.FormatKey("S236E146971493EEB", AddonWatcher.CategoryDisplay(lastAddonTrigger.Category), lastAddonTrigger.AddonName));

        if (lastSnapshotResult.Warnings.Count > 0)
        {
            ImGui.Spacing();
            foreach (var warning in lastSnapshotResult.Warnings)
                ImGui.TextWrapped($"- {DisplayUiMessage(warning)}");
        }

        ImGui.Spacing();
        ImGui.Separator();
    }

    private void DrawSaveHistorySection()
    {
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S2D5A77C1DFF5F639"));
        ImGui.Spacing();

        if (UiNative.Checkbox(UiLocale.Native("S643B875F91589E9B"), ref saveHistoryEnabled))
        {
            if (!saveHistoryEnabled)
                saveHistoryEntries.Clear();
        }

        ImGui.TextDisabled(UiLocale.Get("S15FC384ACE23D4D9"));

        if (lastSnapshotResult != null)
        {
            var quality = UiLocale.T(GetSnapshotQualityLabel(lastSnapshotResult));
            ImGui.TextDisabled(UiLocale.FormatKey("S33071635FE9E72F7", quality, UiLocale.T(lastSnapshotResult.Trigger.ToString()), lastSnapshotResult.SavedAtUtc));
        }

        if (!saveHistoryEnabled)
            return;

        if (UiNative.Button(UiLocale.Native("S68A4FB04C92888AA")) && saveHistoryEntries.Count > 0)
            ImGui.SetClipboardText(string.Join(Environment.NewLine + Environment.NewLine, saveHistoryEntries));
        ImGui.SameLine();
        if (UiNative.Button(UiLocale.Native("S672772570FB3B9BD")))
            saveHistoryEntries.Clear();

        using var saveHistoryChild = ImRaii.Child("XaDbSaveHistory", ScaledVector(0f, 170f), true);
        if (!saveHistoryChild.Success)
            return;

        if (saveHistoryEntries.Count == 0)
        {
            ImGui.TextDisabled(UiLocale.Get("SA9D5371006FE45F8"));
            return;
        }

        foreach (var entry in saveHistoryEntries)
        {
            ImGui.TextWrapped(DisplayUiMessage(entry));
            ImGui.Spacing();
        }
    }

    private void AddSaveHistoryEntry(SaveSnapshotResult result)
    {
        if (!saveHistoryEnabled)
            return;

        var lines = new List<UiMessage>
        {
            UiMessage.Format("SF34A19D89FD8CB67", UiMessage.Authored(GetSnapshotQualityLabel(result)), result.SavedAtUtc, UiMessage.Authored(result.Trigger.ToString()), CaptureUiMessage(result.Summary))
        };

        if (!string.IsNullOrWhiteSpace(result.TriggerDetail))
            lines.Add(UiMessage.Format("SABB2E54884775F3C", CaptureTriggerDetail(result.TriggerDetail)));

        if (result.Warnings.Count > 0)
        {
            lines.Add(UiMessage.Format("S2BA69E0B0AC87D99", result.Warnings.Count));
            lines.AddRange(result.Warnings.Select(warning => UiMessage.Concat(UiMessage.Raw("- "), CaptureUiMessage(warning))));
        }

        saveHistoryEntries.Insert(0, RememberUiMessage(UiMessage.Join(Environment.NewLine, lines)));
        if (saveHistoryEntries.Count > MaxSaveHistoryEntries)
            saveHistoryEntries.RemoveRange(MaxSaveHistoryEntries, saveHistoryEntries.Count - MaxSaveHistoryEntries);
    }

    private void QueueCollectorWarning(string warning)
    {
        if (!string.IsNullOrWhiteSpace(warning))
            pendingCollectorWarnings.Add(warning);
    }

    private List<string> ConsumePendingCollectorWarnings()
    {
        var warnings = pendingCollectorWarnings.ToList();
        pendingCollectorWarnings.Clear();
        return warnings;
    }

    private static void AppendWarnings(List<string> target, IEnumerable<string> additional)
    {
        foreach (var warning in additional)
        {
            if (!target.Contains(warning))
                target.Add(warning);
        }
    }

    private string GetSnapshotQualityLabel() => GetSnapshotQualityLabel(lastSnapshotResult);

    private string GetSnapshotQualityLabel(SaveSnapshotResult? result)
        => SnapshotQualityResolver.ToLabel(ResolveSnapshotQuality(result));

    private static Vector4 GetSnapshotQualityColor(SaveSnapshotResult? result)
    {
        return ResolveSnapshotQuality(result) switch
        {
            SnapshotQuality.None => new Vector4(0.7f, 0.7f, 0.7f, 1.0f),
            SnapshotQuality.Saving => new Vector4(0.4f, 0.8f, 1.0f, 1.0f),
            SnapshotQuality.Degraded => new Vector4(1.0f, 0.45f, 0.45f, 1.0f),
            SnapshotQuality.Stale => new Vector4(1.0f, 0.75f, 0.3f, 1.0f),
            SnapshotQuality.Partial => new Vector4(1.0f, 0.9f, 0.35f, 1.0f),
            _ => new Vector4(0.4f, 1.0f, 0.4f, 1.0f),
        };
    }

    private static SnapshotQuality ResolveSnapshotQuality(SaveSnapshotResult? result)
        => SnapshotQualityResolver.ClassifySave(
            result != null,
            result?.Pending ?? false,
            result?.Success ?? false,
            result?.Warnings.Count > 0,
            result?.SavedAtUtc ?? string.Empty,
            DateTime.UtcNow,
            SnapshotStaleThresholdMinutes);
}
