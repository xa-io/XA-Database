using XADatabase.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;
using XADatabase.Database;
using XADatabase.Services;

using XADatabase.Models;

namespace XADatabase.Windows;

/// <summary>
/// SearchTab - partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    private void DrawSearchTab()
    {
        var tabFlags = selectSearchTabOnNextDraw ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        selectSearchTabOnNextDraw = false;

        using var tab = UiNative.TabScope(UiLocale.Native("S49C266BAAAA70981"), tabFlags);
        if (!tab.Success)
            return;

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S70627669605E0A26"));
        ImGui.TextDisabled(UiLocale.Get("SBB18B95A3B1F6A33"));
        ImGui.Spacing();

        if (activeExactItemSearch != null)
        {
            var exactLabel = activeExactItemSearch.IsHq
                ? UiLocale.FormatKey("SE6E7D5ED3AAA1051", activeExactItemSearch.ItemName)
                : activeExactItemSearch.ItemName;
            ImGui.TextDisabled(UiLocale.FormatKey("SBAE22B4F08D82B59", exactLabel));
            ImGui.SameLine();
            if (UiNative.SmallButton(UiLocale.Native("S98F7D5C0A10E1ED4")))
            {
                activeExactItemSearch = null;
                RefreshItemSearchResults();
            }

            ImGui.Spacing();
        }

        ImGui.SetNextItemWidth(Scale(400f));
        if (ImGui.InputTextWithHint("##GlobalItemSearch", UiLocale.Get("SF4501F9C69B92A4C"), ref itemSearchText, 256))
        {
            activeExactItemSearch = null;
            RefreshItemSearchResults();
        }

        ImGui.Spacing();

        if (itemSearchResults.Count > 0)
        {
            var grouped = itemSearchResults
                .GroupBy(r => (r.CharacterName, r.World, Location: SimplifyContainerName(r.ContainerName), r.ItemName, r.ItemId, r.IsHq))
                .Select(g => (g.Key.ItemName, Qty: g.Sum(r => r.Quantity), g.Key.IsHq, Location: g.Key.Location, Char: $"{g.Key.CharacterName} @ {g.Key.World}", g.Key.ItemId))
                .OrderBy(r => r.ItemName, LocalizedText.Comparer)
                .ThenBy(r => r.Char, LocalizedText.Comparer)
                .ToList();
            var totalQuantity = grouped.Sum(result => (long)result.Qty);

            ImGui.TextDisabled(UiLocale.FormatKey("S3B8A17895496EECD", grouped.Count));
            ImGui.Spacing();

            using var searchTable = ImRaii.Table(
                "GlobalSearchResults",
                5,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate,
                new Vector2(0, MathF.Max(0f, ImGui.GetContentRegionAvail().Y - Scale(30f))));
            if (searchTable.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("S652BCC3A47842889"), ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort);
                UiNative.TableSetupColumn(UiLocale.Native("SA9BE9C3E9AB66E18"), ImGuiTableColumnFlags.WidthFixed, Scale(50f));
                UiNative.TableSetupColumn(UiLocale.Native("SA688D83AE8586526"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
                UiNative.TableSetupColumn(UiLocale.Native("S15B61974B2707A7B"), ImGuiTableColumnFlags.WidthFixed, Scale(180f));
                UiNative.TableSetupColumn(UiLocale.Native("S1405A63E8A78B85C"), ImGuiTableColumnFlags.WidthFixed, Scale(160f));
                UiNative.TableHeadersRow();

                var sortSpecs = ImGui.TableGetSortSpecs();
                if (sortSpecs.SpecsCount > 0)
                {
                    unsafe
                    {
                        var spec = sortSpecs.Specs;
                        var asc = spec.SortDirection == ImGuiSortDirection.Ascending;
                        grouped.Sort((a, b) =>
                        {
                            int cmp = spec.ColumnIndex switch
                            {
                                0 => LocalizedText.Compare(a.ItemName, b.ItemName),
                                1 => a.Qty.CompareTo(b.Qty),
                                2 => a.IsHq.CompareTo(b.IsHq),
                                3 => LocalizedText.Compare(a.Location, b.Location),
                                4 => LocalizedText.Compare(a.Char, b.Char),
                                _ => 0,
                            };
                            return asc ? cmp : -cmp;
                        });
                    }
                }

                foreach (var result in grouped)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.PushID($"{result.ItemId}:{result.IsHq}:{result.Char}:{result.Location}");
                    ImGui.Text(result.ItemName);
                    DrawSearchItemHoverTooltip(result.ItemId, result.IsHq);
                    ImGui.PopID();

                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.FormatKey("S9D58D099BBDD310C", result.Qty));

                    ImGui.TableNextColumn();
                    if (result.IsHq)
                        ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("SA688D83AE8586526"));
                    else
                        ImGui.TextDisabled("-");

                    ImGui.TableNextColumn();
                    ImGui.Text(result.Location);
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled(result.Char);
                }

                ImGui.TableNextRow();
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(new Vector4(0.15f, 0.15f, 0.25f, 1.0f)));
                ImGui.TableNextColumn();
                ImGui.TextColored(new Vector4(0.6f, 0.8f, 1.0f, 1.0f), UiLocale.Get("SC9B3C38247F744E1"));
                ImGui.TableNextColumn();
                ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("S797CEA614A74E8AE", totalQuantity));
                ImGui.TableNextColumn();
                ImGui.TextDisabled("-");
                ImGui.TableNextColumn();
                ImGui.TextDisabled(UiLocale.Get("S7949B58313E57F0C"));
                ImGui.TableNextColumn();
                ImGui.TextDisabled("-");
            }
        }
        else if (activeExactItemSearch != null || itemSearchText.Length >= 2)
        {
            ImGui.TextDisabled(UiLocale.Get("S7ECDBFEE6D1CE285"));
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("S96E38E17EB18192D"));
        }
    }

    public void OpenSearchForItem(uint rawItemId, bool isHq)
    {
        var itemId = NormalizeSearchItemId(rawItemId);
        var itemName = ResolveSearchItemName(itemId);
        if (string.IsNullOrWhiteSpace(itemName))
            itemName = $"Item #{itemId}";

        activeExactItemSearch = new SearchItemRequest(itemId, isHq, itemName);
        itemSearchText = itemName;
        itemSearchResults = SearchSnapshotItemsByExactMatch(activeExactItemSearch, null);
        selectSearchTabOnNextDraw = true;
        IsOpen = true;
    }

    private void RefreshItemSearchResults()
    {
        if (activeExactItemSearch != null)
        {
            itemSearchResults = SearchSnapshotItemsByExactMatch(activeExactItemSearch, null);
            return;
        }

        itemSearchResults = itemSearchText.Length >= 2
            ? SearchSnapshotItemsByName(itemSearchText, null)
            : new List<ItemLocationResult>();
    }

    private List<ItemLocationResult> SearchSnapshotItemsByExactMatch(SearchItemRequest request, int? maxResults)
    {
        var results = new List<ItemLocationResult>();

        foreach (var snapshot in plugin.Snapshots.ItemSections())
        {
            if (!plugin.IsCharacterVisible(snapshot.ContentId))
                continue;

            foreach (var item in snapshot.AllItems)
            {
                if (item.ItemId != request.ItemId || item.IsHq != request.IsHq)
                    continue;

                results.Add(BuildItemLocationResult(snapshot, item.ContainerName, item.ItemId, item.ItemName, item.Quantity, item.IsHq));
            }

            foreach (var item in snapshot.RetainerItems)
            {
                if (item.ItemId != request.ItemId || item.IsHq != request.IsHq)
                    continue;

                results.Add(BuildItemLocationResult(snapshot, RememberUiMessage(UiMessage.Format("S405A683A7FD2F2C1", item.RetainerName)), item.ItemId, item.ItemName, item.Quantity, item.IsHq));
            }
        }

        var orderedResults = results
            .OrderByDescending(r => SnapshotTime.TryParseUtc(r.UpdatedUtc, out var updatedUtc) ? updatedUtc : DateTime.MinValue)
            .ThenBy(r => r.CharacterName, LocalizedText.Comparer)
            .ThenBy(r => r.ContainerName, LocalizedText.Comparer)
            .ToList();

        return maxResults.HasValue ? orderedResults.Take(maxResults.Value).ToList() : orderedResults;
    }

    private static ItemLocationResult BuildItemLocationResult(
        XaCharacterItemsData snapshot,
        string containerName,
        uint itemId,
        string itemName,
        int quantity,
        bool isHq)
    {
        return new ItemLocationResult
        {
            ContentId = snapshot.ContentId,
            CharacterName = snapshot.CharacterName,
            World = snapshot.World,
            UpdatedUtc = snapshot.UpdatedUtc,
            ContainerName = containerName,
            ItemId = itemId,
            ItemName = itemName,
            Quantity = quantity,
            IsHq = isHq,
        };
    }

    private void DrawSearchItemHoverTooltip(uint itemId, bool isHq)
    {
        if (!plugin.Configuration.SearchHoverTooltipEnabled || !ImGui.IsItemHovered())
            return;

        if (!plugin.ItemLocationTooltip.TryGetSummary(itemId, out var summary) || summary.TotalQuantity <= 0)
            return;

        var currentContentId = Plugin.ClientState.IsLoggedIn && Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0UL;
        var tooltipLines = ItemLocationTooltipService.BuildTooltipLines(summary, plugin.Configuration.SearchHoverTooltipCharacterLimit, currentContentId);
        var itemLabel = string.IsNullOrWhiteSpace(summary.ItemName)
            ? ResolveSearchItemName(itemId)
            : summary.ItemName;

        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(Scale(520f));
        ImGui.TextUnformatted(isHq ? UiLocale.FormatKey("SE6E7D5ED3AAA1051", itemLabel) : itemLabel);
        ImGui.Separator();
        foreach (var line in tooltipLines)
            ImGui.TextUnformatted(line);

        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static uint NormalizeSearchItemId(uint rawItemId)
    {
        return rawItemId >= 2_000_000 ? rawItemId : rawItemId % 500_000;
    }

    private string ResolveSearchItemName(uint itemId)
    {
        if (itemId >= 2_000_000)
        {
            var eventItems = plugin.Services.DataManager.GetExcelSheet<EventItem>();
            if (eventItems != null && eventItems.TryGetRow(itemId, out var eventItem))
                return eventItem.Singular.ToString();
        }

        var items = plugin.Services.DataManager.GetExcelSheet<Item>();
        return items != null && items.TryGetRow(itemId, out var item)
            ? item.Name.ToString()
            : string.Empty;
    }
}
