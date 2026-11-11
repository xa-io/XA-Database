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
using XADatabase.Core.Localization;
using XADatabase.Database;
using XADatabase.Models;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using XADatabase.Services;

namespace XADatabase.Windows;

/// <summary>
/// OverviewTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  Overview Tab
    // ───────────────────────────────────────────────
    private void DrawOverviewTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("SD4B1EA5708DD5329"));
        if (!tab.Success)
            return;

        ImGui.Spacing();

        var playerState = plugin.Services.PlayerState;
        if (!playerState.IsLoaded && !viewingContentId.HasValue)
        {
            ImGui.TextColored(new Vector4(1.0f, 0.6f, 0.0f, 1.0f), UiLocale.Get("S1CA35476452FA3E7"));
            return;
        }

        // Character info header
        string charName;
        if (viewingContentId.HasValue)
        {
            charName = viewingCharName;
        }
        else
        {
            charName = playerState.CharacterName.ToString();
        }
        if (charName.Length > 0)
        {
            ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), charName);
            ImGui.SameLine();
            ImGui.TextDisabled(viewingContentId.HasValue ? UiLocale.Get("S346FF810352DD2CB") : UiLocale.Get("S7936FC49B928F73E"));
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Two-column layout
        using (var table = ImRaii.Table("OverviewTable", 2, ImGuiTableFlags.None))
        {
            if (table.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("S0E66373F45DCF3DD"), ImGuiTableColumnFlags.WidthFixed, Scale(140f));
                UiNative.TableSetupColumn(UiLocale.Native("S8E37953D23DACA5F"), ImGuiTableColumnFlags.WidthStretch);

                // Character name
                if (charName.Length > 0)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.Get("S1405A63E8A78B85C"));
                    ImGui.TableNextColumn();
                    ImGui.Text(charName);
                }

                // Live-only sections (World, Job, Location, Content ID)
                if (playerState.IsLoaded)
                {
                    if (playerState.HomeWorld.IsValid)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.Get("S78AE647DC5544D22"));
                        ImGui.TableNextColumn();
                        ImGui.Text($"{playerState.HomeWorld.Value.Name}");
                    }

                    if (playerState.ClassJob.IsValid)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.Get("SAD617A0FDD57E3F4"));
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.FormatKey("SD12264858FCA986B", playerState.ClassJob.Value.Abbreviation, playerState.Level));
                    }

                    var territoryId = plugin.Services.ClientState.TerritoryType;
                    if (plugin.Services.DataManager.GetExcelSheet<TerritoryType>().TryGetRow(territoryId, out var territoryRow))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.Get("S15B61974B2707A7B"));
                        ImGui.TableNextColumn();
                        ImGui.Text($"{territoryRow.PlaceName.Value.Name}");
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.Get("S23C1CB78A3B43747"));
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled($"{playerState.ContentId}");
                }
                else if (viewingContentId.HasValue)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.Get("S23C1CB78A3B43747"));
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled($"{viewingContentId.Value}");
                }

                // Gil from currency collector
                var gilEntry = cachedCurrencies.Find(c => CurrencyIdentity.IsGil(c.ItemId, c.Key, c.Name));
                if (gilEntry != null)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.Get("S1C41C2A178AA300D"));
                    ImGui.TableNextColumn();
                    ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", gilEntry.Amount));
                }

                // FC info in overview (separate rows for downstream data use)
                if (cachedFc != null && !string.IsNullOrEmpty(cachedFc.Name))
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.Get("SF9130E467E662842"));
                    ImGui.TableNextColumn();
                    ImGui.Text(cachedFc.Name);

                    if (!string.IsNullOrEmpty(cachedFc.Tag))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.Get("S9713A19874F0AEDA"));
                        ImGui.TableNextColumn();
                        ImGui.Text($"«{cachedFc.Tag}»");
                    }

                    if (cachedFc.FcPoints > 0)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.Get("S7143F82330DF04E4"));
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", cachedFc.FcPoints));
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.Get("S3908E53269831440"));
                    ImGui.TableNextColumn();
                    if (cachedFc.FcGil > 0)
                        ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", cachedFc.FcGil));
                    else
                        ImGui.TextDisabled("0");
                }

                var retainerGil = GetRetainerGilValue();
                if (cachedRetainers.Count > 0 || retainerGil > 0)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.Get("S2ED9321D0C105731"));
                    ImGui.TableNextColumn();
                    if (retainerGil > 0)
                        ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", retainerGil));
                    else
                        ImGui.TextDisabled("0");
                }
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Inventory summary in overview — aggregate split bags into display groups
        if (cachedInventory.Count > 0)
        {
            ImGui.Text(UiLocale.Get("SA3F34A20146A0680"));
            ImGui.Spacing();

            // Aggregate groups for overview display
            var overviewGroups = new (string Label, string[] Prefixes)[]
            {
                (UiLocale.Native("S3B1FE138209B296C"), new[] { "Inventory 1", "Inventory 2", "Inventory 3", "Inventory 4" }),
                (UiLocale.Native("SC4DC8A3877A429EB"), new[] { "Equipped" }),
                (UiLocale.Native("S3A30B2D3A311DF69"), new[] { "Armoury -" }),
                (UiLocale.Native("SB502B407719D0563"), new[] { "Crystals" }),
                (UiLocale.Native("S71B1C74C486A5DCF"), new[] { "Saddlebag 1", "Saddlebag 2" }),
                (UiLocale.Native("S72FA4473E6BE82AC"), new[] { "Premium Saddlebag 1", "Premium Saddlebag 2" }),
            };

            using (var invTable = ImRaii.Table("OverviewInvTable", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
            {
                if (invTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("S0C7823E8C759AF7D"), ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableSetupColumn(UiLocale.Native("S702A2F55C4A6B92A"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                    UiNative.TableSetupColumn("%", ImGuiTableColumnFlags.WidthFixed, Scale(50f));
                    UiNative.TableHeadersRow();

                    foreach (var (label, prefixes) in overviewGroups)
                    {
                        var matching = cachedInventory.Where(inv => prefixes.Any(p => inv.Name.StartsWith(p))).ToList();
                        int used = matching.Sum(m => m.UsedSlots);
                        int total = matching.Sum(m => m.TotalSlots);

                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text(UiLocale.T(label));
                        ImGui.TableNextColumn();
                        ImGui.Text($"{used} / {total}");
                        ImGui.TableNextColumn();
                        var pct = total > 0 ? (float)used / total * 100f : 0f;
                        if (pct > 90f)
                            ImGui.TextColored(new Vector4(1.0f, 0.3f, 0.3f, 1.0f), UiLocale.FormatKey("S7F149C0A3434A1BC", pct));
                        else if (pct > 70f)
                            ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f), UiLocale.FormatKey("S7F149C0A3434A1BC", pct));
                        else
                            ImGui.Text(UiLocale.FormatKey("S7F149C0A3434A1BC", pct));
                    }
                }
            }
        }
    }

}
