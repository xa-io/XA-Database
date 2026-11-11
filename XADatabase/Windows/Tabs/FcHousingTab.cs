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
/// FcHousingTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  FC / Housing Tab
    // ───────────────────────────────────────────────
    private void DrawFcHousingTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("S2DEB1D151652B7C4"));
        if (!tab.Success)
            return;

        ImGui.Spacing();

        // ── Free Company Info ──
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S34C59B4CADD6ADD7"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Detect homeworld status for messaging
        bool isOnHomeworld = true;
        string currentWorldName = string.Empty;
        string homeWorldName = string.Empty;
        var localPlayer = plugin.Services.ObjectTable.LocalPlayer;
        if (localPlayer != null)
        {
            var currentWorldId = localPlayer.CurrentWorld.RowId;
            var homeWorldId = localPlayer.HomeWorld.RowId;
            isOnHomeworld = currentWorldId == homeWorldId;
            currentWorldName = localPlayer.CurrentWorld.Value.Name.ToString();
            homeWorldName = localPlayer.HomeWorld.Value.Name.ToString();
        }

        if (cachedFc != null)
        {
            // Show world-visit note if not on homeworld
            if (!isOnHomeworld && localPlayer != null)
            {
                ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f),
                    UiLocale.FormatKey("S448BF3E5DF1F6CF5", currentWorldName, homeWorldName));
                ImGui.Spacing();
            }

            using (var fcTable = ImRaii.Table("FcInfoTable", 2, ImGuiTableFlags.None))
            {
                if (fcTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("S0E66373F45DCF3DD"), ImGuiTableColumnFlags.WidthFixed, Scale(140f));
                    UiNative.TableSetupColumn(UiLocale.Native("S8E37953D23DACA5F"), ImGuiTableColumnFlags.WidthStretch);

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("SF9130E467E662842"));
                    ImGui.TableNextColumn(); ImGui.Text(cachedFc.Name);

                    if (cachedFc.Tag.Length > 0)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S1503916A2AB2B0FD"));
                        ImGui.TableNextColumn(); ImGui.Text($"«{cachedFc.Tag}»");
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("SA4130D7D2C3A137F"));
                    ImGui.TableNextColumn(); ImGui.Text($"{cachedFc.Rank}");

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S8C390FC9B9A05E4D"));
                    ImGui.TableNextColumn(); ImGui.Text(cachedFc.GrandCompanyName);

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S1044A4C056D0D685"));
                    ImGui.TableNextColumn();
                    ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), $"{cachedFc.OnlineMembers}");
                    ImGui.SameLine();
                    ImGui.TextDisabled($"/ {cachedFc.TotalMembers}");
                    ImGui.SameLine();
                    ImGui.TextDisabled(UiLocale.Get("S9D76144A3E2642B6"));

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S5755F23F674BD5DA"));
                    ImGui.TableNextColumn(); ImGui.Text(cachedFc.Master);

                    if (cachedFc.FcPoints > 0)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S7143F82330DF04E4"));
                        ImGui.TableNextColumn(); ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", cachedFc.FcPoints));
                    }

                    if (!string.IsNullOrEmpty(cachedFc.Estate))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("SBD07E6A93FEEC1A8"));
                        ImGui.TableNextColumn(); ImGui.Text(cachedFc.Estate);
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S5B4C12FBF94BF1C1"));
                    ImGui.TableNextColumn(); ImGui.TextDisabled($"{cachedFc.FcId}");
                }
            }
        }
        else
        {
            if (!isOnHomeworld && localPlayer != null)
            {
                ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f),
                    UiLocale.FormatKey("S8DACF2E422965C3D", currentWorldName, homeWorldName));
                ImGui.TextDisabled(UiLocale.Get("S1A1C75E2DECC063E"));
                ImGui.TextDisabled(UiLocale.Get("SF09E3D9BA4EFD3E8"));
            }
            else
            {
                ImGui.TextDisabled(UiLocale.Get("S6E0CA8814D4969C9"));
                ImGui.TextDisabled(UiLocale.Get("SE80688389CF0B99B"));
            }
        }

        // ── Personal Housing ──
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S09B7BF035BBDCCC6"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var sharedEstateEntries = cachedSharedEstates
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Trim())
            .Where(entry => entry.Length > 0)
            .GroupBy(entry => XaCharacterSnapshotRepository.StripHousingOwnerSuffix(entry), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        var personalEstateDisplay = XaCharacterSnapshotRepository.StripHousingOwnerSuffix(cachedPersonalEstate);
        var apartmentDisplay = XaCharacterSnapshotRepository.StripHousingOwnerSuffix(cachedApartment);

        if (!string.IsNullOrEmpty(personalEstateDisplay) || sharedEstateEntries.Count > 0 || !string.IsNullOrEmpty(apartmentDisplay))
        {
            using (var phTable = ImRaii.Table("PersonalHousingTable", 2, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
            {
                if (phTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("SBAADDF70FB5D432B"), ImGuiTableColumnFlags.WidthFixed, Scale(120f));
                    UiNative.TableSetupColumn(UiLocale.Native("S15B61974B2707A7B"), ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableHeadersRow();

                    if (!string.IsNullOrEmpty(personalEstateDisplay))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.Text(UiLocale.Get("S48E9FC2874B297FF"));
                        ImGui.TableNextColumn(); ImGui.Text(personalEstateDisplay);
                    }

                    foreach (var sharedEstate in sharedEstateEntries)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.Text(UiLocale.Get("SDD658E234182F543"));
                        ImGui.TableNextColumn(); ImGui.Text(sharedEstate);
                    }

                    if (!string.IsNullOrEmpty(apartmentDisplay))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.Text(UiLocale.Get("S3FC028FFBB163293"));
                        ImGui.TableNextColumn(); ImGui.Text(apartmentDisplay);
                    }
                }
            }
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("SE6CC224ED3E58C4F"));
        }

        // ── FC Members ──
        ImGui.Spacing();
        ImGui.Spacing();
        // Detect current player's content ID for self-online override
        var selfContentId = (!viewingContentId.HasValue && plugin.Services.PlayerState.IsLoaded)
            ? plugin.Services.PlayerState.ContentId : 0UL;
        var onlineCount = cachedFcMembers.Count(m => m.IsOnline || m.ContentId == selfContentId);
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f),
            cachedFcMembers.Count > 0
                ? UiLocale.FormatKey("S17A9D4874CD22875", onlineCount, cachedFcMembers.Count)
                : UiLocale.Get("SAB3AF211E9EEBBEC"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (cachedFcMembers.Count > 0)
        {
            using (var memberTable = ImRaii.Table("FcMembersTable", 5,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable,
                ScaledVector(0f, 250f)))
            {
                if (memberTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("SDCD1D5223F73B3A9"), ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableSetupColumn(UiLocale.Native("SA4130D7D2C3A137F"), ImGuiTableColumnFlags.WidthFixed, Scale(90f));
                    UiNative.TableSetupColumn(UiLocale.Native("SAD617A0FDD57E3F4"), ImGuiTableColumnFlags.WidthFixed, Scale(40f));
                    UiNative.TableSetupColumn(UiLocale.Native("S78AE647DC5544D22"), ImGuiTableColumnFlags.WidthFixed, Scale(90f));
                    UiNative.TableSetupColumn(UiLocale.Native("S920E413C7D411B61"), ImGuiTableColumnFlags.WidthFixed, Scale(55f));
                    ImGui.TableSetupScrollFreeze(0, 1);
                    UiNative.TableHeadersRow();

                    // Sort members
                    var sortedMembers = new List<FcMemberEntry>(cachedFcMembers);
                    var sortSpecs = ImGui.TableGetSortSpecs();
                    if (sortSpecs.SpecsDirty) sortSpecs.SpecsDirty = false;
                    if (sortSpecs.SpecsCount > 0)
                    {
                        unsafe
                        {
                            var spec = sortSpecs.Specs;
                            var col = spec.ColumnIndex;
                            var asc = spec.SortDirection == ImGuiSortDirection.Ascending;
                            sortedMembers.Sort((a, b) =>
                            {
                                int cmp = col switch
                                {
                                    0 => LocalizedText.Compare(a.Name, b.Name),
                                    1 => a.RankSort.CompareTo(b.RankSort),
                                    2 => LocalizedText.Compare(a.JobName, b.JobName),
                                    3 => LocalizedText.Compare(a.HomeWorldName, b.HomeWorldName),
                                    4 => a.OnlineStatus.CompareTo(b.OnlineStatus),
                                    _ => 0,
                                };
                                return asc ? cmp : -cmp;
                            });
                        }
                    }

                    foreach (var m in sortedMembers)
                    {
                        var isSelf = selfContentId != 0 && m.ContentId == selfContentId;
                        var isOnline = m.IsOnline || isSelf;

                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        if (isOnline)
                            ImGui.Text(m.Name);
                        else
                            ImGui.TextDisabled(m.Name);

                        ImGui.TableNextColumn();
                        ImGui.TextDisabled(GetFcMemberRankDisplayName(m));

                        ImGui.TableNextColumn();
                        if (isOnline && m.JobName.Length > 0)
                            ImGui.Text(m.JobName);
                        else
                            ImGui.TextDisabled(m.JobName.Length > 0 ? m.JobName : "-");

                        ImGui.TableNextColumn();
                        if (m.CurrentWorldName != m.HomeWorldName && m.CurrentWorldName.Length > 0)
                            ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f), m.CurrentWorldName);
                        else
                            ImGui.TextDisabled(m.HomeWorldName);

                        ImGui.TableNextColumn();
                        if (isOnline)
                            ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), UiLocale.Get("S0D21BD52022CA7F7"));
                        else
                            ImGui.TextDisabled(UiLocale.Get("SA1794783AAB72D20"));
                    }
                }
            }
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("S4A00629C1DFC0C81"));
            ImGui.TextDisabled(UiLocale.Get("SD2F0D818AF8ED861"));
        }

        // ── Squadron ──
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S2B8F7592D572F3B1"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (cachedSquadron != null && cachedSquadron.Members.Count > 0)
        {
            // Squadron summary
            using (var sqInfoTable = ImRaii.Table("SquadronInfoTable", 2, ImGuiTableFlags.None))
            {
                if (sqInfoTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("S0E66373F45DCF3DD"), ImGuiTableColumnFlags.WidthFixed, Scale(140f));
                    UiNative.TableSetupColumn(UiLocale.Native("S8E37953D23DACA5F"), ImGuiTableColumnFlags.WidthStretch);

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S1044A4C056D0D685"));
                    ImGui.TableNextColumn(); ImGui.Text($"{cachedSquadron.MemberCount}");

                    if (cachedSquadron.CurrentExpedition > 0)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S76988DD53306012C"));
                        ImGui.TableNextColumn();
                        ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f),
                            cachedSquadron.ExpeditionName.Length > 0 ? cachedSquadron.ExpeditionName : $"#{cachedSquadron.CurrentExpedition}");
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextDisabled(UiLocale.Get("S67BCB5484E24045A"));
                    ImGui.TableNextColumn();
                    ImGui.Text(UiLocale.FormatKey("S7AFBCC671BB57FC7", cachedSquadron.BonusPhysical, cachedSquadron.BonusMental, cachedSquadron.BonusTactical));
                }
            }

            ImGui.Spacing();

            // Squadron member table
            using (var sqTable = ImRaii.Table("SquadronMembersTable", 4,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg, new Vector2(0, 0)))
            {
                if (sqTable.Success)
                {
                    UiNative.TableSetupColumn(UiLocale.Native("SDCD1D5223F73B3A9"), ImGuiTableColumnFlags.WidthStretch);
                    UiNative.TableSetupColumn(UiLocale.Native("SAD617A0FDD57E3F4"), ImGuiTableColumnFlags.WidthFixed, Scale(40f));
                    UiNative.TableSetupColumn(UiLocale.Native("S1709305C9FA966D1"), ImGuiTableColumnFlags.WidthFixed, Scale(45f));
                    UiNative.TableSetupColumn(UiLocale.Native("S280E3D53BE822605"), ImGuiTableColumnFlags.WidthFixed, Scale(120f));
                    UiNative.TableHeadersRow();

                    foreach (var m in cachedSquadron.Members)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.Text(m.Name.Length > 0 ? m.Name : UiLocale.FormatKey("SFB320BF05EEC7E4E", m.ENpcResidentId));
                        ImGui.TableNextColumn(); ImGui.Text(m.ClassJobName.Length > 0 ? m.ClassJobName : $"{m.ClassJob}");
                        ImGui.TableNextColumn();
                        if (m.Level >= 60)
                            ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), $"{m.Level}");
                        else
                            ImGui.Text($"{m.Level}");
                        ImGui.TableNextColumn();
                        ImGui.TextDisabled(UiLocale.FormatKey("S803B341E8F8F1C12", m.MasteryIndependent, m.MasteryOffensive, m.MasteryDefensive, m.MasteryBalanced));
                    }
                }
            }
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("S10E656210459117A"));
            ImGui.TextDisabled(UiLocale.Get("SF2E8E71245A07260"));
        }

        // ── Airships / Submarines ──
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S88FACAB79F71E893"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (cachedVoyages != null && (cachedVoyages.Airships.Count > 0 || cachedVoyages.Submarines.Count > 0))
        {
            DrawVoyageTable(UiLocale.Native("S4AF86BA8F580244E"), cachedVoyages.Airships);
            if (cachedVoyages.Airships.Count > 0 && cachedVoyages.Submarines.Count > 0)
                ImGui.Spacing();
            DrawVoyageTable(UiLocale.Native("S358FD9EED262500E"), cachedVoyages.Submarines);
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("S86DB9BC63F5AFA74"));
            ImGui.TextDisabled(UiLocale.Get("SA8E05CD7F798AF14"));
        }
    }

    private void DrawVoyageTable(string label, List<VoyageEntry> entries)
    {
        if (entries.Count == 0) return;

        ImGui.Text($"{UiLocale.T(label)} ({entries.Count})");
        ImGui.Spacing();

        using var table = ImRaii.Table($"{label}VoyageTable", 9,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit);
        if (!table.Success) return;

        UiNative.TableSetupColumn(UiLocale.Native("S79689782061DEC13"), ImGuiTableColumnFlags.WidthFixed, Scale(40f));
        UiNative.TableSetupColumn(UiLocale.Native("SA4130D7D2C3A137F"), ImGuiTableColumnFlags.WidthFixed, Scale(40f));
        UiNative.TableSetupColumn(UiLocale.Native("SBDD254B65BAAC169"), ImGuiTableColumnFlags.WidthFixed, Scale(80f));
        UiNative.TableSetupColumn(UiLocale.Native("S920E413C7D411B61"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
        UiNative.TableSetupColumn(UiLocale.Native("SC89A0B1587027C5F"), ImGuiTableColumnFlags.WidthFixed, Scale(45f));
        UiNative.TableSetupColumn(UiLocale.Native("S70D5B5EA9CA0A258"), ImGuiTableColumnFlags.WidthFixed, Scale(45f));
        UiNative.TableSetupColumn(UiLocale.Native("S0D575EB6C04BD07B"), ImGuiTableColumnFlags.WidthFixed, Scale(45f));
        UiNative.TableSetupColumn(UiLocale.Native("S183888021889E822"), ImGuiTableColumnFlags.WidthFixed, Scale(45f));
        UiNative.TableSetupColumn(UiLocale.Native("S9489390AF58BFDD4"), ImGuiTableColumnFlags.WidthFixed, Scale(45f));
        UiNative.TableHeadersRow();

        foreach (var v in entries)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.Text($"#{v.Slot + 1}");
            ImGui.TableNextColumn(); ImGui.Text($"{v.RankId}");
            ImGui.TableNextColumn();
            if (!string.IsNullOrEmpty(v.BuildString) && !v.BuildString.Contains("?"))
                ImGui.Text(v.BuildString);
            else if (!string.IsNullOrEmpty(v.BuildString))
                ImGui.TextDisabled(v.BuildString);
            else
                ImGui.TextDisabled("—");

            ImGui.TableNextColumn();
            if (v.ReturnTime > 0)
            {
                var returnDt = DateTimeOffset.FromUnixTimeSeconds(v.ReturnTime);
                var remaining = returnDt - DateTimeOffset.UtcNow;
                if (remaining.TotalSeconds > 0)
                {
                    ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.2f, 1.0f),
                        UiLocale.FormatKey("SD426CE3B64412927", remaining.Hours, remaining.Minutes));
                }
                else
                {
                    ImGui.TextColored(new Vector4(0.2f, 1.0f, 0.2f, 1.0f), UiLocale.Get("S3610231FDCABED6D"));
                }
            }
            else
            {
                ImGui.TextDisabled(UiLocale.Get("SAB0171CA0494D441"));
            }

            ImGui.TableNextColumn(); ImGui.Text($"{v.Surveillance}");
            ImGui.TableNextColumn(); ImGui.Text($"{v.Retrieval}");
            ImGui.TableNextColumn(); ImGui.Text($"{v.Speed}");
            ImGui.TableNextColumn(); ImGui.Text($"{v.Range}");
            ImGui.TableNextColumn(); ImGui.Text($"{v.Favor}");
        }
    }

}
