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
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using XADatabase.Services;

namespace XADatabase.Windows;

/// <summary>
/// RetainersTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  Retainers Tab — Overview + collapsible per-retainer detail
    // ───────────────────────────────────────────────
    private void DrawRetainersTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("S3F91391122918036"));
        if (!tab.Success)
            return;

        ImGui.Spacing();

        var playerState = plugin.Services.PlayerState;
        if (!playerState.IsLoaded && cachedRetainers.Count == 0)
        {
            ImGui.TextColored(new Vector4(1.0f, 0.6f, 0.0f, 1.0f), UiLocale.Get("S1CA35476452FA3E7"));
            return;
        }

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.FormatKey("S07A4EA593AC57300", cachedRetainers.Count));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (cachedRetainers.Count == 0)
        {
            ImGui.TextDisabled(UiLocale.Get("S785FF7072D776EF4"));
            ImGui.TextDisabled(UiLocale.Get("S83F0E02D70F1FEF0"));
            return;
        }

        // ── Retainer overview table ──
        using (var table = ImRaii.Table("RetainerTable", 8, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            if (table.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("SDCD1D5223F73B3A9"), ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("SAB6378F0885BFB60"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
                UiNative.TableSetupColumn(UiLocale.Native("S1C41C2A178AA300D"), ImGuiTableColumnFlags.WidthFixed, Scale(80f));
                UiNative.TableSetupColumn(UiLocale.Native("SFB8E7A1A3CB7B25D"), ImGuiTableColumnFlags.WidthFixed, Scale(40f));
                UiNative.TableSetupColumn(UiLocale.Native("S5238D9BD03D543E6"), ImGuiTableColumnFlags.WidthFixed, Scale(45f));
                UiNative.TableSetupColumn(UiLocale.Native("S390F25134BA04A8E"), ImGuiTableColumnFlags.WidthFixed, Scale(90f));
                UiNative.TableSetupColumn(UiLocale.Native("SAD8B5B29358AFA5A"), ImGuiTableColumnFlags.WidthFixed, Scale(65f));
                UiNative.TableSetupColumn(UiLocale.Native("S4703FD70DFD54415"), ImGuiTableColumnFlags.WidthFixed, Scale(65f));
                UiNative.TableHeadersRow();

                foreach (var r in cachedRetainers)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text(r.Name);
                    ImGui.TableNextColumn(); ImGui.Text($"{r.Level}");
                    ImGui.TableNextColumn(); ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", r.Gil));
                    ImGui.TableNextColumn(); ImGui.Text($"{r.ItemCount}");
                    ImGui.TableNextColumn();
                    if (r.MarketItemCount > 0)
                        ImGui.Text($"{r.MarketItemCount}");
                    else
                        ImGui.TextDisabled("0");
                    ImGui.TableNextColumn(); ImGui.TextDisabled(r.Town);
                    ImGui.TableNextColumn();
                    if (r.VentureStatus == "Complete")
                        ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("S143B270A32602D41"));
                    else if (r.VentureStatus == "Active")
                        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S92340695899BD2D8"));
                    else
                        ImGui.TextDisabled(UiLocale.Get("SAB0171CA0494D441"));
                    ImGui.TableNextColumn();
                    if (r.VentureEta.Length > 0)
                        ImGui.Text(r.VentureEta);
                    else
                        ImGui.TextDisabled("-");
                }
            }
        }

        // ── Totals row ──
        long totalRetainerGil = 0;
        foreach (var r in cachedRetainers)
            totalRetainerGil += r.Gil;

        // Get venture coin count from cached currencies
        int ventureCoins = 0;
        foreach (var c in cachedCurrencies)
        {
            if (c.Name == "Venture Coins")
            {
                ventureCoins = c.Amount;
                break;
            }
        }

        ImGui.Spacing();
        ImGui.Text(UiLocale.Get("SE938945C6BB292AC"));
        ImGui.SameLine();
        ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", totalRetainerGil));
        ImGui.SameLine();
        ImGui.TextDisabled("  |  ");
        ImGui.SameLine();
        ImGui.Text(UiLocale.Get("SFE73C632DA735661"));
        ImGui.SameLine();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", ventureCoins));

        // ── Show All Retainers toggle ──
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        UiNative.Checkbox(UiLocale.Native("SDD2CCFB954BF5236"), ref showAllRetainers);

        if (showAllRetainers)
        {
            ImGui.Spacing();

            foreach (var retainer in cachedRetainers)
            {
                // Build header with retainer info
                var retListings = cachedListings.Where(l => l.RetainerId == retainer.RetainerId).ToList();
                var retItems = cachedRetainerItems.Where(i => i.RetainerId == retainer.RetainerId).ToList();
                long retMarketVal = 0;
                foreach (var l in retListings)
                    retMarketVal += (long)l.UnitPrice * l.Quantity;

                var ventureLabel = retainer.VentureStatus == "Complete" ? " [Venture Ready]" : "";
                var headerText = $"{retainer.Name}  (Lv{retainer.Level} — {retainer.Gil:N0} gil — {retItems.Count} items — {retListings.Count} listings){ventureLabel}";

                var displayHeader = UiLocale.FormatKey("SF5617F8C9B05F622", retainer.Name, retainer.Level, retainer.Gil, retItems.Count, retListings.Count, retainer.VentureStatus == "Complete" ? UiLocale.Get("S0EF264FA9E6F08BB") : string.Empty);
                if (!UiNative.CollapsingHeader(headerText, display: displayHeader))
                    continue;

                // ── Market Listings sub-section ──
                if (retListings.Count > 0)
                {
                    ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f),
                        UiLocale.FormatKey("S47A1FF3DF354DFEC", retListings.Count, retMarketVal));
                    ImGui.Spacing();

                    using (var listingTable = ImRaii.Table($"RetListing_{retainer.RetainerId}", 5,
                        ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
                        new Vector2(0, Math.Min(retListings.Count * Scale(24f) + Scale(30f), Scale(200f)))))
                    {
                        if (listingTable.Success)
                        {
                            UiNative.TableSetupColumn(UiLocale.Native("S652BCC3A47842889"), ImGuiTableColumnFlags.WidthStretch);
                            UiNative.TableSetupColumn(UiLocale.Native("SA9BE9C3E9AB66E18"), ImGuiTableColumnFlags.WidthFixed, Scale(40f));
                            UiNative.TableSetupColumn(UiLocale.Native("SA688D83AE8586526"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
                            UiNative.TableSetupColumn(UiLocale.Native("S14F6248D714CA9C7"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                            UiNative.TableSetupColumn(UiLocale.Native("SC9B3C38247F744E1"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                            UiNative.TableHeadersRow();

                            foreach (var l in retListings)
                            {
                                ImGui.TableNextRow();
                                ImGui.TableNextColumn(); ImGui.Text(l.ItemName);
                                ImGui.TableNextColumn(); ImGui.Text($"{l.Quantity}");
                                ImGui.TableNextColumn();
                                if (l.IsHq) ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("SA688D83AE8586526"));
                                else ImGui.TextDisabled("-");
                                ImGui.TableNextColumn(); ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", l.UnitPrice));
                                ImGui.TableNextColumn(); ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", (ulong)l.UnitPrice * (ulong)l.Quantity));
                            }
                        }
                    }
                    ImGui.Spacing();
                }
                else
                {
                    ImGui.TextDisabled(UiLocale.Get("SAC7A6A60D24F99F6"));
                }

                // ── Inventory sub-section (stacked: combine duplicate items) ──
                if (retItems.Count > 0)
                {
                    var stackedRetItems = retItems
                        .GroupBy(i => (i.ItemName, i.ItemId, i.IsHq))
                        .Select(g => (Name: g.Key.ItemName, Id: g.Key.ItemId, Hq: g.Key.IsHq, Qty: g.Sum(i => i.Quantity)))
                        .OrderBy(i => i.Name, LocalizedText.Comparer)
                        .ToList();

                    ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f),
                        UiLocale.FormatKey("S23965A5DDD25912D", stackedRetItems.Count, retItems.Sum(i => i.Quantity)));
                    ImGui.Spacing();

                    using (var retInvTable = ImRaii.Table($"RetInv_{retainer.RetainerId}", 4,
                        ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
                        new Vector2(0, Math.Min(stackedRetItems.Count * Scale(24f) + Scale(30f), Scale(200f)))))
                    {
                        if (retInvTable.Success)
                        {
                            UiNative.TableSetupColumn(UiLocale.Native("S652BCC3A47842889"), ImGuiTableColumnFlags.WidthStretch);
                            UiNative.TableSetupColumn(UiLocale.Native("SA9BE9C3E9AB66E18"), ImGuiTableColumnFlags.WidthFixed, Scale(50f));
                            UiNative.TableSetupColumn(UiLocale.Native("SA688D83AE8586526"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
                            UiNative.TableSetupColumn(UiLocale.Native("S2E5FFE2CA6851003"), ImGuiTableColumnFlags.WidthFixed, Scale(60f));
                            UiNative.TableHeadersRow();

                            foreach (var item in stackedRetItems)
                            {
                                ImGui.TableNextRow();
                                ImGui.TableNextColumn(); ImGui.Text(item.Name);
                                ImGui.TableNextColumn(); ImGui.Text(UiLocale.FormatKey("S9D58D099BBDD310C", item.Qty));
                                ImGui.TableNextColumn();
                                if (item.Hq) ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("SA688D83AE8586526"));
                                else ImGui.TextDisabled("-");
                                ImGui.TableNextColumn(); ImGui.TextDisabled($"{item.Id}");
                            }
                        }
                    }
                }
                else
                {
                    ImGui.TextDisabled(UiLocale.Get("SC73223506E8427EB"));
                }

                ImGui.Spacing();
            }
        }
        else
        {
            // ── Flat combined listings + inventory when checkbox is off ──
            if (cachedListings.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.FormatKey("SF965BCF31BC65565", cachedListings.Count));
                ImGui.Spacing();

                using (var listingTable = ImRaii.Table("ListingTable", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, ScaledVector(0f, 200f)))
                {
                    if (listingTable.Success)
                    {
                        UiNative.TableSetupColumn(UiLocale.Native("S4D4BEB05CB06CB8A"), ImGuiTableColumnFlags.WidthFixed, Scale(120f));
                        UiNative.TableSetupColumn(UiLocale.Native("S652BCC3A47842889"), ImGuiTableColumnFlags.WidthStretch);
                        UiNative.TableSetupColumn(UiLocale.Native("SA9BE9C3E9AB66E18"), ImGuiTableColumnFlags.WidthFixed, Scale(40f));
                        UiNative.TableSetupColumn(UiLocale.Native("SA688D83AE8586526"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
                        UiNative.TableSetupColumn(UiLocale.Native("S14F6248D714CA9C7"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                        UiNative.TableSetupColumn(UiLocale.Native("SC9B3C38247F744E1"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                        UiNative.TableHeadersRow();

                        foreach (var l in cachedListings)
                        {
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn(); ImGui.TextDisabled(l.RetainerName);
                            ImGui.TableNextColumn(); ImGui.Text(l.ItemName);
                            ImGui.TableNextColumn(); ImGui.Text($"{l.Quantity}");
                            ImGui.TableNextColumn();
                            if (l.IsHq) ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("SA688D83AE8586526"));
                            else ImGui.TextDisabled("-");
                            ImGui.TableNextColumn(); ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", l.UnitPrice));
                            ImGui.TableNextColumn(); ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", (ulong)l.UnitPrice * (ulong)l.Quantity));
                        }
                    }
                }
            }
            else
            {
                ImGui.Spacing();
                ImGui.TextDisabled(UiLocale.Get("SB78B07226640BD2E"));
            }

            if (cachedRetainerItems.Count > 0)
            {
                var stackedFlatItems = cachedRetainerItems
                    .GroupBy(i => (i.RetainerName, i.ItemName, i.ItemId, i.IsHq))
                    .Select(g => (Retainer: g.Key.RetainerName, Name: g.Key.ItemName, Id: g.Key.ItemId, Hq: g.Key.IsHq, Qty: g.Sum(i => i.Quantity)))
                    .OrderBy(i => i.Retainer, LocalizedText.Comparer).ThenBy(i => i.Name, LocalizedText.Comparer)
                    .ToList();

                ImGui.Spacing();
                ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.FormatKey("SC03A80AD728B58F9", stackedFlatItems.Count, cachedRetainerItems.Sum(i => i.Quantity)));
                ImGui.Spacing();

                using (var retInvTable = ImRaii.Table("RetainerInvTable", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate, ScaledVector(0f, 250f)))
                {
                    if (retInvTable.Success)
                    {
                        UiNative.TableSetupColumn(UiLocale.Native("S4D4BEB05CB06CB8A"), ImGuiTableColumnFlags.WidthFixed, Scale(120f));
                        UiNative.TableSetupColumn(UiLocale.Native("S652BCC3A47842889"), ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort);
                        UiNative.TableSetupColumn(UiLocale.Native("SA9BE9C3E9AB66E18"), ImGuiTableColumnFlags.WidthFixed, Scale(50f));
                        UiNative.TableSetupColumn(UiLocale.Native("SA688D83AE8586526"), ImGuiTableColumnFlags.WidthFixed, Scale(30f));
                        UiNative.TableSetupColumn(UiLocale.Native("S2E5FFE2CA6851003"), ImGuiTableColumnFlags.WidthFixed, Scale(60f));
                        UiNative.TableHeadersRow();

                        var retSortSpecs = ImGui.TableGetSortSpecs();
                        if (retSortSpecs.SpecsCount > 0)
                        {
                            unsafe
                            {
                                var spec = retSortSpecs.Specs;
                                var asc = spec.SortDirection == ImGuiSortDirection.Ascending;
                                stackedFlatItems.Sort((a, b) =>
                                {
                                    int cmp = spec.ColumnIndex switch
                                    {
                                        0 => LocalizedText.Compare(a.Retainer, b.Retainer),
                                        1 => LocalizedText.Compare(a.Name, b.Name),
                                        2 => a.Qty.CompareTo(b.Qty),
                                        3 => a.Hq.CompareTo(b.Hq),
                                        4 => a.Id.CompareTo(b.Id),
                                        _ => 0,
                                    };
                                    return asc ? cmp : -cmp;
                                });
                            }
                        }

                        foreach (var item in stackedFlatItems)
                        {
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn(); ImGui.TextDisabled(item.Retainer);
                            ImGui.TableNextColumn(); ImGui.Text(item.Name);
                            ImGui.TableNextColumn(); ImGui.Text(UiLocale.FormatKey("S9D58D099BBDD310C", item.Qty));
                            ImGui.TableNextColumn();
                            if (item.Hq) ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("SA688D83AE8586526"));
                            else ImGui.TextDisabled("-");
                            ImGui.TableNextColumn(); ImGui.TextDisabled($"{item.Id}");
                        }
                    }
                }
            }
            else
            {
                ImGui.Spacing();
                ImGui.TextDisabled(UiLocale.Get("S41498B44BAAD02FF"));
            }
        }
    }

}
