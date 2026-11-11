using XADatabase.Localization;
using System;
using System.Linq;
using XADatabase.Collectors;
using XADatabase.Core.Collection;
using XADatabase.Core.Policies;
using XADatabase.Database;

namespace XADatabase.Windows;

public partial class MainWindow
{
    private ulong inventoryCaptureOwner;
    private int inventoryCaptureAttempts;
    private DateTime nextInventoryCaptureUtc;

    private void ApplyInventoryCapture(SectionResult<ItemCollectionResult> items)
    {
        var readable = items.Value.LoadedContainers;
        if (items.CanReplacePersisted)
            liveStorageObservations.Observe(plugin.Services.PlayerState.ContentId, items.Value.Items,
                items.Value.Summaries, readable, SnapshotTime.Format(DateTime.UtcNow));
        foreach (var name in new[] { StorageItemCollector.ArmoireName, StorageItemCollector.DresserName })
        {
            if (!items.CanReplacePersisted || !readable.Contains(name))
                continue;
            var summary = items.Value.Summaries.FirstOrDefault(value => value.Name == name);
            var previous = cachedInventory.FirstOrDefault(value => value.Name == name);
            var oldItems = cachedItems.Where(value => value.ContainerName == name)
                .Select(value => (value.SlotIndex, value.ItemId, value.Quantity, value.IsHq));
            var newItems = items.Value.Items.Where(value => value.ContainerName == name)
                .Select(value => (value.SlotIndex, value.ItemId, value.Quantity, value.IsHq));
            if (summary != null && (previous == null || previous.UsedSlots != summary.UsedSlots
                || previous.TotalSlots != summary.TotalSlots || !oldItems.SequenceEqual(newItems)))
                plugin.Services.Log.Information($"[XA] Recorded {name}: {summary.UsedSlots}/{summary.TotalSlots} slots, {newItems.Count()} item entries.");
        }
        ApplyCollectedSection("Items", items, value => cachedItems = InventoryContainerMerge.Merge(
            cachedItems, value.Items, readable, item => item.ContainerName));
        ApplyCollectedSection("Inventory summaries", InventoryCollector.CollectSection(plugin.Services, items),
            value => cachedInventory = InventoryContainerMerge.Merge(cachedInventory, value, readable, summary => summary.Name));
        // Resolve from this observation, never from merged stale container contents.
        // This path also runs for item events before an immediate logout/IPC save.
        ApplyCollectedSection("Jobs", JobCollector.CollectSection(plugin.Services, items.Value, cachedJobs),
            value => cachedJobs = value);
    }

    public void CaptureLiveInventory(bool saddlebagClosing = false, bool glamourDresserClosing = false)
    {
        if (!InventoryReadiness.CanCapture(plugin.Services)
            || plugin.DatabaseService.IsCharacterTrackingBlocked(plugin.Services.PlayerState.ContentId))
            return;

        var owner = plugin.Services.PlayerState.ContentId;
        var retained = retainedLiveCharacterCache;
        if (viewingContentId.HasValue
            ? retained == null || !retained.DataCollected || !InventoryCapturePolicy.IsSameOwner(retained.OwnerContentId, owner)
            : !DataCollected || !InventoryCapturePolicy.IsSameOwner(cacheOwnerContentId, owner))
            return;

        var observed = ItemCollector.CollectSection(plugin.Services, saddlebagClosing, glamourDresserClosing);
        if (!observed.CanReplacePersisted)
            return;

        // Browsing a stored character must not freeze the live owner's cache or replace the view.
        var viewedState = viewingContentId.HasValue ? CaptureCharacterCacheState() : null;
        try
        {
            if (viewedState != null)
                RestoreCharacterCacheState(retained!);

            ApplyInventoryCapture(observed);
            try
            {
                MergeActiveRetainerInventory();
                MergeActiveRetainerListings();
            }
            catch (Exception ex)
            {
                plugin.Services.Log.Warning(ex, "[XA] Active retainer capture failed; readable character bags were still captured.");
                QueueCollectorWarning(RememberUiMessage(UiMessage.Key("S0A00CA8D368C83D2")));
            }
            lastRefreshTime = DateTime.UtcNow;
            retainedLiveCharacterCache = CaptureCharacterCacheState();
        }
        finally
        {
            if (viewedState != null)
                RestoreCharacterCacheState(viewedState);
        }
    }

    public void QueueInventoryCapture(bool storageOpened = false)
    {
        if (!plugin.Services.ClientState.IsLoggedIn
            || plugin.DatabaseService.IsCharacterTrackingBlocked(plugin.Services.PlayerState.ContentId))
            return;
        inventoryCaptureOwner = plugin.Services.PlayerState.ContentId;
        inventoryCaptureAttempts = inventoryCaptureOwner != 0
            ? Math.Max(inventoryCaptureAttempts, storageOpened ? 15 : 3) : 0;
        nextInventoryCaptureUtc = DateTime.UtcNow.AddMilliseconds(200);
    }

    private void ProcessPendingInventoryCapture()
    {
        if (inventoryCaptureAttempts == 0 || DateTime.UtcNow < nextInventoryCaptureUtc)
            return;
        if (!InventoryCapturePolicy.IsSameOwner(inventoryCaptureOwner, plugin.Services.PlayerState.ContentId)
            || plugin.DatabaseService.IsCharacterTrackingBlocked(inventoryCaptureOwner))
        {
            inventoryCaptureAttempts = 0;
            return;
        }
        if (!InventoryReadiness.CanCapture(plugin.Services))
            return;

        // Bounded post-open/zone retries allow server-populated bags to arrive; no background scanner.
        inventoryCaptureAttempts--;
        nextInventoryCaptureUtc = DateTime.UtcNow.AddMilliseconds(400);
        CaptureLiveInventory();
    }

    public void ClearPendingCaptureAndSave()
    {
        liveStorageObservations.Clear();
        inventoryCaptureAttempts = 0;
        inventoryCaptureOwner = 0;
        refreshAndSaveQueued = false;
        queuedSaveContentId = 0;
        queuedRefreshAndSaveDetail = string.Empty;
    }

    public SaveSnapshotResult SaveFromIpc()
    {
        // IpcProvider already marshals and contains this invocation on the framework thread.
        // Never leave an unowned IPC request waiting for the next character's login.
        if (!plugin.Services.ClientState.IsLoggedIn)
            return lastSnapshotResult is { Success: true, Trigger: SnapshotTrigger.Logout }
                ? lastSnapshotResult
                : SaveForLogout("IPC Save after logout");
        if (!InventoryReadiness.CanCapture(plugin.Services))
            return QueueRefreshAndSave(SnapshotTrigger.XASlave, "IPC Save");

        refreshAndSaveQueued = false;
        queuedSaveContentId = 0;
        queuedRefreshAndSaveDetail = string.Empty;
        return RefreshAndSave(SnapshotTrigger.XASlave, "IPC Save");
    }

    private SaveSnapshotResult FinishCaptureSkipped(SnapshotTrigger trigger, string detail, string summary)
    {
        var now = DateTime.UtcNow;
        var result = new SaveSnapshotResult
        {
            Trigger = trigger,
            TriggerDetail = detail,
            SavedAtUtc = SnapshotTime.Format(now),
            SavedAtLocal = SnapshotTime.FormatLocal(now),
            Summary = summary,
            Quality = "Degraded",
        };
        lastSnapshotResult = result;
        AddSaveHistoryEntry(result);
        return result;
    }
}
