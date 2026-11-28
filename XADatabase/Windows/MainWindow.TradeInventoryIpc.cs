using System;
using System.Linq;
using System.Text.Json;
using FFXIVClientStructs.FFXIV.Client.Game;
using XADatabase.Collectors;

namespace XADatabase.Windows;

public partial class MainWindow
{
    // This IPC observes only the current character and never substitutes a saved/UI-selected row.
    public unsafe string GetTradeInventorySnapshotJson(ulong expectedContentId)
    {
        var player = plugin.Services.PlayerState;
        if (expectedContentId == 0 || !InventoryReadiness.CanCapture(plugin.Services)
            || player.ContentId != expectedContentId || !plugin.IsCharacterVisible(expectedContentId))
            return string.Empty;

        var observation = ItemCollector.CollectTradeInventory(plugin.Services.DataManager, expectedContentId);
        var inventory = InventoryManager.Instance();
        if (inventory == null || !ItemCollector.IsTradeInventoryComplete(observation))
            return string.Empty;
        if (!InventoryReadiness.IsReadable(inventory, InventoryType.Currency, expectedContentId, false))
            return string.Empty;

        var gil = inventory->GetGil();
        if (!player.IsLoaded || player.ContentId != expectedContentId)
            return string.Empty;

        return JsonSerializer.Serialize(new
        {
            version = 1,
            contentId = expectedContentId,
            capturedAtUtc = DateTime.UtcNow,
            complete = true,
            gil,
            items = observation.Items.GroupBy(item => (item.ItemId, item.IsHq))
                .Select(group => new { itemId = group.Key.ItemId, isHq = group.Key.IsHq, quantity = group.Sum(item => (long)item.Quantity) })
                .OrderBy(item => item.itemId).ThenBy(item => item.isHq).ToArray()
        });
    }
}
