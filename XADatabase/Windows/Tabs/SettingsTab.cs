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
/// SettingsTab — partial class split from MainWindow.
/// </summary>
public partial class MainWindow
{
    // ───────────────────────────────────────────────
    //  Settings Tab
    // ───────────────────────────────────────────────
    private void DrawSettingsTab()
    {
        using var tab = UiNative.TabScope(UiLocale.Native("S74A883A037BC227F"));
        if (!tab.Success)
            return;

        ulong? pendingDeleteContentId = null;
        var pendingDeleteLabel = string.Empty;

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S74A883A037BC227F"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.Text(UiLocale.Get("SFA7FE67124E94375"));
        var dbPath = plugin.DatabaseService.GetDbPath();
        ImGui.TextDisabled(dbPath);
        ImGui.Spacing();
        DrawDatabaseHealthSection();
        DrawLanguageSection();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S9450D833FA7707C7"));
        ImGui.Spacing();

        var openPluginOnLoad = plugin.Configuration.OpenPluginOnLoad;
        if (UiNative.Checkbox(UiLocale.Native("S07D88BC00368A01D"), ref openPluginOnLoad))
        {
            plugin.Configuration.OpenPluginOnLoad = openPluginOnLoad;
            plugin.Configuration.Save();
        }
        ImGui.TextDisabled(UiLocale.Get("S7E78D0A004E26AC9"));

        var showVersionInWindowTitle = plugin.Configuration.ShowVersionInWindowTitle;
        if (UiNative.Checkbox(UiLocale.Native("S820A3236DFFB92C2"), ref showVersionInWindowTitle))
        {
            plugin.Configuration.ShowVersionInWindowTitle = showVersionInWindowTitle;
            plugin.Configuration.ShowVersionInWindowTitleDefaultApplied = true;
            plugin.Configuration.Save();
        }
        ImGui.TextDisabled(UiLocale.Get("S3A16CAFE081E6899"));

        var honorAutoRetainerExclusions = plugin.Configuration.HonorAutoRetainerExclusions;
        if (UiNative.Checkbox(UiLocale.Native("S6EDC6879BEB0F393"), ref honorAutoRetainerExclusions))
        {
            plugin.Configuration.HonorAutoRetainerExclusions = honorAutoRetainerExclusions;
            plugin.Configuration.Save();
            plugin.CharacterVisibility.RequestRefresh();
        }
        ImGui.TextDisabled(UiLocale.Get("S9E6B716D97B704E2"));
        ImGui.TextDisabled(plugin.CharacterVisibility.StatusDisplay);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S49C266BAAAA70981"));
        ImGui.Spacing();

        var searchHoverTooltipEnabled = plugin.Configuration.SearchHoverTooltipEnabled;
        if (UiNative.Checkbox(UiLocale.Native("SACA1325D67104EA6"), ref searchHoverTooltipEnabled))
        {
            plugin.Configuration.SearchHoverTooltipEnabled = searchHoverTooltipEnabled;
            plugin.Configuration.Save();
        }
        ImGui.TextDisabled(UiLocale.Get("SA5B0296939B206E1"));
        ImGui.TextDisabled(plugin.ItemLocationTooltip.HookStatusDisplay);

        var hoverCharacterLimit = plugin.Configuration.SearchHoverTooltipCharacterLimit;
        ImGui.BeginDisabled(!searchHoverTooltipEnabled);
        ImGui.SetNextItemWidth(Scale(220f));
        if (UiNative.SliderInt(UiLocale.Native("S0A879412C6448035"), ref hoverCharacterLimit, 1, 25))
        {
            plugin.Configuration.SearchHoverTooltipCharacterLimit = hoverCharacterLimit;
            plugin.Configuration.Save();
        }
        ImGui.EndDisabled();
        ImGui.TextDisabled(UiLocale.Get("SA3E5F172F82C2317"));

        var searchItemContextMenuEnabled = plugin.Configuration.SearchItemContextMenuEnabled;
        if (UiNative.Checkbox(UiLocale.Native("SA9F1E35C9FE5517A"), ref searchItemContextMenuEnabled))
        {
            var applied = plugin.ItemSearchContextMenu.SetEnabled(searchItemContextMenuEnabled);
            plugin.Configuration.SearchItemContextMenuEnabled = applied;
            plugin.Configuration.Save();
        }
        ImGui.TextDisabled(UiLocale.Get("S5891F2684B4BF803"));
        ImGui.TextDisabled(plugin.ItemSearchContextMenu.StatusDisplay);

        // ── Auto-Save ──
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S7A9ED8ABF1F3B65C"));
        ImGui.Spacing();

        var autoSaveMin = plugin.Configuration.AutoSaveIntervalMinutes;
        ImGui.SetNextItemWidth(Scale(120f));
        if (UiNative.InputInt(UiLocale.Native("SB8DE8E60AD9E726A"), ref autoSaveMin))
        {
            if (autoSaveMin < 0) autoSaveMin = 0;
            if (autoSaveMin > 120) autoSaveMin = 120;
            plugin.Configuration.AutoSaveIntervalMinutes = autoSaveMin;
            plugin.Configuration.Save();
        }
        ImGui.TextDisabled(UiLocale.Get("SE2002A0014557FF5"));
        if (autoSaveMin > 0)
        {
            ImGui.TextDisabled(UiLocale.Get("S66165E484B3957E6"));
        }

        // ── Echo Notification ──
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S5E43BDA04CBE18C9"));
        ImGui.Spacing();

        var echoOnSave = plugin.Configuration.EchoOnSave;
        if (UiNative.Checkbox(UiLocale.Native("SED6CFB97F27724B6"), ref echoOnSave))
        {
            plugin.Configuration.EchoOnSave = echoOnSave;
            plugin.Configuration.Save();
        }
        ImGui.TextDisabled(UiLocale.Get("S2A4DA715AE8664CC"));

        // ── Session Task Log ──
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S78B72E20746EB54D"));
        ImGui.Spacing();

        if (UiNative.Checkbox(UiLocale.Native("S8CD8E0AEC1823106"), ref taskLogEnabled))
        {
            if (!taskLogEnabled)
                taskLogEntries.Clear();
        }
        ImGui.TextDisabled(UiLocale.Get("S63309DFF733861CB"));

        if (taskLogEnabled)
        {
            if (UiNative.Button(UiLocale.Native("S26FA09C5108A37FF")) && taskLogEntries.Count > 0)
                ImGui.SetClipboardText(string.Join(Environment.NewLine, taskLogEntries));
            ImGui.SameLine();
            if (UiNative.Button(UiLocale.Native("S22BE006BC3C8BD90")))
                taskLogEntries.Clear();

            using var taskLogChild = ImRaii.Child("XaDbTaskLog", ScaledVector(0f, 160f), true);
            if (taskLogChild.Success)
            {
                if (taskLogEntries.Count == 0)
                {
                    ImGui.TextDisabled(UiLocale.Get("SC73044BDFF3114B3"));
                }
                else
                {
                    foreach (var entry in taskLogEntries)
                        ImGui.TextWrapped(DisplayUiMessage(entry));
                }
            }
        }

        // ── Addon Watcher ──
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("SF0C2BAF16F0410E5"));
        ImGui.Spacing();

