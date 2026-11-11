using System;
using System.Collections.Generic;
using System.Linq;

namespace XADatabase.Models;

/// <summary>Transient Inventory UI state; never changes saved item data or locator scope.</summary>
public sealed class InventorySectionPresentation
{
    private readonly Dictionary<string, bool> openSections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> pendingOpen = new(StringComparer.Ordinal);

    public void SetAll(IEnumerable<string> sections, bool open)
    {
        foreach (var section in sections)
        {
            openSections[section] = open;
            pendingOpen[section] = open;
        }
    }

    public bool IsOpen(string section)
    {
        return openSections.TryGetValue(section, out var open) && open;
    }

    public void RecordOpen(string section, bool open)
    {
        openSections[section] = open;
    }

    public bool? ConsumeOpenRequest(string section)
    {
        return pendingOpen.Remove(section, out var open) ? open : null;
    }

    public static bool IsVisible(IEnumerable<ContainerItemEntry> sectionItems, string? query, bool onlyResults)
    {
        return !onlyResults || string.IsNullOrWhiteSpace(query) || query.Length < 2
            || sectionItems.Any(item => LocalizedText.Contains(item.ItemName, query));
    }

    /// <summary>All inputs/outputs are current ImGui pixels, already scaled by the caller.</summary>
    public static float GetResultsHeight(float availableHeight, int visibleSections, bool anyExpanded,
        float headerHeight, float sectionPadding, float separatorHeight, float minimumResultsHeight)
    {
        var available = MathF.Max(1f, availableHeight);
        if (visibleSections == 0)
            return available;

        var sectionHeight = MathF.Max(0f, visibleSections * headerHeight + sectionPadding);
        if (anyExpanded)
            sectionHeight = MathF.Max(sectionHeight, available * 0.5f);

        // On short windows keep both panes reachable instead of letting headers consume all results.
        var minimumResults = MathF.Min(MathF.Max(1f, minimumResultsHeight), available * 0.5f);
        var maximumSections = MathF.Max(0f, available - separatorHeight - minimumResults);
        return MathF.Max(1f, available - separatorHeight - MathF.Min(sectionHeight, maximumSections));
    }
}
