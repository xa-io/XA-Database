using XADatabase.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using XADatabase.Models;

namespace XADatabase.Windows;

public partial class MainWindow
{
    private List<BlockedCharacterEntry>? blockedCharacterRows;

    private bool DeleteCharacterSnapshots(IEnumerable<ulong> contentIds, out string errorMessage)
    {
        errorMessage = string.Empty;
        var ids = contentIds.Distinct().ToHashSet();
        try
        {
            // The database owns backup, blocking, deletion and commit as one operation.
            plugin.DatabaseService.DeleteCharacters(ids);
        }
        catch (Exception ex)
        {
            errorMessage = RememberUiMessage(UiMessage.FromException(ex));
            plugin.Services.Log.Error(ex, "[XA] Character deletion failed; selection and cached data retained.");
            return false;
        }

        // Nothing in memory is discarded before the durable transaction succeeds.
        if (ids.Any(id => liveStorageObservations.ForOwner(id).Count > 0))
            liveStorageObservations.Clear();
        if (ids.Contains(plugin.Services.PlayerState.ContentId))
        {
            ClearPendingCaptureAndSave();
            BeginCharacterSession();
        }
        else if (ids.Contains(queuedSaveContentId) || ids.Contains(inventoryCaptureOwner))
        {
            ClearPendingCaptureAndSave();
        }
        if (retainedLiveCharacterCache != null && ids.Contains(retainedLiveCharacterCache.OwnerContentId))
            retainedLiveCharacterCache = null;
        if (ids.Contains(cacheOwnerContentId))
            ResetCharacterScopedCache();
        if (ids.Contains(lastPersistedSnapshotContentId))
        {
            lastPersistedSnapshotContentId = 0;
            lastPersistedSnapshot = null;
        }
        if (viewingContentId.HasValue && ids.Contains(viewingContentId.Value))
        {
            viewingContentId = null;
            viewingCharName = string.Empty;
            charSelectorSearch = string.Empty;
            selectedCharacterIndex = -1;
        }
        if (lastSnapshotResult != null && ids.Contains(lastSnapshotResult.ContentId))
            lastSnapshotResult = null;

        blockedCharacterRows = null;
        knownCharacters.Clear();
        itemSearchResults.Clear();
        charListQueried = false;
        InvalidateDashboardSnapshotCache();
        plugin.ItemLocationTooltip.InvalidateCache();
        try
        {
            knownCharacters = GetVisibleCharacters();
            charListQueried = true;
            selectedCharacterIndex = viewingContentId.HasValue
                ? knownCharacters.FindIndex(character => character.ContentId == viewingContentId.Value)
                : -1;
            RefreshItemSearchResults();
            RefreshItemTooltipCache();
            RefreshMigrationState();
        }
        catch (Exception ex)
        {
            // The committed deletion must not be reported as a rolled-back failure.
            plugin.Services.Log.Error(ex, "[XA] Characters were deleted and blocked, but refreshing the remaining views failed.");
        }
        plugin.Services.Log.Information($"[XA] Deleted and blocked tracking for {ids.Count} character(s).");
        return true;
    }

    private bool UnblockCharacterTracking(ulong contentId, out string errorMessage)
    {
        errorMessage = string.Empty;
        try
        {
            plugin.DatabaseService.UnblockCharacter(contentId);
            blockedCharacterRows = null;
            // Resume from a new observation; do not restore deleted snapshots or stale caches.
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = RememberUiMessage(UiMessage.FromException(ex));
            plugin.Services.Log.Error(ex, "[XA] Could not remove character tracking block.");
            return false;
        }
    }
}
