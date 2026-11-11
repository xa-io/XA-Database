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
/// DashboardTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    private const float DashboardComparisonSectionHeight = 300f;
    private readonly DashboardSelection dashboardSelection = new();
    private IReadOnlyList<DashboardColumn>? dashboardColumns;
    private bool dashboardMultiDelete;
    private string dashboardActionStatus = string.Empty;
    private DateTime dashboardActionStatusExpiry;

    private void DrawDashboardTab()
    {
        var comparisonSectionHeight = Scale(DashboardComparisonSectionHeight);

        using var tab = UiNative.TabScope(UiLocale.Native("S67B696468610B879"));
        if (!tab.Success)
            return;

        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S96C413A437B0EF16"));

        if (knownCharacters.Count == 0)
            knownCharacters = GetVisibleCharacters();

        if (knownCharacters.Count == 0)
        {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            if (!string.IsNullOrEmpty(dashboardActionStatus) && DateTime.UtcNow < dashboardActionStatusExpiry)
                ImGui.TextWrapped(DisplayUiMessage(dashboardActionStatus));
            ImGui.TextDisabled(UiLocale.Get("SF516BD9A92A2DE05"));
            return;
        }

        static string BuildLocationLabel(XaCharacterSnapshotData snapshot)
        {
            var parts = new[] { snapshot.Row.Region, snapshot.Row.Datacenter, snapshot.Row.World }
                .Where(part => !string.IsNullOrWhiteSpace(part));
            var label = string.Join(" / ", parts);
            return string.IsNullOrWhiteSpace(label) ? "-" : label;
        }

        // Build sortable row data
        var snapshotLookup = GetDashboardSnapshotCache();
        var rows = new List<DashRow>(knownCharacters.Count);
        var snapshotMap = new Dictionary<ulong, XaCharacterSnapshotData>();
        var inventoryUsage = new Dictionary<ulong, DashboardInventoryUsage>();
        long totalGil = 0, totalRetainerGil = 0, totalFcChestGil = 0, totalMarketValue = 0;
        int totalRetainers = 0, totalListings = 0, totalVenturesReady = 0, totalLeveAllowances = 0;

        foreach (var ch in knownCharacters)
        {
            if (!snapshotLookup.TryGetValue(ch.ContentId, out var snapshot))
                continue;

            snapshotMap[ch.ContentId] = snapshot;
            inventoryUsage[ch.ContentId] = DashboardInventoryUsage.From(snapshot.InventorySummaries);

            long charGil = snapshot.Row.Gil;
            long retainerGil = snapshot.Row.RetainerGil;
            long fcChestGil = snapshot.FreeCompany?.FcGil ?? 0;
            long marketVal = snapshot.Listings.Sum(l => (long)l.UnitPrice * l.Quantity);
            int venturesReady = snapshot.Retainers.Count(r => r.VentureStatus == "Complete");

            totalGil += charGil;
            totalRetainerGil += retainerGil;
            totalFcChestGil += fcChestGil;
            totalMarketValue += marketVal;
            totalRetainers += snapshot.Retainers.Count;
            totalListings += snapshot.Listings.Count;
            totalVenturesReady += venturesReady;
            totalLeveAllowances += JournalCollector.GetLeveAllowances(snapshot.Currencies) ?? 0;

            var jobDict = new Dictionary<string, JobDisplayEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in JobAvailability.Project(ResolveStoredJobs(snapshot)))
            {
                if (!string.IsNullOrEmpty(job.CanonicalAbbreviation))
                    jobDict[job.CanonicalAbbreviation] = job;
            }

            rows.Add(new DashRow
            {
                Name = snapshot.Row.CharacterName, World = snapshot.Row.World, Server = snapshot.Row.Datacenter, Region = snapshot.Row.Region, Gil = charGil, RetainerGil = retainerGil, FcChestGil = fcChestGil,
                MarketValue = marketVal, Retainers = snapshot.Retainers.Count,
                Listings = snapshot.Listings.Count, VenturesReady = venturesReady,
                LeveAllowances = JournalCollector.GetLeveAllowances(snapshot.Currencies) ?? 0,
                FcName = snapshot.FreeCompany?.Name ?? snapshot.Row.FcName ?? "-", LastSeen = snapshot.Row.UpdatedUtc,
                ContentId = ch.ContentId, Jobs = jobDict,
            });
        }

        var columns = dashboardColumns ??= DashboardColumns.Create(DashJobAbbrevs);
        ulong[] pendingBatchDelete = [];
        var visibleTargets = dashboardSelection.VisibleTargets(rows.Select(row => row.ContentId));
        ImGui.SameLine();
        if (UiNative.Button(dashboardMultiDelete ? UiLocale.Native("SB34D7B18C0DBEE86") : UiLocale.Native("S1946586C33C10399")))
        {
            dashboardMultiDelete = !dashboardMultiDelete;
            if (!dashboardMultiDelete)
                dashboardSelection.Clear();
        }
        if (dashboardMultiDelete)
        {
            ImGui.SameLine();
            var canDelete = ImGui.GetIO().KeyCtrl && visibleTargets.Length > 0;
            PushDeleteButtonColors(canDelete);
            ImGui.BeginDisabled(!canDelete);
            if (UiNative.Button(string.Format(UiLocale.Native("S13952D2410E51108"), visibleTargets.Length), display: UiLocale.FormatKey("S7E7E49EADBB41ADC", visibleTargets.Length)))
                pendingBatchDelete = visibleTargets;
            ImGui.EndDisabled();
            PopDeleteButtonColors();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(UiLocale.Get("SDBA11490683A59BB"));
        }
        ImGui.SameLine();
        DrawDashboardColumnMenu(columns);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        if (dashboardMultiDelete)
        {
            if (UiNative.Button(UiLocale.Native("SD1EC69E64B9609D0")))
                foreach (var row in rows)
                    dashboardSelection.Set(row.ContentId, true);
            ImGui.SameLine();
            if (UiNative.Button(UiLocale.Native("SC52FF5EA803D5775")))
                dashboardSelection.Clear();
            ImGui.TextWrapped(UiLocale.Get("S3506578D2291738A"));
            var hiddenSelection = dashboardSelection.Count - dashboardSelection.VisibleTargets(rows.Select(row => row.ContentId)).Length;
            if (hiddenSelection > 0)
                ImGui.TextDisabled(UiLocale.FormatKey("SEFA8C4D583534C3D", hiddenSelection));
        }
        if (!string.IsNullOrEmpty(dashboardActionStatus) && DateTime.UtcNow < dashboardActionStatusExpiry)
            ImGui.TextWrapped(DisplayUiMessage(dashboardActionStatus));
        ImGui.Spacing();

        var visibleColumns = DashboardColumns.Visible(columns, plugin.Configuration.DashboardHiddenColumns);
        var deleteModifierHeld = IsDeleteModifierHeld();
        ulong? pendingDeleteContentId = null;
        string pendingDeleteLabel = string.Empty;
        (ulong ContentId, ulong FcId)? pendingFcGilReset = null;

        using (var dashTable = ImRaii.Table("DashboardTable", visibleColumns.Count,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.ScrollX
            | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate | ImGuiTableFlags.NoSavedSettings,
            new Vector2(0, comparisonSectionHeight)))
        {
            if (dashTable.Success)
            {
                foreach (var column in visibleColumns)
                {
                    var flags = ImGuiTableColumnFlags.WidthFixed;
                    if (column.SortColumn == 0)
                        flags |= ImGuiTableColumnFlags.DefaultSort;
                    if (column.SortColumn < 0)
                        flags |= ImGuiTableColumnFlags.NoSort;
                    UiNative.TableSetupColumn(column.Label, flags, Scale(column.Width), column.UserId);
                }
                ImGui.TableSetupScrollFreeze(1, 1);
                UiNative.TableHeadersRow();

                // Apply sorting
                var sortSpecs = ImGui.TableGetSortSpecs();
                if (sortSpecs.SpecsDirty)
                    sortSpecs.SpecsDirty = false;
                if (sortSpecs.SpecsCount > 0)
                {
                    unsafe
                    {
                        var spec = sortSpecs.Specs;
                        var col = (short)DashboardColumns.SortColumnFor(visibleColumns, spec.ColumnUserID);
                        var asc = spec.SortDirection == ImGuiSortDirection.Ascending;
                        rows.Sort((a, b) =>
                        {
                            int cmp;
                            if (col == 14 + DashJobAbbrevs.Length)
                                cmp = DashboardInventoryUsage.Compare(inventoryUsage[a.ContentId], inventoryUsage[b.ContentId]);
                            else if (col >= 14 && col < 14 + DashJobAbbrevs.Length)
                            {
                                var jobName = DashJobAbbrevs[col - 14];
                                var aLv = a.Jobs != null && a.Jobs.TryGetValue(jobName, out var av) && av.IsAvailable ? av.Level : 0;
                                var bLv = b.Jobs != null && b.Jobs.TryGetValue(jobName, out var bv) && bv.IsAvailable ? bv.Level : 0;
                                cmp = aLv.CompareTo(bLv);
                            }
                            else
                            {
                                cmp = col switch
                                {
                                    0 => LocalizedText.Compare(a.Name, b.Name),
                                    1 => LocalizedText.Compare(a.World, b.World),
                                    2 => LocalizedText.Compare(a.Server, b.Server),
                                    3 => LocalizedText.Compare(a.Region, b.Region),
                                    4 => a.Gil.CompareTo(b.Gil),
                                    5 => a.RetainerGil.CompareTo(b.RetainerGil),
                                    6 => a.FcChestGil.CompareTo(b.FcChestGil),
                                    7 => a.MarketValue.CompareTo(b.MarketValue),
                                    8 => a.Retainers.CompareTo(b.Retainers),
                                    9 => a.Listings.CompareTo(b.Listings),
                                    10 => a.VenturesReady.CompareTo(b.VenturesReady),
                                    11 => a.LeveAllowances.CompareTo(b.LeveAllowances),
                                    12 => LocalizedText.Compare(a.FcName, b.FcName),
                                    13 => string.Compare(a.LastSeen, b.LastSeen, StringComparison.Ordinal),
                                    _ => 0,
                                };
                            }
                            return asc ? cmp : -cmp;
                        });
                    }
                }

                foreach (var row in rows)
                {
                    ImGui.TableNextRow();
                    foreach (var column in visibleColumns)
                    {
                        if (!ImGui.TableNextColumn())
                            continue;
                        switch (column.SortColumn)
                        {
                            case -1:
                            case 0:
                                DrawDashboardCharacterCell(row, column.SortColumn == 0, deleteModifierHeld,
                                    ref pendingDeleteContentId, ref pendingDeleteLabel);
                                break;
                            case 1: ImGui.Text(row.World); break;
                            case 2: ImGui.Text(row.Server); break;
                            case 3: ImGui.Text(row.Region); break;
                            case 4: ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", row.Gil)); break;
                            case 5: ImGui.Text(UiLocale.FormatKey("SDB3BB14865C18617", row.RetainerGil)); break;
                            case 6:
                                var gilCellStartX = ImGui.GetCursorPosX();
                                var gilCellWidth = ImGui.GetContentRegionAvail().X;
                                if (row.FcChestGil > 0)
                                    ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.3f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", row.FcChestGil));
                                else
                                    ImGui.TextDisabled("0");
                                var fcId = snapshotMap[row.ContentId].FreeCompany?.FcId ?? 0;
                                var deleteButtonWidth = ImGui.CalcTextSize(UiLocale.Get("S4B68AB3847FEDA7D")).X + (ImGui.GetStyle().FramePadding.X * 2f);
                                var resetButtonX = gilCellStartX + MathF.Max(
                                    ImGui.CalcTextSize(UiLocale.FormatKey("SDB3BB14865C18617", row.FcChestGil)).X + ImGui.GetStyle().ItemSpacing.X,
                                    gilCellWidth - deleteButtonWidth);
                                ImGui.SameLine();
                                ImGui.SetCursorPosX(resetButtonX);
                                ImGui.BeginDisabled(fcId == 0 || row.FcChestGil == 0);
                                if (UiNative.SmallButton(string.Format(UiLocale.Native("S7F59C153ADE65324"), row.ContentId), display: UiLocale.FormatKey("S4B68AB3847FEDA7D", row.ContentId)))
                                    pendingFcGilReset = (row.ContentId, fcId);
                                ImGui.EndDisabled();
                                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                                    ImGui.SetTooltip(fcId == 0
                                        ? UiLocale.Get("SA6694466BC38DF28")
                                        : UiLocale.Get("SF70265942B7EE22A"));
                                break;
                            case 7:
                                if (row.MarketValue > 0)
                                    ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.FormatKey("SDB3BB14865C18617", row.MarketValue));
                                else
                                    ImGui.TextDisabled("-");
                                break;
                            case 8: ImGui.Text($"{row.Retainers}"); break;
                            case 9: ImGui.Text($"{row.Listings}"); break;
                            case 10:
                                if (row.VenturesReady > 0)
                                    ImGui.TextColored(new Vector4(0.3f, 1.0f, 0.5f, 1.0f), $"{row.VenturesReady}");
                                else
                                    ImGui.TextDisabled("0");
                                break;
                            case 11: ImGui.Text($"{row.LeveAllowances}"); break;
                            case 12: ImGui.Text(row.FcName); break;
                            case 13: ImGui.TextDisabled(row.LastSeen); break;
                            default:
                                if (column.Key == DashboardColumns.InventoryKey)
                                {
                                    var usage = inventoryUsage[row.ContentId];
                                    if (usage.IsKnown)
                                        ImGui.Text($"{usage.UsedSlots}/{usage.TotalSlots}");
                                    else
                                        ImGui.TextDisabled("-");
                                    if (ImGui.IsItemHovered())
                                        ImGui.SetTooltip(usage.IsKnown
                                            ? UiLocale.FormatKey("S1E199471B45D7087", usage.UsedSlots, usage.FreeSlots, usage.TotalSlots)
                                            : UiLocale.Get("S1B0337AFAE9C42F4"));
                                }
                                else
                                    DrawDashboardJobCell(row, DashJobAbbrevs[column.SortColumn - 14]);
                                break;
                        }
                    }
                }

                ImGui.TableNextRow();
                var totalInventory = inventoryUsage.Values.Where(usage => usage.IsKnown).ToArray();
                foreach (var column in visibleColumns)
                {
                    if (!ImGui.TableNextColumn())
                        continue;
                    var text = column.SortColumn switch
                    {
                        -1 or 0 => UiLocale.Get("SAB2882C86465B1DA"),
                        1 => $"{rows.Count}",
                        4 => $"{totalGil:N0}",
                        5 => $"{totalRetainerGil:N0}",
                        6 => $"{totalFcChestGil:N0}",
                        7 => $"{totalMarketValue:N0}",
                        8 => $"{totalRetainers}",
                        9 => $"{totalListings}",
                        10 => $"{totalVenturesReady}",
                        11 => $"{totalLeveAllowances}",
                        _ => string.Empty,
                    };
                    if (column.Key == DashboardColumns.InventoryKey)
                        text = totalInventory.Length == rows.Count && rows.Count > 0
                            ? $"{totalInventory.Sum(usage => (long)usage.UsedSlots)}/{totalInventory.Sum(usage => (long)usage.TotalSlots)}"
                            : "-";
                    if (!string.IsNullOrEmpty(text))
                        ImGui.TextColored(new Vector4(1.0f, 0.9f, 0.4f, 1.0f), text);
                }
            }
        }

        if (pendingFcGilReset.HasValue)
            ResetDashboardFreeCompanyGil(pendingFcGilReset.Value.ContentId, pendingFcGilReset.Value.FcId);

        if (pendingBatchDelete.Length > 0)
        {
            if (DeleteCharacterSnapshots(pendingBatchDelete, out var errorMessage))
            {
                dashboardSelection.Remove(pendingBatchDelete);
                SetDashboardActionStatus(RememberUiMessage(UiMessage.Format("S852DB814C30CACC0", pendingBatchDelete.Length)));
            }
            else
                SetDashboardActionStatus(RememberUiMessage(UiMessage.Format("SB2BFEB1B9ADA2E3D", CaptureUiMessage(errorMessage))));
        }
        else if (pendingDeleteContentId.HasValue)
        {
            if (DeleteCharacterSnapshot(pendingDeleteContentId.Value, pendingDeleteLabel, out var errorMessage))
            {
                dashboardSelection.Remove([pendingDeleteContentId.Value]);
                SetDashboardActionStatus(RememberUiMessage(UiMessage.Format("S54E8726E32A86885", pendingDeleteLabel)));
            }
            else
                SetDashboardActionStatus(RememberUiMessage(UiMessage.Format("SB2BFEB1B9ADA2E3D", CaptureUiMessage(errorMessage))));
        }

        // ── MSQ Comparison ──
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("SEF1E91348DADBE69"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var msqRows = new List<MsqRow>(knownCharacters.Count);
        foreach (var ch in knownCharacters)
        {
            if (!snapshotMap.TryGetValue(ch.ContentId, out var snapshot))
                continue;

            var milestones = snapshot.MsqMilestones;
            if (milestones.Count == 0)
                continue;

            var completed = milestones.Count(m => m.IsComplete);
            var total = milestones.Count;
            var pct = total > 0 ? (float)completed / total : 0f;

            msqRows.Add(new MsqRow
            {
                Location = BuildLocationLabel(snapshot),
                Name = snapshot.Row.CharacterName,
                Completed = completed,
                Total = total,
                Percent = pct,
            });
        }

        using (var msqCompTable = ImRaii.Table("MsqCompTable", 4,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate,
            new Vector2(0, comparisonSectionHeight)))
        {
            if (msqCompTable.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("SD011043D0E341B67"), ImGuiTableColumnFlags.WidthFixed, Scale(200f));
                UiNative.TableSetupColumn(UiLocale.Native("S1405A63E8A78B85C"), ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("S4664827F8E890192"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                UiNative.TableSetupColumn(UiLocale.Native("SE8B89A4B72C1832E"), ImGuiTableColumnFlags.WidthFixed, Scale(140f));
                ImGui.TableSetupScrollFreeze(0, 1);
                UiNative.TableHeadersRow();

                var msqSortSpecs = ImGui.TableGetSortSpecs();
                if (msqSortSpecs.SpecsDirty)
                    msqSortSpecs.SpecsDirty = false;
                if (msqSortSpecs.SpecsCount > 0)
                {
                    unsafe
                    {
                        var spec = msqSortSpecs.Specs;
                        var asc = spec.SortDirection == ImGuiSortDirection.Ascending;
                        msqRows.Sort((a, b) =>
                        {
                            int cmp = spec.ColumnIndex switch
                            {
                                0 => LocalizedText.Compare(a.Location, b.Location),
                                1 => LocalizedText.Compare(a.Name, b.Name),
                                2 => a.Completed != b.Completed ? a.Completed.CompareTo(b.Completed) : a.Total.CompareTo(b.Total),
                                3 => a.Percent.CompareTo(b.Percent),
                                _ => 0,
                            };
                            return asc ? cmp : -cmp;
                        });
                    }
                }

                foreach (var row in msqRows)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text(row.Location);
                    ImGui.TableNextColumn(); ImGui.Text(row.Name);
                    ImGui.TableNextColumn(); ImGui.Text($"{row.Completed}/{row.Total}");
                    ImGui.TableNextColumn(); ImGui.ProgressBar(row.Percent, new Vector2(-1, 0), UiLocale.FormatKey("SEA7289B581086653", row.Percent));
                }
            }
        }

        // ── Collection Comparison ──
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("SE93901090AB95988"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Build sortable collection rows
        var collRows = new List<CollRow>(knownCharacters.Count);
        foreach (var ch in knownCharacters)
        {
            if (!snapshotMap.TryGetValue(ch.ContentId, out var snapshot))
                continue;

            var cols = snapshot.Collections;
            var mounts = cols.Find(c => c.Category == "Mounts");
            var minions = cols.Find(c => c.Category == "Minions");
            var orch = cols.Find(c => c.Category == "Orchestrion");
            var tt = cols.Find(c => c.Category == "TT Cards");

            collRows.Add(new CollRow
            {
                Location = BuildLocationLabel(snapshot),
                Name = ch.Name,
                MountsU = mounts?.Unlocked ?? 0, MountsT = mounts?.Total ?? 0,
                MinionsU = minions?.Unlocked ?? 0, MinionsT = minions?.Total ?? 0,
                OrchU = orch?.Unlocked ?? 0, OrchT = orch?.Total ?? 0,
                TtU = tt?.Unlocked ?? 0, TtT = tt?.Total ?? 0,
            });
        }

        using (var collCompTable = ImRaii.Table("CollCompTable", 6,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate,
            new Vector2(0, comparisonSectionHeight)))
        {
            if (collCompTable.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("SD011043D0E341B67"), ImGuiTableColumnFlags.WidthFixed, Scale(200f));
                UiNative.TableSetupColumn(UiLocale.Native("S1405A63E8A78B85C"), ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("S0DF9565AAC93AF7A"), ImGuiTableColumnFlags.WidthFixed, Scale(70f));
                UiNative.TableSetupColumn(UiLocale.Native("S97948DFAFA91968A"), ImGuiTableColumnFlags.WidthFixed, Scale(70f));
                UiNative.TableSetupColumn(UiLocale.Native("S8F5DE833433F41F2"), ImGuiTableColumnFlags.WidthFixed, Scale(80f));
                UiNative.TableSetupColumn(UiLocale.Native("SCE415759F2178383"), ImGuiTableColumnFlags.WidthFixed, Scale(70f));
                ImGui.TableSetupScrollFreeze(0, 1);
                UiNative.TableHeadersRow();

                // Apply sorting — always sort since row data is rebuilt each frame
                var sortSpecs = ImGui.TableGetSortSpecs();
                if (sortSpecs.SpecsDirty)
                    sortSpecs.SpecsDirty = false;
                if (sortSpecs.SpecsCount > 0)
                {
                    unsafe
                    {
                        var spec = sortSpecs.Specs;
                        var col = spec.ColumnIndex;
                        var asc = spec.SortDirection == ImGuiSortDirection.Ascending;
                        collRows.Sort((a, b) =>
                        {
                            int cmp = col switch
                            {
                                0 => LocalizedText.Compare(a.Location, b.Location),
                                1 => LocalizedText.Compare(a.Name, b.Name),
                                2 => a.MountsU.CompareTo(b.MountsU),
                                3 => a.MinionsU.CompareTo(b.MinionsU),
                                4 => a.OrchU.CompareTo(b.OrchU),
                                5 => a.TtU.CompareTo(b.TtU),
                                _ => 0,
                            };
                            return asc ? cmp : -cmp;
                        });
                    }
                }

                foreach (var cr in collRows)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text(cr.Location);
                    ImGui.TableNextColumn(); ImGui.Text(cr.Name);
                    ImGui.TableNextColumn(); ImGui.Text(cr.MountsT > 0 ? $"{cr.MountsU}/{cr.MountsT}" : "-");
                    ImGui.TableNextColumn(); ImGui.Text(cr.MinionsT > 0 ? $"{cr.MinionsU}/{cr.MinionsT}" : "-");
                    ImGui.TableNextColumn(); ImGui.Text(cr.OrchT > 0 ? $"{cr.OrchU}/{cr.OrchT}" : "-");
                    ImGui.TableNextColumn(); ImGui.Text(cr.TtT > 0 ? $"{cr.TtU}/{cr.TtT}" : "-");
                }
            }
        }
    }

    private void DrawDashboardColumnMenu(IReadOnlyList<DashboardColumn> columns)
    {
        if (UiNative.Button(UiLocale.Native("S53AADE77CD69A77B")))
            ImGui.OpenPopup("DashboardColumnVisibility");
        if (!ImGui.BeginPopup("DashboardColumnVisibility"))
            return;

        if (UiNative.Button(UiLocale.Native("SFC601080C7F26A25")))
        {
            plugin.Configuration.DashboardHiddenColumns = new();
            plugin.Configuration.Save();
        }
        ImGui.Separator();
        using (var columnList = ImRaii.Child("DashboardColumnChoices", new Vector2(Scale(230f), Scale(350f))))
        {
            if (columnList.Success)
            {
                foreach (var column in columns)
                {
                    var visible = plugin.Configuration.DashboardHiddenColumns?.Contains(column.Key) != true;
                    if (UiNative.Checkbox($"{column.Label}##DashboardColumn{column.Key}", ref visible, display: UiLocale.T(column.Label)))
                    {
                        plugin.Configuration.DashboardHiddenColumns = DashboardColumns.SetVisible(
                            columns, plugin.Configuration.DashboardHiddenColumns, column.Key, visible);
                        plugin.Configuration.Save();
                    }
                }
            }
        }
        ImGui.EndPopup();
    }

    private void DrawDashboardCharacterCell(DashRow row, bool showName, bool deleteModifierHeld,
        ref ulong? pendingDeleteContentId, ref string pendingDeleteLabel)
    {
        var start = ImGui.GetCursorScreenPos();
        var startX = ImGui.GetCursorPosX();
        var width = ImGui.GetContentRegionAvail().X;
        var style = ImGui.GetStyle();
        var deleteWidth = ImGui.CalcTextSize(UiLocale.Get("S4B68AB3847FEDA7D")).X + style.FramePadding.X * 2f;
        var selectionWidth = dashboardMultiDelete ? ImGui.GetFrameHeight() + style.ItemSpacing.X : 0f;
        var controlsWidth = selectionWidth + deleteWidth;
        var nameWidth = showName ? MathF.Max(0f, width - controlsWidth - style.ItemSpacing.X) : 0f;
        if (showName)
        {
            var drawList = ImGui.GetWindowDrawList();
            drawList.PushClipRect(start, new Vector2(start.X + nameWidth, start.Y + ImGui.GetFrameHeight()), true);
            drawList.AddText(new Vector2(start.X, start.Y + (dashboardMultiDelete ? style.FramePadding.Y : 0f)),
                ImGui.GetColorU32(ImGuiCol.Text), row.Name);
            drawList.PopClipRect();
            ImGui.Dummy(new Vector2(nameWidth, ImGui.GetTextLineHeight()));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(UiLocale.FormatKey("SBE302FBE8D2665C1", row.Name, row.World, row.ContentId));
            ImGui.SameLine();
        }
        ImGui.SetCursorPosX(startX + MathF.Max(0f, width - controlsWidth));
        if (dashboardMultiDelete)
        {
            var selected = dashboardSelection.Contains(row.ContentId);
            if (ImGui.Checkbox($"##DashboardSelect{row.ContentId}", ref selected))
                dashboardSelection.Set(row.ContentId, selected);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(UiLocale.FormatKey("SA28C0B434AC17106", row.Name, row.World, row.ContentId));
            ImGui.SameLine();
        }
        PushDeleteButtonColors(deleteModifierHeld);
        ImGui.BeginDisabled(!deleteModifierHeld);
        if (UiNative.SmallButton(string.Format(UiLocale.Native("SD04360B5BD29DF13"), row.ContentId), display: UiLocale.FormatKey("S4B68AB3847FEDA7D", row.ContentId)))
        {
            pendingDeleteContentId = row.ContentId;
            pendingDeleteLabel = $"{row.Name} @ {row.World}";
        }
        ImGui.EndDisabled();
        PopDeleteButtonColors();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(UiLocale.FormatKey("S83C59C259ABE3D4D", row.Name, row.World, row.ContentId));
    }

    private static void DrawDashboardJobCell(DashRow row, string job)
    {
        if (row.Jobs == null || !row.Jobs.TryGetValue(job, out var displayed))
        {
            ImGui.TextDisabled("-");
            return;
        }
        var levelText = displayed.IsAvailable
            ? $"{(displayed.IsBaseClass ? displayed.Abbreviation + " " : string.Empty)}{displayed.Level}{(displayed.IsUnknown ? "?" : string.Empty)}"
            : displayed.IsUnknown ? "?" : "-";
        var levelCap = displayed.LevelCap > 0 ? displayed.LevelCap : JobLevelCaps.ForAbbreviation(job);
        if (!displayed.IsAvailable)
            ImGui.TextDisabled(levelText);
        else if (levelCap > 0 && displayed.Level >= levelCap)
            ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.0f, 1.0f), levelText);
        else
            ImGui.Text(levelText);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(GetJobAvailabilityTooltip(displayed));
    }

    private void SetDashboardActionStatus(string message)
    {
        dashboardActionStatus = message;
        dashboardActionStatusExpiry = DateTime.UtcNow.AddSeconds(10);
        SetSettingsStatus(message);
    }
}
