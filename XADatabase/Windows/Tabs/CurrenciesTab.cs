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
/// CurrenciesTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  Currencies Tab
    // ───────────────────────────────────────────────
    private void DrawCurrenciesTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("SD079EE92C1CB3559"));
        if (!tab.Success)
            return;

        ImGui.Spacing();

        var playerState = plugin.Services.PlayerState;
        var displayCurrencies = BuildCurrencyDisplayEntries();
        if (!playerState.IsLoaded && displayCurrencies.Count == 0)
        {
            ImGui.TextColored(new Vector4(1.0f, 0.6f, 0.0f, 1.0f), UiLocale.Get("S1CA35476452FA3E7"));
            return;
        }

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("SD079EE92C1CB3559"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (displayCurrencies.Count == 0)
        {
            ImGui.TextDisabled(UiLocale.Get("S44BC32C787166B66"));
            return;
        }

        string currentCategory = string.Empty;

        using (var table = ImRaii.Table("CurrencyTable", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            if (table.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("S3AC1A9EC4FA7A9FA"), ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("S49E96D7CDF58069C"), ImGuiTableColumnFlags.WidthFixed, Scale(120f));
                UiNative.TableSetupColumn(UiLocale.Native("S1257AC04471DB97B"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                UiNative.TableHeadersRow();

                foreach (var entry in displayCurrencies)
                {
                    // Category separator row
                    if (entry.Category != currentCategory)
                    {
                        currentCategory = entry.Category;
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(new Vector4(0.15f, 0.15f, 0.25f, 1.0f)));
                        ImGui.TextColored(new Vector4(0.6f, 0.8f, 1.0f, 1.0f), UiLocale.T(currentCategory));
                        ImGui.TableNextColumn();
                        ImGui.TableNextColumn();
                    }

                    ImGui.TableNextRow();

                    ImGui.TableNextColumn();
                    ImGui.Text($"  {entry.Name}");

                    ImGui.TableNextColumn();
                    if (entry.Amount > 0)
                    {
                        // Gold color for gil, white for others
                        if (entry.IsGilLike)
                            ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", entry.Amount));
                        else
                            ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", entry.Amount));
                    }
                    else
                    {
                        ImGui.TextDisabled("0");
                    }

                    ImGui.TableNextColumn();
                    if (entry.Cap > 0 && entry.Cap < 999_999_999)
                    {
                        var ratio = (float)entry.Amount / entry.Cap;
                        if (ratio >= 0.95f)
                            ImGui.TextColored(new Vector4(1.0f, 0.3f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", entry.Cap));
                        else
                            ImGui.TextDisabled(UiLocale.FormatKey("SDB3BB14865C18617", entry.Cap));
                    }
                    else
                    {
                        ImGui.TextDisabled("-");
                    }
                }
            }
        }

    }

}