        var addonEnabled = plugin.Configuration.AddonWatcherEnabled;
        if (UiNative.Checkbox(UiLocale.Native("SFC35544112753F37"), ref addonEnabled))
        {
            plugin.Configuration.AddonWatcherEnabled = addonEnabled;
            plugin.Configuration.Save();
        }
        ImGui.TextDisabled(UiLocale.Get("S5A33F8409E586D79"));

        // Debug: show open addons
        ImGui.Spacing();
        var openAddons = plugin.AddonWatcher.GetOpenAddons();
        var transientOpen = openAddons.Where(a => !AddonWatcher.IsPersistent(a)).ToList();
        var persistentOpen = openAddons.Where(a => AddonWatcher.IsPersistent(a)).ToList();

        if (transientOpen.Count > 0)
        {
            ImGui.TextColored(new Vector4(0.4f, 1.0f, 0.4f, 1.0f), UiLocale.FormatKey("S29FF9B45C696DA94", transientOpen.Count));
            foreach (var a in transientOpen)
                ImGui.BulletText(a);
        }
        else
        {
            ImGui.TextDisabled(UiLocale.Get("SB1F76909EFB5D36B"));
        }

        if (persistentOpen.Count > 0)
        {
            ImGui.TextDisabled(UiLocale.FormatKey("S21DC5B0E7959DE56", persistentOpen.Count, string.Join(", ", persistentOpen)));
            ImGui.TextDisabled(UiLocale.Get("SFEDEB3DD3D6CBEC3"));
        }

