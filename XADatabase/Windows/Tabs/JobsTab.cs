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
/// JobsTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  Jobs Tab — Compact single-view, all roles visible
    // ───────────────────────────────────────────────

    // Two-column role layout pairs — all shown in one view
    private static readonly (string Left, string Right)[] JobPairs =
    {
        ("Tank", "Healer"),
        ("Melee DPS", "Ranged DPS"),
        (null!, "Caster DPS"),
        ("Crafter", "Gatherer"),
    };

    private void DrawJobsTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("S2F17A0F8D518E491"));
        if (!tab.Success)
            return;

        ImGui.Spacing();

        var playerState = plugin.Services.PlayerState;
        if (!playerState.IsLoaded && cachedJobs.Count == 0)
        {
            ImGui.TextColored(new Vector4(1.0f, 0.6f, 0.0f, 1.0f), UiLocale.Get("S1CA35476452FA3E7"));
            return;
        }

        if (cachedJobs.Count == 0)
        {
            ImGui.TextDisabled(UiLocale.Get("S209974C6B8500116"));
            return;
        }

        var displayedJobs = JobAvailability.Project(cachedJobs);
        foreach (var (leftCat, rightCat) in JobPairs)
        {
            var leftJobs = leftCat != null ? displayedJobs.Where(j => j.Category == leftCat).ToList() : new List<JobDisplayEntry>();
            var rightJobs = rightCat != null ? displayedJobs.Where(j => j.Category == rightCat).ToList() : new List<JobDisplayEntry>();
            var maxRows = Math.Max(leftJobs.Count, rightJobs.Count);
            if (maxRows == 0) continue;

            using var pairTable = ImRaii.Table($"JobPair_{leftCat}_{rightCat}", 2, ImGuiTableFlags.None);
            if (!pairTable.Success) continue;

            UiNative.TableSetupColumn(UiLocale.Native("S58EB9032E3BB83F0"), ImGuiTableColumnFlags.WidthStretch);
            UiNative.TableSetupColumn(UiLocale.Native("S883361D5D682A157"), ImGuiTableColumnFlags.WidthStretch);

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            if (leftCat != null && leftJobs.Count > 0)
                DrawJobRoleGroup(leftCat, leftJobs);

            ImGui.TableNextColumn();
            if (rightCat != null && rightJobs.Count > 0)
                DrawJobRoleGroup(rightCat, rightJobs);
        }
    }

    private void DrawJobRoleGroup(string category, List<JobDisplayEntry> jobs)
    {
        // Role header with icon-like prefix
        var headerColor = category switch
        {
            "Tank" => new Vector4(0.3f, 0.5f, 1.0f, 1.0f),
            "Healer" => new Vector4(0.3f, 0.9f, 0.3f, 1.0f),
            "Melee DPS" => new Vector4(0.9f, 0.3f, 0.3f, 1.0f),
            "Ranged DPS" => new Vector4(0.9f, 0.3f, 0.3f, 1.0f),
            "Caster DPS" => new Vector4(0.9f, 0.3f, 0.3f, 1.0f),
            "Crafter" => new Vector4(0.8f, 0.6f, 0.2f, 1.0f),
            "Gatherer" => new Vector4(0.2f, 0.7f, 0.4f, 1.0f),
            _ => new Vector4(0.8f, 0.8f, 0.8f, 1.0f),
        };

        // Display name mapping to match in-game
        var displayName = category switch
        {
            "Ranged DPS" => UiLocale.Get("SBC8C83215FD632BB"),
            "Caster DPS" => UiLocale.Get("S9118F978E38C3A8A"),
            "Crafter" => UiLocale.Get("S51CC35F461DF8E5D"),
            "Gatherer" => UiLocale.Get("S9A6E12C4DEC2A93D"),
            _ => UiLocale.T(category),
        };

        ImGui.TextColored(headerColor, displayName);
        ImGui.Spacing();

        using (var rows = ImRaii.Table($"JobRows_{category}", 4, ImGuiTableFlags.None))
        {
            if (!rows.Success)
                return;

            UiNative.TableSetupColumn(UiLocale.Native("SAD617A0FDD57E3F4"), ImGuiTableColumnFlags.WidthStretch);
            UiNative.TableSetupColumn(UiLocale.Native("S06A1AD637E7F4FBA"), ImGuiTableColumnFlags.WidthStretch);
            UiNative.TableSetupColumn(UiLocale.Native("S4664827F8E890192"), ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("100.0%").X);
            UiNative.TableSetupColumn(UiLocale.Native("S1709305C9FA966D1"), ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("100?").X);

            foreach (var job in jobs)
            {
                var progress = JobExperienceProgress.For(job);
                var tooltip = $"{GetJobAvailabilityTooltip(job)}\n{progress.TooltipDisplay}";
                var levelText = job.IsAvailable
                    ? $"{job.Level}{(job.IsUnknown ? "?" : string.Empty)}"
                    : job.IsUnknown ? "?" : "-";
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (job.IsAvailable)
                    ImGui.Text(job.Name);
                else
                    ImGui.TextDisabled(job.Name);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(tooltip);

                ImGui.TableNextColumn();
                var barHeight = Scale(4f);
                var progressColor = progress.IsCapped
                    ? new Vector4(0.3f, 0.8f, 0.45f, 1f)
                    : progress.IsKnown ? new Vector4(0.85f, 0.65f, 0.2f, 1f) : new Vector4(0.35f, 0.35f, 0.35f, 1f);
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + MathF.Max(0f, (ImGui.GetTextLineHeight() - barHeight) * 0.5f));
                using (ImRaii.PushColor(ImGuiCol.PlotHistogram, progressColor))
                    ImGui.ProgressBar(progress.Fraction, new Vector2(-1f, barHeight), string.Empty);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(tooltip);

                ImGui.TableNextColumn();
                // Keep long unknown/locked explanations in the tooltip so narrow columns stay compact.
                var progressText = progress.IsKnown ? progress.LabelDisplay : "-";
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0f, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(progressText).X));
                if (progress.IsKnown)
                    ImGui.Text(progressText);
                else
                    ImGui.TextDisabled(progressText);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(tooltip);

                ImGui.TableNextColumn();
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0f, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(levelText).X));
                var levelCap = job.LevelCap > 0 ? job.LevelCap : JobLevelCaps.ForAbbreviation(job.Abbreviation);
                if (!job.IsAvailable)
                    ImGui.TextDisabled(levelText);
                else if (levelCap > 0 && job.Level >= levelCap)
                    ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), levelText);
                else
                    ImGui.Text(levelText);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(tooltip);
            }
        }

        ImGui.Spacing();
    }

    private static string GetJobAvailabilityTooltip(JobDisplayEntry job)
    {
        var label = job.IsAvailable ? UiLocale.FormatKey("S2E758749DACA0A50", job.Name, job.Level) : job.Name;
        if (job.IsUnknown)
            return UiLocale.FormatKey("S4ECF199A726B8C02", label);
        if (job.IsBaseClass)
            return UiLocale.FormatKey("S1C4C09864D40CE96", label, job.CanonicalAbbreviation);
        if (job.UnlockEvidence == JobUnlockEvidence.CrystalObserved)
            return UiLocale.FormatKey("S68FA606EF31A34A9", label);
        if (job.UnlockEvidence == JobUnlockEvidence.CrystalAbsent)
            return UiLocale.FormatKey("SC6E26D849FA4605D", label);
        return job.IsAvailable ? label : UiLocale.FormatKey("SC208ED8EADE47B2E", label);
    }

}
