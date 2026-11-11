using XADatabase.Localization;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;
using XADatabase.Collectors;
using XADatabase.Database;
using XADatabase.Models;
using Dalamud.Game.Text;
using Dalamud.Interface.Textures;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using XADatabase.Services;

namespace XADatabase.Windows;

/// <summary>
/// InventoryTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  Inventory Tab — Sectioned by container group
    // ───────────────────────────────────────────────

    // Section definitions: display name → list of container name prefixes that belong to it
    private static readonly (string Section, string[] Prefixes)[] InventorySections =
    {
        (UiLocale.Native("SC4DC8A3877A429EB"), new[] { "Equipped" }),
        (UiLocale.Native("S758F487FE8E9FCC5"), new[] { "Inventory 1", "Inventory 2", "Inventory 3", "Inventory 4" }),
        (UiLocale.Native("SDEA3CB92C7E4A0C5"), new[] { "Armoury - Main Hand" }),
        (UiLocale.Native("S58E7D7F6E1662598"), new[] { "Armoury - Off Hand" }),
        (UiLocale.Native("S4B242C61777D1764"), new[] { "Armoury - Head" }),
        (UiLocale.Native("S28F67D29F2E71463"), new[] { "Armoury - Body" }),
        (UiLocale.Native("SA959E6F6ECA81D04"), new[] { "Armoury - Hands" }),
        (UiLocale.Native("S292F1C2B0A0BC634"), new[] { "Armoury - Legs" }),
        (UiLocale.Native("SA61A3CABF1C81876"), new[] { "Armoury - Feet" }),
        (UiLocale.Native("S25A954C7EFFB5B84"), new[] { "Armoury - Earring", "Armoury - Necklace", "Armoury - Bracelet", "Armoury - Ring" }),
        (UiLocale.Native("SF5C315AC19B52DE9"), new[] { "Armoury - Soul Crystal" }),
        (UiLocale.Native("SB502B407719D0563"), new[] { "Crystals" }),
        (UiLocale.Native("S71B1C74C486A5DCF"), new[] { "Saddlebag 1", "Saddlebag 2" }),
        (UiLocale.Native("S72FA4473E6BE82AC"), new[] { "Premium Saddlebag 1", "Premium Saddlebag 2" }),
        (StorageItemCollector.ArmoireName, new[] { StorageItemCollector.ArmoireName }),
        (StorageItemCollector.DresserName, new[] { StorageItemCollector.DresserName }),
    };

    private readonly InventorySectionPresentation inventorySectionPresentation = new();
    private bool inventoryShowOnlyResults;

    private void DrawInventoryTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("S758F487FE8E9FCC5"));
        if (!tab.Success)
            return;

        ImGui.Spacing();

        var playerState = plugin.Services.PlayerState;
        if (!playerState.IsLoaded && !viewingContentId.HasValue && cachedInventory.Count == 0)
        {
            ImGui.TextColored(new Vector4(1.0f, 0.6f, 0.0f, 1.0f), UiLocale.Get("S1CA35476452FA3E7"));
            return;
        }

        // ── Item Search (cross-character) ──
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S0A5DCFE0C0A63629"));
        ImGui.Spacing();
        ImGui.SetNextItemWidth(MathF.Min(Scale(300f), MathF.Max(1f, ImGui.GetContentRegionAvail().X)));
        if (ImGui.InputTextWithHint("##ItemSearch", UiLocale.Get("S8B37596097474CAB"), ref itemSearchText, 256))
        {
            if (itemSearchText.Length >= 2)
                itemSearchResults = SearchSnapshotItemsByName(itemSearchText);
            else
                itemSearchResults.Clear();
        }

        if (UiNative.Button(UiLocale.Native("S55988E28A4E8720A")))
            inventorySectionPresentation.SetAll(InventorySections.Select(section => section.Section), false);
        ContinueInventoryControlRow(ImGui.CalcTextSize(UiLocale.Get("S9F5B023A413A7D07")).X + ImGui.GetStyle().FramePadding.X * 2f);
        if (UiNative.Button(UiLocale.Native("S9F5B023A413A7D07")))
            inventorySectionPresentation.SetAll(InventorySections.Select(section => section.Section), true);
        ContinueInventoryControlRow(ImGui.CalcTextSize(UiLocale.Get("SDC547787116B1A2A")).X + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X);
        UiNative.Checkbox(UiLocale.Native("SDC547787116B1A2A"), ref inventoryShowOnlyResults);

        // Filter only the viewed character's sections; the locator above remains cross-character.
        var visibleSections = InventorySections
            .Select(section => (section.Section, Items: cachedItems
                .Where(item => section.Prefixes.Any(prefix => item.ContainerName.StartsWith(prefix, StringComparison.Ordinal))).ToList(),
                Slots: cachedInventory.Where(inventory => section.Prefixes.Any(prefix => inventory.Name.StartsWith(prefix, StringComparison.Ordinal))).ToList()))
            .Where(section => InventorySectionPresentation.IsVisible(section.Items, itemSearchText, inventoryShowOnlyResults))
            .ToList();

        if (visibleSections.Count == 0)
            ImGui.TextDisabled(UiLocale.Get("S31E2BD9B8155F0BB"));

        if (itemSearchResults.Count > 0)
        {
            var invGrouped = itemSearchResults
                .GroupBy(r => (r.CharacterName, r.World, Location: SimplifyContainerName(r.ContainerName), r.ItemName, r.ItemId, r.IsHq))
                .Select(g => (g.Key.ItemName, Qty: g.Sum(r => r.Quantity), g.Key.IsHq, Location: g.Key.Location, Char: $"{g.Key.CharacterName} @ {g.Key.World}"))
                .OrderBy(r => r.ItemName, LocalizedText.Comparer).ThenBy(r => r.Char, LocalizedText.Comparer)
                .ToList();

            ImGui.Spacing();
            var style = ImGui.GetStyle();
            var resultsHeight = InventorySectionPresentation.GetResultsHeight(
                ImGui.GetContentRegionAvail().Y, visibleSections.Count,
                visibleSections.Any(section => inventorySectionPresentation.IsOpen(section.Section)),
                ImGui.GetFrameHeightWithSpacing(), style.WindowPadding.Y * 2f,
                style.ItemSpacing.Y * 4f + 1f, ImGui.GetFrameHeightWithSpacing() * 4f);
            using (var searchTable = ImRaii.Table("ItemSearchResults", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable, new Vector2(0f, resultsHeight)))
            {
                if (searchTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("S652BCC3A47842889"), ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableSetupColumn(UiLocale.Native("SA9BE9C3E9AB66E18"), ImGuiTableColumnFlags.WidthFixed, Scale(50f));
                    UiNative.TableSetupColumn(UiLocale.Native("SA688D83AE8586526"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
                    UiNative.TableSetupColumn(UiLocale.Native("S15B61974B2707A7B"), ImGuiTableColumnFlags.WidthFixed, Scale(160f));
                    UiNative.TableSetupColumn(UiLocale.Native("S1405A63E8A78B85C"), ImGuiTableColumnFlags.WidthFixed, Scale(140f));
                    UiNative.TableHeadersRow();

                    var sortSpecs = ImGui.TableGetSortSpecs();
                    if (sortSpecs.SpecsCount > 0)
                    {
                        unsafe
                        {
                            var spec = sortSpecs.Specs;
                            var asc = spec.SortDirection == ImGuiSortDirection.Ascending;
                            invGrouped.Sort((a, b) =>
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

                    foreach (var r in invGrouped)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.Text(r.ItemName);
                        ImGui.TableNextColumn(); ImGui.Text(UiLocale.FormatKey("S9D58D099BBDD310C", r.Qty));
                        ImGui.TableNextColumn();
                        if (r.IsHq) ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("SA688D83AE8586526"));
                        else ImGui.TextDisabled("-");
                        ImGui.TableNextColumn(); ImGui.Text(r.Location);
                        ImGui.TableNextColumn(); ImGui.TextDisabled(r.Char);
                    }
                }
            }
        }
        else if (itemSearchText.Length >= 2)
        {
            ImGui.TextDisabled(UiLocale.Get("S7ECDBFEE6D1CE285"));
        }

        if (visibleSections.Count == 0)
            return;

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // ── Sectioned inventory display ──
        using var sectionsChild = ImRaii.Child("InventorySections", new Vector2(0f, MathF.Max(1f, ImGui.GetContentRegionAvail().Y)));
        if (!sectionsChild.Success)
            return;

        foreach (var (sectionName, sectionItems, sectionSlots) in visibleSections)
        {
            int usedTotal = 0, slotTotal = 0;
            foreach (var s in sectionSlots) { usedTotal += s.UsedSlots; slotTotal += s.TotalSlots; }
            var pct = slotTotal > 0 ? (float)usedTotal / slotTotal * 100f : 0f;

            // Section header with slot usage
            var isStorage = sectionName is StorageItemCollector.ArmoireName or StorageItemCollector.DresserName;
            var recorded = sectionSlots.Count > 0;
            var headerLabel = isStorage && !recorded
                ? $"{sectionName}  (Not recorded)"
                : sectionItems.Count > 0
                ? $"{sectionName}  ({usedTotal}/{slotTotal} — {pct:F0}%)"
                : $"{sectionName}  ({usedTotal}/{slotTotal})";

            // Consume bulk changes once, including sections hidden when the button was pressed.
            if (inventorySectionPresentation.ConsumeOpenRequest(sectionName) is { } openRequest)
                ImGui.SetNextItemOpen(openRequest, ImGuiCond.Always);
            var displayHeader = isStorage && !recorded
                ? UiLocale.FormatKey("S396DFC1BDC5A725F", UiLocale.T(sectionName))
                : sectionItems.Count > 0
                ? UiLocale.FormatKey("S65A44DF709DACDDA", UiLocale.T(sectionName), usedTotal, slotTotal, pct)
                : $"{UiLocale.T(sectionName)}  ({usedTotal}/{slotTotal})";
            var isOpen = UiNative.CollapsingHeader($"{headerLabel}###InventorySection_{sectionName}", display: displayHeader);
            inventorySectionPresentation.RecordOpen(sectionName, isOpen);
            if (!isOpen)
                continue;

            if (sectionName == StorageItemCollector.DresserName && recorded)
                ImGui.TextDisabled(UiLocale.Get("SB2800D263D727654"));

            if (sectionItems.Count == 0)
            {
                ImGui.TextDisabled(isStorage
                    ? recorded ? UiLocale.Get("SB867DAB544C4E5F7") : UiLocale.Get("S0D83E35074B3D840")
                    : UiLocale.Get("SF0F47832EB42A20B"));
                continue;
            }

            // Keep distinct item IDs separate even when localized names match.
            var aggregated = sectionItems
                .GroupBy(i => (i.ItemId, i.ItemName, i.IsHq))
                .Select(g => new { g.Key.ItemId, Name = g.Key.ItemName, IsHq = g.Key.IsHq, Qty = g.Sum(x => (long)x.Quantity) })
                .OrderBy(a => a.Name, LocalizedText.Comparer)
                .ToList();

            using var itemTable = ImRaii.Table($"InvSection_{sectionName}", 3,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
                new Vector2(0, Math.Min(aggregated.Count * Scale(24f) + Scale(30f), Scale(250f))));
            if (!itemTable.Success) continue;

            UiNative.TableSetupColumn(UiLocale.Native("S652BCC3A47842889"), ImGuiTableColumnFlags.WidthStretch);
            UiNative.TableSetupColumn(UiLocale.Native("SA9BE9C3E9AB66E18"), ImGuiTableColumnFlags.WidthFixed, Scale(60f));
            UiNative.TableSetupColumn(UiLocale.Native("SA688D83AE8586526"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
            UiNative.TableHeadersRow();

            var sheet = plugin.Services.DataManager.GetExcelSheet<Item>();
            foreach (var item in aggregated)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (sheet != null && sheet.TryGetRow(item.ItemId, out var itemRow)
                    && Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(itemRow.Icon, item.IsHq)).TryGetWrap(out var icon, out _))
                {
                    ImGui.Image(icon.Handle, ScaledVector(20f, 20f));
                    ImGui.SameLine();
                }
                ImGui.Text(item.Name);
                DrawSearchItemHoverTooltip(item.ItemId, item.IsHq);
                ImGui.TableNextColumn(); ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", item.Qty));
                ImGui.TableNextColumn();
                if (item.IsHq) ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("SA688D83AE8586526"));
                else ImGui.TextDisabled("-");
            }
        }
    }

    private static void ContinueInventoryControlRow(float nextControlWidth)
    {
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X < nextControlWidth)
            ImGui.NewLine();
    }

}