        ImGui.Spacing();
        using (var trackedTree = UiNative.TreeScope(UiLocale.Native("S4A01B8185EA4577F")))
        {
            if (trackedTree.Success)
            {
                var trackedGroups = BuildTrackedAddonDisplayGroups();
                var trackedColumnCount = GetTrackedAddonColumnCount(ImGui.GetContentRegionAvail().X);
                var trackedColumns = BuildTrackedAddonColumns(trackedGroups, trackedColumnCount);

                // The table must close before the containing tree pops its ID.
                using var trackedTable = ImRaii.Table("TrackedAddonsColumns", trackedColumnCount, ImGuiTableFlags.SizingStretchSame);
                if (trackedTable.Success)
                {
                    for (var columnIndex = 0; columnIndex < trackedColumns.Count; columnIndex++)
                    {
                        ImGui.TableNextColumn();
                        foreach (var group in trackedColumns[columnIndex])
                        {
                            DrawTrackedAddonGroup(group, openAddons);
                            ImGui.Spacing();
                        }
                    }
                }
            }
        }

        // ── Export ──
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S3664895579F0A7E6"));
        ImGui.Spacing();

        var charLabel = viewingContentId.HasValue ? viewingCharName : "Current Character";
        var exportCharacter = knownCharacters.Find(character => character.ContentId == (viewingContentId ?? cacheOwnerContentId));
        var exportName = exportCharacter?.Name ?? cacheOwnerCharacterName;
        var exportWorld = exportCharacter?.World ?? (viewingContentId.HasValue ? string.Empty : ResolveCurrentHomeWorldName());
        var deleteModifierHeld = IsDeleteModifierHeld();
        var hasDeleteTarget = TryGetCurrentDeleteTarget(out var deleteTargetContentId, out var deleteTargetLabel);

        if (UiNative.Button(UiLocale.Native("SCF16C931E55C065E")))
        {
            try
            {
                var basePath = plugin.DatabaseService.GetDbDirectory();
                ExportService.WriteExport(basePath, charLabel, "currencies.csv", ExportService.ExportCurrenciesCsv(cachedCurrencies));
                ExportService.WriteExport(basePath, charLabel, "jobs.csv", ExportService.ExportJobsCsv(cachedJobs));
                ExportService.WriteExport(basePath, charLabel, "inventory.csv", ExportService.ExportInventoryCsv(cachedInventory));
                ExportService.WriteExport(basePath, charLabel, "items.csv", ExportService.ExportItemsCsv(cachedItems));
                ExportService.WriteExport(basePath, charLabel, "retainers.csv", ExportService.ExportRetainersCsv(cachedRetainers));
                ExportService.WriteExport(basePath, charLabel, "listings.csv", ExportService.ExportListingsCsv(cachedListings));
                ExportService.WriteExport(basePath, charLabel, "collections.csv", ExportService.ExportCollectionsCsv(cachedCollections));
                ExportService.WriteExport(basePath, charLabel, "quests.csv", ExportService.ExportQuestsCsv(cachedQuests));
                ExportService.WriteExport(basePath, charLabel, "aetherytes.csv", ExportService.ExportAetherytesCsv(
                    new[] { (exportName, exportWorld, cachedAetherytes) }));
                SetExportStatus(RememberUiMessage(UiMessage.Format("S97F1848D17CB68CE", charLabel)));
            }
            catch (Exception ex)
            {
                SetExportStatus(RememberUiMessage(UiMessage.Format("S4BAD2B4E3A4E9DAC", UiMessage.FromException(ex))));
                plugin.Services.Log.Error($"[XA] CSV export error: {ex}");
            }
        }

        ImGui.SameLine();

