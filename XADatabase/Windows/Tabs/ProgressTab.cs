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
/// ProgressTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  Progress Tab
    // ───────────────────────────────────────────────
    private void DrawProgressTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("S4664827F8E890192"));
        if (!tab.Success)
            return;

        ImGui.Spacing();

        DrawAetheryteProgress();

        // ── Collections ──
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S9F9FEADE761D22F3"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (cachedCollections.Count > 0)
        {
            using (var collTable = ImRaii.Table("CollectionsTable", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
            {
                if (collTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("S292C06F0045A45D0"), ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableSetupColumn(UiLocale.Native("S531C7B28ABF27600"), ImGuiTableColumnFlags.WidthFixed, Scale(80f));
                    UiNative.TableSetupColumn(UiLocale.Native("SC9B3C38247F744E1"), ImGuiTableColumnFlags.WidthFixed, Scale(80f));
                    UiNative.TableSetupColumn(UiLocale.Native("S4664827F8E890192"), ImGuiTableColumnFlags.WidthFixed, Scale(120f));
                    UiNative.TableHeadersRow();

                    foreach (var c in cachedCollections)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.Text(UiLocale.T(c.Category));
                        ImGui.TableNextColumn(); ImGui.Text($"{c.Unlocked}");
                        ImGui.TableNextColumn(); ImGui.TextDisabled($"{c.Total}");
                        ImGui.TableNextColumn();
                        if (c.Total > 0)
                        {
                            var pct = (float)c.Unlocked / c.Total;
                            ImGui.ProgressBar(pct, new Vector2(-1, 0), UiLocale.FormatKey("SF5B7D7E61AF50E53", pct));
                        }
                        else
                        {
                            ImGui.TextDisabled("-");
                        }
                    }
                }
            }
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("S64F9F54E398A68A7"));
        }

        // ── Active Quests ──
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.FormatKey("S0ACC30AEC7D696BD", cachedQuests.Count));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (cachedQuests.Count > 0)
        {
            using (var questTable = ImRaii.Table("QuestTable", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, ScaledVector(0f, 300f)))
            {
                if (questTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("S233259128DB1F0C0"), ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableSetupColumn(UiLocale.Native("S8E6A6CCA7AAE1D1E"), ImGuiTableColumnFlags.WidthFixed, Scale(50f));
                    UiNative.TableSetupColumn(UiLocale.Native("S3843971DCFDEE508"), ImGuiTableColumnFlags.WidthFixed, Scale(60f));
                    UiNative.TableHeadersRow();

                    foreach (var q in cachedQuests)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.Text(q.Name);
                        ImGui.TableNextColumn(); ImGui.Text($"{q.Sequence}");
                        ImGui.TableNextColumn(); ImGui.TextDisabled($"{q.QuestId}");
                    }
                }
            }
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("SD9D4CE98764A7DBA"));
        }

        if (cachedQuests.Count > 0 && viewingContentId.HasValue)
        {
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f),
                UiLocale.Get("S3E285014A42B0382"));
        }

        // ── MSQ Progress ──
        ImGui.Spacing();
        ImGui.Spacing();
        if (cachedMsqMilestones.Count > 0)
        {
            var completed = cachedMsqMilestones.Count(m => m.IsComplete);
            var total = cachedMsqMilestones.Count;
            var pct = total > 0 ? (float)completed / total : 0f;

            ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.FormatKey("S85EC36BE2B0206C2", completed, total));
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.ProgressBar(pct, new Vector2(-1, 0), UiLocale.FormatKey("SF5B7D7E61AF50E53", pct));
            ImGui.Spacing();

            // Group by expansion
            string? currentExpansion = null;
            using (var msqTable = ImRaii.Table("MsqTable", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, ScaledVector(0f, 350f)))
            {
                if (msqTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("S9E86248CF2351E38"), ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableSetupColumn(UiLocale.Native("S0447FE78FFB9F4B1"), ImGuiTableColumnFlags.WidthFixed, Scale(120f));
                    UiNative.TableSetupColumn(UiLocale.Native("S920E413C7D411B61"), ImGuiTableColumnFlags.WidthFixed, Scale(60f));
                    UiNative.TableHeadersRow();

                    foreach (var m in cachedMsqMilestones)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        if (m.IsComplete)
                            ImGui.TextColored(new Vector4(0.2f, 1.0f, 0.2f, 1.0f), m.Label);
                        else
                            ImGui.TextDisabled(m.Label);

                        ImGui.TableNextColumn();
                        if (m.Expansion != currentExpansion)
                        {
                            ImGui.Text(m.Expansion);
                            currentExpansion = m.Expansion;
                        }

                        ImGui.TableNextColumn();
                        if (m.IsComplete)
                            ImGui.TextColored(new Vector4(0.2f, 1.0f, 0.2f, 1.0f), UiLocale.Get("S11A6767D5674C7E4"));
                        else
                            ImGui.TextDisabled("---");
                    }
                }
            }
        }
        else
        {
            ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S447D874CC591CFF2"));
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.TextDisabled(UiLocale.Get("SBB5153D6568D6F9E"));
        }
    }

    // ───────────────────────────────────────────────
    //  Dashboard Tab (Cross-Character)
    // ───────────────────────────────────────────────

    // Dashboard row cache for sorting
    private struct DashRow
    {
        public string Name, World, Server, Region, FcName, LastSeen;
        public long Gil, RetainerGil, FcChestGil, MarketValue;
        public int Retainers, Listings, VenturesReady, LeveAllowances;
        public ulong ContentId;
        public Dictionary<string, JobDisplayEntry> Jobs;
    }

    // Job abbreviations for dashboard columns — matches in-game order
    private static readonly string[] DashJobAbbrevs = {
        "PLD", "WAR", "DRK", "GNB",
        "WHM", "SCH", "AST", "SGE",
        "MNK", "DRG", "NIN", "SAM", "RPR", "VPR", "BST",
        "BRD", "MCH", "DNC",
        "BLM", "SMN", "RDM", "PCT", "BLU",
        "CRP", "BSM", "ARM", "GSM", "LTW", "WVR", "ALC", "CUL",
        "MIN", "BTN", "FSH",
    };

    private struct CollRow
    {
        public string Location, Name;
        public int MountsU, MountsT, MinionsU, MinionsT, OrchU, OrchT, TtU, TtT;
    }

    private struct MsqRow
    {
        public string Location, Name;
        public int Completed, Total;
        public float Percent;
    }

    private bool HasAutoRetainer()
    {
        try
        {
            return plugin.Services.PluginInterface.InstalledPlugins
                .Any(p => p.InternalName == "AutoRetainer" && p.IsLoaded);
        }
        catch { return false; }
    }

}
