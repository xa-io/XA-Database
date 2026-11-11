using XADatabase.Localization;
using System;
using System.Collections.Generic;
using System.Linq;

namespace XADatabase.Models;

public sealed record DashboardColumn(string Key, string Label, uint UserId, int SortColumn, float Width);

public static class DashboardColumns
{
    public const string CharacterKey = "character";
    public const string InventoryKey = "inventory";
    public const string ActionsKey = "actions";

    public static IReadOnlyList<DashboardColumn> Create(IReadOnlyList<string> jobs)
    {
        var columns = new List<DashboardColumn>
        {
            new(CharacterKey, UiLocale.Native("S1405A63E8A78B85C"), 1, 0, 210),
            new("world", UiLocale.Native("S78AE647DC5544D22"), 2, 1, 80),
            new("server", UiLocale.Native("SAEF7DE28D52977F1"), 3, 2, 90),
            new("region", UiLocale.Native("SD3A008EF1335692D"), 4, 3, 70),
            new("gil", UiLocale.Native("S1C41C2A178AA300D"), 5, 4, 90),
            new("retainer-gil", UiLocale.Native("S2ED9321D0C105731"), 6, 5, 100),
            new("fc-gil", UiLocale.Native("S0D1A96DC3ED9A35C"), 7, 6, 140),
            new("market", UiLocale.Native("S5238D9BD03D543E6"), 8, 7, 90),
            new("retainers", UiLocale.Native("S3F91391122918036"), 9, 8, 65),
            new("listings", UiLocale.Native("S5009238DBA6B31D6"), 10, 9, 60),
            new("ventures", UiLocale.Native("S3A62725216BF064A"), 11, 10, 60),
            new("leve-allowances", UiLocale.Native("S78DFD091DE30566A"), 12, 11, 60),
            new("fc", UiLocale.Native("SB4777CCC172FB07E"), 13, 12, 120),
            new("last-seen", UiLocale.Native("SA0F7892F5D452CA2"), 14, 13, 130),
        };

        for (var index = 0; index < jobs.Count; index++)
        {
            var job = jobs[index];
            if (job.Length != 3 || job.Any(character => character < 'A' || character > 'Z'))
                throw new ArgumentException("Dashboard job abbreviations must be three uppercase ASCII letters.", nameof(jobs));
            var userId = 0x1000000u | ((uint)job[0] << 16) | ((uint)job[1] << 8) | job[2];
            columns.Add(new($"job:{job}", job, userId, index + 14, 68));
        }

        columns.Insert(8, new(InventoryKey, UiLocale.Native("S758F487FE8E9FCC5"), 15, 14 + jobs.Count, 100));
        return columns;
    }

    public static IReadOnlyList<DashboardColumn> Visible(
        IReadOnlyList<DashboardColumn> columns, IEnumerable<string>? hiddenKeys)
    {
        var hidden = new HashSet<string>(hiddenKeys ?? [], StringComparer.Ordinal);
        var visible = columns.Where(column => !hidden.Contains(column.Key)).ToList();
        if (hidden.Contains(CharacterKey))
            visible.Insert(0, new(ActionsKey, UiLocale.Native("SFF8059DC6752AFDD"), 16, -1, 80));
        return visible;
    }

    public static List<string> SetVisible(
        IReadOnlyList<DashboardColumn> columns, IEnumerable<string>? hiddenKeys, string key, bool visible)
    {
        var known = columns.Select(column => column.Key).ToHashSet(StringComparer.Ordinal);
        var hidden = (hiddenKeys ?? []).Where(known.Contains).ToHashSet(StringComparer.Ordinal);
        if (known.Contains(key))
        {
            if (visible)
                hidden.Remove(key);
            else
                hidden.Add(key);
        }
        return columns.Where(column => hidden.Contains(column.Key)).Select(column => column.Key).ToList();
    }

    public static int SortColumnFor(IReadOnlyList<DashboardColumn> columns, uint userId)
    {
        foreach (var column in columns)
            if (column.UserId == userId && column.SortColumn >= 0)
                return column.SortColumn;
        return 0;
    }
}

public sealed class DashboardSelection
{
    private readonly HashSet<ulong> selected = [];
    public int Count => selected.Count;
    public bool Contains(ulong contentId) => selected.Contains(contentId);

    public void Set(ulong contentId, bool value)
    {
        if (contentId == 0)
            return;
        if (value)
            selected.Add(contentId);
        else
            selected.Remove(contentId);
    }

    public ulong[] VisibleTargets(IEnumerable<ulong> visibleContentIds)
        => visibleContentIds.Where(contentId => contentId != 0 && selected.Contains(contentId)).Distinct().ToArray();

    public void Remove(IEnumerable<ulong> contentIds) => selected.ExceptWith(contentIds);
    public void Clear() => selected.Clear();
}

public sealed record DashboardInventoryUsage(int UsedSlots, int TotalSlots, bool IsKnown)
{
    public int FreeSlots => Math.Max(0, TotalSlots - UsedSlots);

    public static DashboardInventoryUsage From(IEnumerable<InventorySummary> summaries)
    {
        var byName = summaries.Where(summary => summary.Name is "Inventory 1" or "Inventory 2" or "Inventory 3" or "Inventory 4")
            .GroupBy(summary => summary.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        if (byName.Count != 4 || byName.Values.Any(rows => rows.Count != 1 || rows[0].TotalSlots <= 0
                || rows[0].UsedSlots < 0 || rows[0].UsedSlots > rows[0].TotalSlots))
            return new(0, 0, false);
        var used = byName.Values.Sum(rows => (long)rows[0].UsedSlots);
        var total = byName.Values.Sum(rows => (long)rows[0].TotalSlots);
        return used > int.MaxValue || total > int.MaxValue ? new(0, 0, false) : new((int)used, (int)total, true);
    }

    public static int Compare(DashboardInventoryUsage left, DashboardInventoryUsage right)
    {
        if (left.IsKnown != right.IsKnown)
            return left.IsKnown.CompareTo(right.IsKnown);
        var used = left.UsedSlots.CompareTo(right.UsedSlots);
        return used != 0 ? used : left.TotalSlots.CompareTo(right.TotalSlots);
    }
}
