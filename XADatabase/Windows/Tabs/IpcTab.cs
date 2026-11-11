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
/// IpcTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  [?] Tab — IPC Reference
    // ───────────────────────────────────────────────
    private void DrawIpcTab()
    {
        using var tab = ImRaii.TabItem("[?]");
        if (!tab.Success)
            return;

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S03BD054B237A0FA2"));
        ImGui.TextDisabled(UiLocale.Get("S4A9B23D374CE9E81"));
        ImGui.TextDisabled(UiLocale.Get("S6483AFB893DF7A10"));
        ImGui.TextDisabled(UiLocale.FormatKey("S671F419BF85C14C4", IpcContractInfo.CurrentVersion));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // ── Actions ──
        ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f), UiLocale.Get("SFF8059DC6752AFDD"));
        ImGui.Spacing();

        if (ImGui.BeginTable("IpcActions", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            UiNative.TableSetupColumn(UiLocale.Native("SCE4683E7013A18CD"), ImGuiTableColumnFlags.WidthFixed, Scale(220f));
            UiNative.TableSetupColumn(UiLocale.Native("SBAADDF70FB5D432B"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
            UiNative.TableSetupColumn(UiLocale.Native("S526E0087CC3F254D"));
            UiNative.TableHeadersRow();

            DrawIpcRow("XA.Database.Save", "Action", UiLocale.Get("S03C9B82737C0DF5D"));
            DrawIpcRow("XA.Database.Refresh", "Action", UiLocale.Get("S4C8A829502398E99"));

            ImGui.EndTable();
        }

        ImGui.Spacing();

        // ── Queries ──
        ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f), UiLocale.Get("S80D2E18C7DA9F0BE"));
        ImGui.Spacing();

        if (ImGui.BeginTable("IpcQueries", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            UiNative.TableSetupColumn(UiLocale.Native("SCE4683E7013A18CD"), ImGuiTableColumnFlags.WidthFixed, Scale(260f));
            UiNative.TableSetupColumn(UiLocale.Native("S16DCAA923F16B449"), ImGuiTableColumnFlags.WidthFixed, Scale(80f));
            UiNative.TableSetupColumn(UiLocale.Native("S526E0087CC3F254D"));
            UiNative.TableHeadersRow();

            DrawIpcRow("XA.Database.IsReady", "bool", UiLocale.Get("SE437ADAA5C9E502E"));
            DrawIpcRow("XA.Database.GetVersion", "string", UiLocale.FormatKey("S083BEEC45F76779E", PluginVersion));
            DrawIpcRow("XA.Database.GetDbPath", "string", UiLocale.Get("S7E172801E508DA80"));
            DrawIpcRow("XA.Database.GetCharacterName", "string", UiLocale.Get("S45940AC335FC57E7"));
            DrawIpcRow("XA.Database.GetGil", "int", UiLocale.Get("S4DA2492FA9719447"));
            DrawIpcRow("XA.Database.GetRetainerGil", "long", UiLocale.Get("S97217056314E4E3D"));
            DrawIpcRow("XA.Database.GetFcInfo", "string", UiLocale.Get("S8E80C529A5DB2577"));
            DrawIpcRow("XA.Database.GetFcName", "string", UiLocale.Get("S80642E10D85E4D7C"));
            DrawIpcRow("XA.Database.GetFcTag", "string", UiLocale.Get("S48562ECDA3E4EFD0"));
            DrawIpcRow("XA.Database.GetFcPoints", "int", UiLocale.Get("SD320934FCE8B9E7E"));
            DrawIpcRow("XA.Database.GetPlotInfo", "string", UiLocale.Get("SB12E2712E9E99A3B"));
            DrawIpcRow("XA.Database.GetPersonalPlotInfo", "string", UiLocale.Get("SE42E8D06685543A4"));
            DrawIpcRow("XA.Database.GetApartment", "string", UiLocale.Get("S2676BF381EE13782"));
            DrawIpcRow("XA.Database.GetCharacterSummaryJson", "string", UiLocale.Get("S375FFF2A00EE036D"));
            DrawIpcRow("XA.Database.GetAccountCharacterListJson", "string", UiLocale.Get("S24FF89F3339695A5"));
            DrawIpcRow("XA.Database.GetLastSnapshotResultJson", "string", UiLocale.Get("S0CE2743388FBD34E"));
            DrawIpcRow("XA.Database.SearchItems", "string", UiLocale.Get("SE04C2DDD2A5361F4"));
            DrawIpcRow("XA.Database.GetMatchingCharactersForItems", "string", UiLocale.Get("S422D450805E4CCBB"));
            DrawIpcRow("XA.Database.SearchCurrentCharacterItemsJson", "string", UiLocale.Get("S4871794EF5B3AFB7"));
            DrawIpcRow("XA.Database.SearchCharacterStorageItemsJson", "string", UiLocale.Get("S37E79233BBF51010"));
            DrawIpcRow("XA.Database.GetCharacterAetherytesJson", "string", UiLocale.Get("SEC46D9C8A33336BE"));
            DrawIpcRow("XA.Database.GetAllCharacterAetherytesJson", "string", UiLocale.Get("S8F49852F940E97B4"));
            DrawIpcRow("XA.Database.HasAetheryte", "bool", UiLocale.Get("S85E27073CA94E136"));
            DrawIpcRow("XA.Database.CharacterHasAetheryte", "bool", UiLocale.Get("S0965D75E592D495F"));

            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.TextWrapped(UiLocale.Get("S6D4037A75F32C071"));
        ImGui.Spacing();
        ImGui.TextWrapped(UiLocale.Get("S507AB8B48C587489"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S5D8CF52C1C4EC7CA"));
        ImGui.Spacing();
        ImGui.TextDisabled("var save = pluginInterface.GetIpcSubscriber<object>(\"XA.Database.Save\");");
        ImGui.TextDisabled("var isReady = pluginInterface.GetIpcSubscriber<bool>(\"XA.Database.IsReady\");");
        ImGui.TextDisabled("var searchCurrent = pluginInterface.GetIpcSubscriber<string, string>(\"XA.Database.SearchCurrentCharacterItemsJson\");");
        ImGui.TextDisabled("var storage = pluginInterface.GetIpcSubscriber<string, string>(\"XA.Database.SearchCharacterStorageItemsJson\");");
        ImGui.TextDisabled("var result = storage.InvokeFunc(\"{\\\"contentId\\\":0,\\\"itemIds\\\":[3572]}\");");
        ImGui.TextDisabled("var hasAetheryte = pluginInterface.GetIpcSubscriber<uint, bool>(\"XA.Database.HasAetheryte\");");
        ImGui.TextDisabled("var characterHasAetheryte = pluginInterface.GetIpcSubscriber<ulong, uint, bool>(\"XA.Database.CharacterHasAetheryte\");");
        ImGui.TextDisabled("if (isReady.InvokeFunc()) save.InvokeAction();");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextDisabled(UiLocale.FormatKey("S795415C55BAF7FF2", PluginVersion, IpcContractInfo.ChannelCount));
    }

    private static void DrawIpcRow(string channel, string type, string description)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(new Vector4(0.6f, 0.9f, 0.6f, 1.0f), channel);
        ImGui.TableNextColumn();
        ImGui.Text(type);
        ImGui.TableNextColumn();
        ImGui.TextWrapped(description);
    }

    /// <summary>
    /// Simplifies container names for grouped display.
    /// Combines Inventory1/2/3/4 → "Inventory", SaddleBag1/2 → "Saddlebag",
    /// RetainerPage1-7 → "Retainer Inventory", ArmouryXxx → "Armoury", etc.
    /// </summary>
    private static string SimplifyContainerName(string containerName)
    {
        if (string.IsNullOrEmpty(containerName)) return UiLocale.Get("SB764CDC0EAB71374");
        var lower = containerName.ToLowerInvariant();
        if (lower.StartsWith("inventory") && !lower.Contains("retainer") && !lower.Contains("buddy"))
            return UiLocale.Get("S758F487FE8E9FCC5");
        if (lower.StartsWith("saddlebag") || lower.Contains("inventorybuddy"))
            return UiLocale.Get("S71B1C74C486A5DCF");
        if (lower.StartsWith("premiumsaddlebag") || lower.StartsWith("premium saddlebag"))
            return UiLocale.Get("S72FA4473E6BE82AC");
        if (lower.StartsWith("retainerpage") || lower.StartsWith("retainer page"))
            return UiLocale.Get("S1746B763AC4CF9AE");
        if (lower.StartsWith("retainermarket"))
            return UiLocale.Get("S6E2BE98D70C994BC");
        if (lower.StartsWith("armoury") || lower.StartsWith("armory"))
            return UiLocale.Get("S3A30B2D3A311DF69");
        if (lower.StartsWith("equipped"))
            return UiLocale.Get("SC4DC8A3877A429EB");
        if (lower == "crystals")
            return UiLocale.Get("SB502B407719D0563");
        if (lower == "armoire")
            return UiLocale.Get("S032AE6EFD99CE8CC");
        if (lower == "glamour dresser")
            return UiLocale.Get("S916D58222506FD4C");
        return DisplayUiMessage(containerName);
    }

}
