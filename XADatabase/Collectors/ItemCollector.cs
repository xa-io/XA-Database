using XADatabase.Localization;
﻿using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using XADatabase.Core.Collection;
using XADatabase.Models;
using XADatabase.Services;

namespace XADatabase.Collectors;

public static class ItemCollector
{
    private static readonly (string Name, InventoryType Type)[] TrackedContainers =
    {
        // Main inventory
        ("Inventory 1", InventoryType.Inventory1),
        ("Inventory 2", InventoryType.Inventory2),
        ("Inventory 3", InventoryType.Inventory3),
        ("Inventory 4", InventoryType.Inventory4),

        // Equipped
        ("Equipped", InventoryType.EquippedItems),

        // Armoury
        ("Armoury - Main Hand", InventoryType.ArmoryMainHand),
        ("Armoury - Off Hand", InventoryType.ArmoryOffHand),
        ("Armoury - Head", InventoryType.ArmoryHead),
        ("Armoury - Body", InventoryType.ArmoryBody),
        ("Armoury - Hands", InventoryType.ArmoryHands),
        ("Armoury - Legs", InventoryType.ArmoryLegs),
        ("Armoury - Feet", InventoryType.ArmoryFeets),
        ("Armoury - Earring", InventoryType.ArmoryEar),
        ("Armoury - Necklace", InventoryType.ArmoryNeck),
        ("Armoury - Bracelet", InventoryType.ArmoryWrist),
        ("Armoury - Ring", InventoryType.ArmoryRings),
        ("Armoury - Soul Crystal", InventoryType.ArmorySoulCrystal),

        // Crystals
        ("Crystals", InventoryType.Crystals),

        // Saddlebag
        ("Saddlebag 1", InventoryType.SaddleBag1),
        ("Saddlebag 2", InventoryType.SaddleBag2),
        ("Premium Saddlebag 1", InventoryType.PremiumSaddleBag1),
        ("Premium Saddlebag 2", InventoryType.PremiumSaddleBag2),
    };

    public static unsafe ItemCollectionResult Collect(IDataManager dataManager, ulong contentId = 0, bool saddlebagVisible = false)
        => CollectCore(dataManager, contentId, saddlebagVisible, false);

    public static ItemCollectionResult CollectTradeInventory(IDataManager dataManager, ulong contentId)
        => CollectCore(dataManager, contentId, false, true);

    public static bool IsTradeInventoryComplete(ItemCollectionResult result)
        => result.ManagerReady && System.Linq.Enumerable.All(TrackedContainers,
            entry => !IsTradeContainer(entry.Type) || result.LoadedContainers.Contains(entry.Name));

    private static bool IsTradeContainer(InventoryType type)
        => type is InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3 or InventoryType.Inventory4
            or InventoryType.Crystals or InventoryType.ArmoryMainHand or InventoryType.ArmoryOffHand
            or InventoryType.ArmoryHead or InventoryType.ArmoryBody or InventoryType.ArmoryHands
            or InventoryType.ArmoryLegs or InventoryType.ArmoryFeets or InventoryType.ArmoryEar
            or InventoryType.ArmoryNeck or InventoryType.ArmoryWrist or InventoryType.ArmoryRings
            or InventoryType.ArmorySoulCrystal;

    private static unsafe ItemCollectionResult CollectCore(IDataManager dataManager, ulong contentId, bool saddlebagVisible, bool tradeOnly)
    {
        var results = new ItemCollectionResult();
        var itemSheet = dataManager.GetExcelSheet<Item>();

        var inventoryManager = InventoryManager.Instance();
        if (inventoryManager == null)
            return results;

        results.ManagerReady = true;

        foreach (var (containerName, invType) in TrackedContainers)
        {
            if (tradeOnly && !IsTradeContainer(invType))
                continue;
            var container = inventoryManager->GetInventoryContainer(invType);
            if (!InventoryReadiness.IsReadable(inventoryManager, invType, contentId, saddlebagVisible))
                continue;

            results.LoadedContainers.Add(containerName);
            var usedSlots = 0;

            for (int i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0 || slot->IsSymbolic)
                    continue;

                if (invType != InventoryType.EquippedItems || i != 5)
                    usedSlots++;

                var itemName = string.Empty;
                var baseItemId = slot->ItemId;
                if (itemSheet.TryGetRow(baseItemId, out var itemRow))
                    itemName = itemRow.Name.ToString();

                results.Items.Add(new ContainerItemEntry
                {
                    ContainerName = containerName,
                    ContainerType = (int)invType,
                    SlotIndex = i,
                    ItemId = baseItemId,
                    ItemName = itemName,
                    Quantity = slot->Quantity,
                    IsHq = (slot->Flags & InventoryItem.ItemFlags.HighQuality) != 0,
                });
            }

            results.Summaries.Add(new InventorySummary
            {
                Name = containerName,
                UsedSlots = usedSlots,
                TotalSlots = (int)container->Size - (invType == InventoryType.EquippedItems ? 1 : 0),
            });
        }

        var readable = InventoryContainerMerge.SelectReadableContainers(results.LoadedContainers);
        results.LoadedContainers.IntersectWith(readable);
        results.Items.RemoveAll(item => !readable.Contains(item.ContainerName));
        results.Summaries.RemoveAll(summary => !readable.Contains(summary.Name));
        return results;
    }

    public static SectionResult<ItemCollectionResult> CollectSection(XaServices services, bool saddlebagClosing = false,
        bool glamourDresserClosing = false)
    {
        try
        {
            if (!InventoryReadiness.CanCapture(services))
                return SectionResult<ItemCollectionResult>.Unavailable(new(), UiMessage.Retain(UiMessage.Key("S4135FDA45CA8361C")));

            var value = Collect(services.DataManager, services.PlayerState.ContentId,
                saddlebagClosing || InventoryReadiness.IsSaddlebagVisible(services));
            if (!value.ManagerReady)
                return SectionResult<ItemCollectionResult>.Unavailable(value, UiMessage.Retain(UiMessage.Key("S19CC8D6CD6407CBC")));

            StorageItemCollector.Collect(services, value, glamourDresserClosing);

            if (value.LoadedContainers.Count == 0)
                return SectionResult<ItemCollectionResult>.Unavailable(value, UiMessage.Retain(UiMessage.Key("SB3C01D8CCBED5270")));

            // Only readable containers are authoritative; the merge retains all others.
            return value.Items.Count == 0
                ? SectionResult<ItemCollectionResult>.AuthoritativeEmpty(value)
                : SectionResult<ItemCollectionResult>.Available(value);
        }
        catch (Exception ex)
        {
            services.Log.Error(ex, "[XA] Item collection failed.");
            return SectionResult<ItemCollectionResult>.Failed(new ItemCollectionResult(), UiMessage.Retain(UiMessage.FromException(ex)));
        }
    }
}

public sealed class ItemCollectionResult
{
    public bool ManagerReady { get; set; }
    public List<ContainerItemEntry> Items { get; } = new();
    public List<InventorySummary> Summaries { get; } = new();
    public HashSet<string> LoadedContainers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool WasContainerLoaded(string containerName)
    {
        return LoadedContainers.Contains(containerName);
    }
}