        if (UiNative.Button(UiLocale.Native("S3E54DB194EC53E8F")))
        {
            try
            {
                var basePath = plugin.DatabaseService.GetDbDirectory();
                var json = ExportService.ExportFullJson(
                    exportName, exportWorld,
                    cachedCurrencies, cachedJobs, cachedInventory, cachedItems,
                    cachedRetainers, cachedListings, cachedRetainerItems,
                    cachedFc, cachedCollections, cachedQuests, cachedAetherytes);
                ExportService.WriteExport(basePath, charLabel, "snapshot.json", json);
                SetExportStatus(RememberUiMessage(UiMessage.Format("SD8D42034D6422720", charLabel)));
            }
            catch (Exception ex)
            {
                SetExportStatus(RememberUiMessage(UiMessage.Format("S4BAD2B4E3A4E9DAC", UiMessage.FromException(ex))));
                plugin.Services.Log.Error($"[XA] JSON export error: {ex}");
            }
        }

        ImGui.Spacing();

        if (UiNative.Button(UiLocale.Native("S1D661D937F8F3E63")))
        {
            try
            {
                var basePath = plugin.DatabaseService.GetDbDirectory();
                var chars = GetVisibleCharacters();

                // Collect all character data for master CSVs
                var allCurr = new List<(string Name, string World, List<CurrencyEntry> Data)>();
                var allJobs = new List<(string Name, string World, List<JobDisplayEntry> Data)>();
                var allInv = new List<(string Name, string World, List<InventorySummary> Data)>();
                var allItems = new List<(string Name, string World, List<ContainerItemEntry> Data)>();
                var allRet = new List<(string Name, string World, List<RetainerEntry> Data)>();
                var allList = new List<(string Name, string World, List<RetainerListingEntry> Data)>();
                var allColl = new List<(string Name, string World, List<CollectionSummary> Data)>();
                var allQuest = new List<(string Name, string World, List<ActiveQuestEntry> Data)>();
                var allAetherytes = new List<(string Name, string World, AetheryteSnapshot Snapshot)>();

                foreach (var ch in chars)
                {
                    var snapshot = plugin.Snapshots.Get(ch.ContentId);
                    if (snapshot == null)
                        continue;

                    allCurr.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.Currencies));
                    allJobs.Add((snapshot.Row.CharacterName, snapshot.Row.World,
                        JobAvailability.Project(ResolveStoredJobs(snapshot))));
                    allInv.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.InventorySummaries));
                    allItems.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.AllItems));
                    allRet.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.Retainers));
                    allList.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.Listings));
                    allColl.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.Collections));
                    allQuest.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.ActiveQuests));
                    allAetherytes.Add((snapshot.Row.CharacterName, snapshot.Row.World, snapshot.Aetherytes));
                }

                ExportService.WriteExport(basePath, "all_characters", "currencies.csv",
                    ExportService.BuildMasterCsv("Category,Name,Amount,Cap", allCurr, ExportService.FmtCurrency));
                ExportService.WriteExport(basePath, "all_characters", "jobs.csv",
                    ExportService.BuildMasterCsv(ExportService.JobsCsvHeader, allJobs, ExportService.FmtJob));
                ExportService.WriteExport(basePath, "all_characters", "inventory.csv",
                    ExportService.BuildMasterCsv("Container,UsedSlots,TotalSlots", allInv, ExportService.FmtInventory));
                ExportService.WriteExport(basePath, "all_characters", "items.csv",
                    ExportService.BuildMasterCsv("Container,ItemName,ItemId,Quantity,IsHq,Slot", allItems, ExportService.FmtItem));
                ExportService.WriteExport(basePath, "all_characters", "retainers.csv",
                    ExportService.BuildMasterCsv("Name,Level,Gil,Items,MarketItems,Town,VentureStatus,VentureEta", allRet, ExportService.FmtRetainer));
                ExportService.WriteExport(basePath, "all_characters", "listings.csv",
                    ExportService.BuildMasterCsv("Retainer,ItemName,ItemId,Quantity,IsHq,UnitPrice,Total", allList, ExportService.FmtListing));
                ExportService.WriteExport(basePath, "all_characters", "collections.csv",
                    ExportService.BuildMasterCsv("Category,Unlocked,Total,Percent", allColl, ExportService.FmtCollection));
                ExportService.WriteExport(basePath, "all_characters", "quests.csv",
                    ExportService.BuildMasterCsv("QuestId,Name,Sequence", allQuest, ExportService.FmtQuest));
                ExportService.WriteExport(basePath, "all_characters", "aetherytes.csv",
                    ExportService.ExportAetherytesCsv(allAetherytes));

                SetExportStatus(RememberUiMessage(UiMessage.Format("S8F8D97D96A8ED13B", chars.Count)));
            }
            catch (Exception ex)
            {
                SetExportStatus(RememberUiMessage(UiMessage.Format("S4BAD2B4E3A4E9DAC", UiMessage.FromException(ex))));
                plugin.Services.Log.Error($"[XA] Export all CSV error: {ex}");
            }
        }

        ImGui.SameLine();

        if (UiNative.Button(UiLocale.Native("S68B3F4BFF6DE90AE")))
        {
            try
            {
                var dbDir = plugin.DatabaseService.GetDbDirectory();
                Process.Start(new ProcessStartInfo
                {
                    FileName = dbDir,
                    UseShellExecute = true,
                });
                SetSettingsStatus(RememberUiMessage(UiMessage.Format("S9BB0DFCBD9579255", dbDir)));
            }
            catch (Exception ex)
            {
                SetSettingsStatus(RememberUiMessage(UiMessage.Format("S0238F78295F749C2", UiMessage.FromException(ex))));
            }
        }

        ImGui.SameLine();
        PushDeleteButtonColors(deleteModifierHeld && hasDeleteTarget);
        ImGui.BeginDisabled(!deleteModifierHeld || !hasDeleteTarget);
        if (UiNative.Button(UiLocale.Native("S4A165D637D80B8B6")))
        {
            pendingDeleteContentId = deleteTargetContentId;
            pendingDeleteLabel = deleteTargetLabel;
        }
        ImGui.EndDisabled();
        PopDeleteButtonColors();

        if (ImGui.IsItemHovered())
        {
            if (!hasDeleteTarget)
                ImGui.SetTooltip(UiLocale.Get("SCB1AB2421A96749A"));
            else if (!deleteModifierHeld)
                ImGui.SetTooltip(UiLocale.Get("S376F5847F2D588D5"));
            else
                ImGui.SetTooltip(UiLocale.FormatKey("S2CD16D2BC96F4097", deleteTargetLabel));
        }

        ImGui.TextDisabled(hasDeleteTarget
            ? UiLocale.FormatKey("SAF888094231C6561", deleteTargetLabel)
            : UiLocale.Get("SCB1AB2421A96749A"));

        // Show export status message
        if (!string.IsNullOrEmpty(exportStatusMessage) && DateTime.UtcNow < exportStatusExpiry)
        {
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(0.4f, 1.0f, 0.4f, 1.0f), DisplayUiMessage(exportStatusMessage));
        }

        if (!string.IsNullOrEmpty(settingsHousingStatus) && DateTime.UtcNow < settingsHousingStatusExpiry)
        {
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(0.4f, 1.0f, 0.4f, 1.0f), DisplayUiMessage(settingsHousingStatus));
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        DrawSaveHistorySection();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextDisabled(UiLocale.FormatKey("SF0D747B84631FC18", Schema.CurrentVersion, Schema.CurrentSnapshotVersion));
        ImGui.TextDisabled("https://github.com/xa-io");

        DrawCharacterTrackingBlockList();
        if (pendingDeleteContentId.HasValue)
        {
            if (DeleteCharacterSnapshot(pendingDeleteContentId.Value, pendingDeleteLabel, out var errorMessage))
                SetSettingsStatus(RememberUiMessage(UiMessage.Format("S5C2018499FDF1500", pendingDeleteLabel)));
            else
                SetSettingsStatus(RememberUiMessage(UiMessage.Format("SB2BFEB1B9ADA2E3D", CaptureUiMessage(errorMessage))));
        }
    }

    private void DrawCharacterTrackingBlockList()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("S739E9786026D87D7"));
        ImGui.TextWrapped(UiLocale.Get("SE61D3A1625505269"));
        try
        {
            blockedCharacterRows ??= plugin.DatabaseService.GetBlockedCharacters();
        }
        catch (Exception ex)
        {
            ImGui.TextWrapped(UiLocale.FormatKey("S39B3F230AB71BEF4", UiMessage.FromException(ex).Display));
            return;
        }
        if (blockedCharacterRows.Count == 0)
        {
            ImGui.TextDisabled(UiLocale.Get("S9364D6EDC9C8CDB1"));
            return;
        }

        ulong? pendingUnblock = null;
        using (var table = ImRaii.Table("CharacterTrackingBlocks", 3,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
            ScaledVector(0f, Math.Min(240f, 56f + blockedCharacterRows.Count * 28f))))
        {
            if (table.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("S6B632DECB6D981B6"), ImGuiTableColumnFlags.WidthFixed, Scale(160f));
                UiNative.TableSetupColumn(UiLocale.Native("S1405A63E8A78B85C"), ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("S36B6CA1886195C93"), ImGuiTableColumnFlags.WidthFixed, Scale(80f));
                ImGui.TableSetupScrollFreeze(0, 1);
                UiNative.TableHeadersRow();
                foreach (var entry in blockedCharacterRows)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(entry.ContentId.ToString());
                    ImGui.TableNextColumn();
                    ImGui.Text($"{entry.Name} @ {entry.World}");
                    ImGui.TableNextColumn();
                    if (UiNative.SmallButton(string.Format(UiLocale.Native("S185C579B0659E4F1"), entry.ContentId), display: UiLocale.FormatKey("S712DA63171E0C9DE", entry.ContentId)))
                        pendingUnblock = entry.ContentId;
                }
            }
        }
        if (pendingUnblock.HasValue)
        {
            if (UnblockCharacterTracking(pendingUnblock.Value, out var errorMessage))
                SetSettingsStatus(RememberUiMessage(UiMessage.Key("SC86898B4947C86AC")));
            else
                SetSettingsStatus(RememberUiMessage(UiMessage.Format("S304A3AC2354ED715", CaptureUiMessage(errorMessage))));
        }
    }

    private void SetExportStatus(string message)
    {
        exportStatusMessage = message;
        exportStatusExpiry = DateTime.UtcNow.AddSeconds(8);
    }

    private static List<TrackedAddonDisplayGroup> BuildTrackedAddonDisplayGroups()
    {
        var groups = new List<TrackedAddonDisplayGroup>();

        foreach (var (category, addons) in AddonWatcher.GetPersistentGroups())
            groups.Add(new TrackedAddonDisplayGroup(category, addons, true));

        foreach (var (category, addons) in AddonWatcher.GetTransientGroups())
            groups.Add(new TrackedAddonDisplayGroup(category, addons, false));

        return groups;
    }

    private static int GetTrackedAddonColumnCount(float availableWidth)
    {
        if (availableWidth >= Scale(900f))
            return 3;

        if (availableWidth >= Scale(560f))
            return 2;

        return 1;
    }

    private static List<List<TrackedAddonDisplayGroup>> BuildTrackedAddonColumns(List<TrackedAddonDisplayGroup> groups, int columnCount)
    {
        var safeColumnCount = Math.Max(1, Math.Min(columnCount, groups.Count));
        var columns = new List<List<TrackedAddonDisplayGroup>>(safeColumnCount);
        var columnHeights = new int[safeColumnCount];

        for (var i = 0; i < safeColumnCount; i++)
            columns.Add(new List<TrackedAddonDisplayGroup>());

        foreach (var group in groups)
        {
            var targetColumn = 0;
            for (var i = 1; i < safeColumnCount; i++)
            {
                if (columnHeights[i] < columnHeights[targetColumn])
                    targetColumn = i;
            }

            columns[targetColumn].Add(group);
            columnHeights[targetColumn] += group.Addons.Length + 2;
        }

        return columns;
    }

    private static void DrawTrackedAddonGroup(TrackedAddonDisplayGroup group, IReadOnlyCollection<string> openAddons)
    {
        if (group.IsPersistent)
            ImGui.TextDisabled($"{AddonWatcher.CategoryDisplay(group.Category)}:");
        else
            ImGui.Text($"{AddonWatcher.CategoryDisplay(group.Category)}:");

        foreach (var addon in group.Addons)
        {
            var isOpen = openAddons.Contains(addon);
            if (group.IsPersistent)
            {
                if (isOpen)
                    ImGui.TextDisabled(UiLocale.FormatKey("S3ACDD8B3420DB663", addon));
                else
                    ImGui.TextDisabled($"    {addon}");
            }
            else
            {
                if (isOpen)
                    ImGui.TextColored(new Vector4(0.4f, 1.0f, 0.4f, 1.0f), UiLocale.FormatKey("SFB688F3BD39F2E80", addon));
                else
                    ImGui.TextDisabled($"    {addon}");
            }
        }
    }

    private sealed record TrackedAddonDisplayGroup(string Category, string[] Addons, bool IsPersistent);

}
