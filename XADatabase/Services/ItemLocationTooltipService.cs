using XADatabase.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Hooking;
using Dalamud.Memory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using XADatabase.Database;
using XADatabase.Models;

namespace XADatabase.Services;

public sealed unsafe class ItemLocationTooltipService : IDisposable
{
    private const string GenerateItemTooltipSignature = "48 89 5C 24 ?? 55 56 57 41 54 41 55 41 56 41 57 48 83 EC ?? 48 8B 42 ?? 4C 8B EA";
    private const int ItemDescriptionFieldIndex = 13;
    private const int EffectsFieldIndex = 16;
    private const int TooltipVisibilityFlagsIndex = 5;
    private const int DescriptionVisibilityFlag = 2;
    private const int EffectsVisibilityFlag = 256;

    // These are the only two native fields we write. Keep exact owned text rather
    // than detecting translated words, so switching language cannot strand a footer.
    private static readonly object ownershipTextSync = new();
    private static readonly Dictionary<int, string> ownershipTextByField = new();

    private readonly Plugin plugin;
    private readonly IPluginLog log;
    private readonly object syncRoot = new();
    private Hook<AddonItemDetail.Delegates.GenerateItemTooltip>? generateItemTooltipHook;

    private readonly Dictionary<ulong, CachedCharacterTooltipSnapshot> cachedSnapshotItems = new();
    private Dictionary<uint, OwnedItemTooltipSummary> cachedSummaries = new();
    private int cacheGeneration;
    private bool disposed;

    public bool IsHookAvailable => generateItemTooltipHook?.IsEnabled == true;
    private UiMessage hookStatusMessage = UiMessage.Key("SDAA770F1592059A7");
    public string HookStatus => hookStatusMessage.Original;
    public string HookStatusDisplay => hookStatusMessage.Display;

    public ItemLocationTooltipService(
        Plugin plugin,
        IGameInteropProvider gameInterop,
        IPluginLog log)
    {
        this.plugin = plugin;
        this.log = log;

        RefreshCache();

        try
        {
            generateItemTooltipHook = gameInterop.HookFromSignature<AddonItemDetail.Delegates.GenerateItemTooltip>(
                GenerateItemTooltipSignature,
                GenerateItemTooltipDetour);
            generateItemTooltipHook.Enable();
            if (!generateItemTooltipHook.IsEnabled)
                throw new InvalidOperationException("The item tooltip hook did not enter the enabled state.");

            hookStatusMessage = UiMessage.Key("S39A23112317B3E7E");
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[XA] Failed to enable the item tooltip hook.");
            hookStatusMessage = UiMessage.Key("S668BE2B6F9F431AC");

            try
            {
                generateItemTooltipHook?.Dispose();
            }
            catch (Exception cleanupEx)
            {
                log.Warning(cleanupEx, "[XA] Failed while clearing the unavailable item tooltip hook.");
            }
            finally
            {
                generateItemTooltipHook = null;
            }
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        try
        {
            generateItemTooltipHook?.Dispose();
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[XA] Failed while disposing the item tooltip hook.");
        }
        finally
        {
            generateItemTooltipHook = null;
            hookStatusMessage = UiMessage.Key("S3B8D3AEEFFD977D0");
        }
    }

    public void InvalidateCache()
    {
        lock (syncRoot)
        {
            cachedSnapshotItems.Clear();
            cachedSummaries.Clear();
            // Pending projections may contain deleted characters and must never win.
            cacheGeneration++;
        }
    }

    public void RefreshCache()
    {
        try
        {
            var snapshots = plugin.Snapshots.ItemSections()
                .Where(snapshot => plugin.IsCharacterVisible(snapshot.ContentId));
            var snapshotItems = snapshots.ToDictionary(
                snapshot => snapshot.ContentId,
                CreateCachedSnapshot);
            var rebuilt = BuildSummaries(snapshotItems.Values);

            lock (syncRoot)
            {
                cachedSnapshotItems.Clear();
                foreach (var (contentId, snapshot) in snapshotItems)
                    cachedSnapshotItems[contentId] = snapshot;

                cachedSummaries = rebuilt;
                cacheGeneration++;
            }
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[XA] Failed to rebuild the item tooltip cache.");
        }
    }

    public void UpdateCharacterSnapshot(
        ulong contentId,
        string characterName,
        string world,
        string updatedUtc,
        IEnumerable<ContainerItemEntry> allItems,
        IEnumerable<RetainerInventoryItem> retainerItems)
    {
        if (contentId == 0)
            return;

        if (!plugin.IsCharacterVisible(contentId))
        {
            List<CachedCharacterTooltipSnapshot> visibleSnapshots;
            int hiddenGeneration;
            lock (syncRoot)
            {
                cachedSnapshotItems.Remove(contentId);
                visibleSnapshots = cachedSnapshotItems.Values.ToList();
                hiddenGeneration = ++cacheGeneration;
            }

            _ = Task.Run(() => BuildSummaries(visibleSnapshots)).ContinueWith(task =>
            {
                if (task.IsFaulted)
                {
                    log.Warning(task.Exception, "[XA] Failed to remove an excluded character from the item tooltip cache.");
                    return;
                }

                if (task.IsCanceled)
                    return;

                lock (syncRoot)
                {
                    if (hiddenGeneration == cacheGeneration)
                        cachedSummaries = task.Result;
                }
            }, TaskScheduler.Default);
            return;
        }

        var snapshot = new CachedCharacterTooltipSnapshot(
            contentId,
            characterName,
            world,
            updatedUtc,
            allItems.Select(item => new CachedTooltipItem(
                item.ItemId,
                item.ItemName,
                item.Quantity,
                SimplifyTooltipLocation(item.ContainerName))).ToList(),
            retainerItems.Select(item => new CachedTooltipItem(
                item.ItemId,
                item.ItemName,
                item.Quantity,
                FormatRetainerLocation(item.RetainerName))).ToList());

        List<CachedCharacterTooltipSnapshot> snapshots;
        int generation;
        lock (syncRoot)
        {
            cachedSnapshotItems[contentId] = snapshot;
            snapshots = cachedSnapshotItems.Values.ToList();
            generation = ++cacheGeneration;
        }

        _ = Task.Run(() => BuildSummaries(snapshots)).ContinueWith(task =>
        {
            if (task.IsFaulted)
            {
                log.Warning(task.Exception, "[XA] Failed to refresh the item tooltip cache from the saved snapshot.");
                return;
            }

            if (task.IsCanceled)
                return;

            lock (syncRoot)
            {
                if (generation == cacheGeneration)
                    cachedSummaries = task.Result;
            }
        }, TaskScheduler.Default);
    }

    public bool TryGetSummary(uint itemId, out OwnedItemTooltipSummary summary)
    {
        lock (syncRoot)
        {
            return cachedSummaries.TryGetValue(NormalizeItemId(itemId), out summary!);
        }
    }

    public static List<string> BuildTooltipLines(OwnedItemTooltipSummary summary, int maxCharacters)
        => BuildTooltipLines(summary, maxCharacters, 0);

    public static List<string> BuildTooltipLines(OwnedItemTooltipSummary summary, int maxCharacters, ulong currentContentId)
    {
        var lines = new List<string>
        {
            UiLocale.FormatKey("SE7E0204D2A5B7E0F", summary.TotalQuantity),
            UiLocale.Get("S8CA602145D13993B"),
        };

        var clampedLimit = Math.Clamp(maxCharacters, 1, 25);
        var currentCharacter = currentContentId == 0 ? null
            : summary.Characters.FirstOrDefault(character => character.ContentId == currentContentId);
        if (currentCharacter != null)
        {
            foreach (var location in currentCharacter.Locations)
                lines.Add(UiLocale.FormatKey("SCA24FB4A2E279918", TooltipLocationDisplay(location.LocationName), location.Quantity));
        }

        var otherCharacters = summary.Characters.Where(character => currentCharacter == null || character.ContentId != currentContentId).ToList();
        var visibleCharacters = otherCharacters.Take(clampedLimit - (currentCharacter == null ? 0 : 1)).ToList();
        if (otherCharacters.Count > 0)
        {
            lines.Add(UiLocale.Get("S8A3C304DD1C2381A"));
            foreach (var character in visibleCharacters)
                lines.Add(UiLocale.FormatKey("SCA24FB4A2E279918", character.CharacterLabel, character.TotalQuantity));
        }

        var hiddenCharacterCount = otherCharacters.Count - visibleCharacters.Count;
        if (hiddenCharacterCount > 0)
            lines.Add(UiLocale.FormatKey("SCFCF56BCF7B01E33", hiddenCharacterCount));

        return lines;
    }

    private static string TooltipLocationDisplay(UiMessage location)
    {
        if (location.Original == "Bags")
            return UiLocale.Get("SE82F4ACA307BB935");
        const string retainerPrefix = "Retainer: ";
        return location.Original.StartsWith(retainerPrefix, StringComparison.Ordinal)
            ? UiLocale.FormatKey("S2324AD42E677AE15", location.Original[retainerPrefix.Length..])
            : location.Display;
    }

    private static int TooltipLocationOrder(string location)
        => location == "Bags" ? 0 : location.StartsWith("Retainer", StringComparison.OrdinalIgnoreCase) ? 2 : 1;

    private void GenerateItemTooltipDetour(
        AddonItemDetail* addon,
        NumberArrayData* numberArrayData,
        StringArrayData* stringArrayData)
    {
        try
        {
            if (numberArrayData != null && stringArrayData != null)
                AppendOwnershipSummary(numberArrayData, stringArrayData);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[XA] Failed to populate the item-location tooltip.");
        }

        generateItemTooltipHook!.Original(addon, numberArrayData, stringArrayData);
    }

    private void AppendOwnershipSummary(NumberArrayData* numberArrayData, StringArrayData* stringArrayData)
    {
        if (numberArrayData == null || numberArrayData->Size <= TooltipVisibilityFlagsIndex || numberArrayData->IntArray == null)
            return;

        RemoveOwnershipSummary(numberArrayData, stringArrayData, ItemDescriptionFieldIndex, DescriptionVisibilityFlag);
        RemoveOwnershipSummary(numberArrayData, stringArrayData, EffectsFieldIndex, EffectsVisibilityFlag);

        if (!plugin.Configuration.SearchHoverTooltipEnabled)
            return;

        if (!TryResolveTooltipItem(out var itemId))
            return;

        if (!TryGetSummary(itemId, out var summary) || summary.TotalQuantity <= 0)
            return;

        if (!TrySelectTooltipField(stringArrayData, out var fieldIndex, out var tooltipText))
            return;

        var currentContentId = Plugin.ClientState.IsLoggedIn && Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0UL;
        var newText = "\n" + string.Join("\n", BuildTooltipLines(summary, plugin.Configuration.SearchHoverTooltipCharacterLimit, currentContentId));
        tooltipText.Payloads.Add(new UIGlowPayload(0));
        tooltipText.Payloads.Add(new UIForegroundPayload(0));
        tooltipText.Payloads.Add(new TextPayload(newText));
        tooltipText.Payloads.Add(new UIGlowPayload(0));
        tooltipText.Payloads.Add(new UIForegroundPayload(0));

        SetTooltipString(stringArrayData, fieldIndex, tooltipText);
        RememberOwnershipText(fieldIndex, newText);
        var visibilityFlag = fieldIndex == ItemDescriptionFieldIndex ? DescriptionVisibilityFlag : EffectsVisibilityFlag;
        numberArrayData->SetValue(TooltipVisibilityFlagsIndex, numberArrayData->IntArray[TooltipVisibilityFlagsIndex] | visibilityFlag);
    }

    private static void RemoveOwnershipSummary(NumberArrayData* numberArrayData, StringArrayData* stringArrayData, int fieldIndex, int visibilityFlag)
    {
        if (!TryReadTooltipField(stringArrayData, fieldIndex, out var tooltipText, out _))
            return;

        if (!RemoveOwnershipPayloads(tooltipText))
            return;

        SetTooltipString(stringArrayData, fieldIndex, tooltipText);
        if (tooltipText.Payloads.Count == 0)
            numberArrayData->SetValue(TooltipVisibilityFlagsIndex, numberArrayData->IntArray[TooltipVisibilityFlagsIndex] & ~visibilityFlag);
    }

    private static bool RemoveOwnershipPayloads(SeString tooltipText)
    {
        var removed = false;
        for (var index = 0; index <= tooltipText.Payloads.Count - 5;)
        {
            if (tooltipText.Payloads[index] is UIGlowPayload { ColorKey: 0 }
                && tooltipText.Payloads[index + 1] is UIForegroundPayload { ColorKey: 0 }
                && tooltipText.Payloads[index + 2] is TextPayload { Text: string text }
                && IsOwnershipText(text)
                && tooltipText.Payloads[index + 3] is UIGlowPayload { ColorKey: 0 }
                && tooltipText.Payloads[index + 4] is UIForegroundPayload { ColorKey: 0 })
            {
                tooltipText.Payloads.RemoveRange(index, 5);
                removed = true;
            }
            else
            {
                index++;
            }
        }

        return removed;
    }

    private static void RememberOwnershipText(int fieldIndex, string text)
    {
        if (fieldIndex != ItemDescriptionFieldIndex && fieldIndex != EffectsFieldIndex)
            throw new ArgumentOutOfRangeException(nameof(fieldIndex));
        lock (ownershipTextSync)
            ownershipTextByField[fieldIndex] = text;
    }

    private static bool IsOwnershipText(string text)
    {
        lock (ownershipTextSync)
        {
            if (ownershipTextByField.Values.Contains(text, StringComparer.Ordinal))
                return true;
        }

        // Recover a footer written by older XA Database versions. This compatibility
        // signature is deliberately invariant and is never used as display text.
        return text.StartsWith("\nOwned: ", StringComparison.Ordinal)
            && text.Contains("\nLocations:", StringComparison.Ordinal);
    }

    private bool TrySelectTooltipField(StringArrayData* stringArrayData, out int fieldIndex, out SeString tooltipText)
    {
        fieldIndex = -1;
        tooltipText = new SeString();

        var descriptionAvailable = TryReadTooltipField(stringArrayData, ItemDescriptionFieldIndex, out var descriptionText, out var descriptionHasText);
        if (descriptionAvailable && descriptionHasText)
        {
            fieldIndex = ItemDescriptionFieldIndex;
            tooltipText = descriptionText;
            return true;
        }

        var effectsAvailable = TryReadTooltipField(stringArrayData, EffectsFieldIndex, out var effectsText, out var effectsHasText);
        if (effectsAvailable && effectsHasText)
        {
            fieldIndex = EffectsFieldIndex;
            tooltipText = effectsText;
            return true;
        }

        if (descriptionAvailable)
        {
            fieldIndex = ItemDescriptionFieldIndex;
            tooltipText = descriptionText;
            return true;
        }

        if (effectsAvailable)
        {
            fieldIndex = EffectsFieldIndex;
            tooltipText = effectsText;
            return true;
        }

        return false;
    }

    private static bool TryReadTooltipField(StringArrayData* stringArrayData, int fieldIndex, out SeString tooltipText, out bool hasVisibleText)
    {
        tooltipText = new SeString();
        hasVisibleText = false;

        if (stringArrayData == null || stringArrayData->StringArray == null || fieldIndex < 0 || fieldIndex >= stringArrayData->Size)
            return false;

        var pointer = stringArrayData->StringArray[fieldIndex];
        if (pointer.Value == null)
            return true;

        tooltipText = MemoryHelper.ReadSeStringNullTerminated((nint)pointer.Value);
        hasVisibleText = tooltipText.Payloads.Count > 0 || !string.IsNullOrWhiteSpace(tooltipText.TextValue);
        return true;
    }

    private static void SetTooltipString(StringArrayData* stringArrayData, int fieldIndex, SeString tooltipText)
    {
        var bytes = tooltipText.EncodeWithNullTerminator();
        fixed (byte* textPtr = bytes)
        {
            stringArrayData->SetValue(fieldIndex, textPtr, false, true, false);
        }
    }

    private static bool TryResolveTooltipItem(out uint itemId)
    {
        itemId = 0;
        var agent = AgentItemDetail.Instance();
        if (agent == null)
            return false;

        itemId = NormalizeItemId(agent->ItemId);
        return itemId != 0;
    }

    private static uint NormalizeItemId(uint rawItemId)
        => rawItemId >= 2_000_000 ? rawItemId : rawItemId % 500_000;

    private static Dictionary<uint, OwnedItemTooltipSummary> BuildSummaries(IEnumerable<CachedCharacterTooltipSnapshot> snapshots)
    {
        var items = new Dictionary<uint, ItemTooltipAccumulator>();

        foreach (var snapshot in snapshots)
        {
            foreach (var item in snapshot.AllItems)
                AccumulateItem(items, snapshot, item);

            foreach (var item in snapshot.RetainerItems)
                AccumulateItem(items, snapshot, item);
        }

        return items.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToSummary());
    }

    private static CachedCharacterTooltipSnapshot CreateCachedSnapshot(XaCharacterItemsData snapshot)
    {
        return new CachedCharacterTooltipSnapshot(
            snapshot.ContentId,
            snapshot.CharacterName,
            snapshot.World,
            snapshot.UpdatedUtc,
            snapshot.AllItems.Select(item => new CachedTooltipItem(
                item.ItemId,
                item.ItemName,
                item.Quantity,
                SimplifyTooltipLocation(item.ContainerName))).ToList(),
            snapshot.RetainerItems.Select(item => new CachedTooltipItem(
                item.ItemId,
                item.ItemName,
                item.Quantity,
                FormatRetainerLocation(item.RetainerName))).ToList());
    }

    private static void AccumulateItem(
        Dictionary<uint, ItemTooltipAccumulator> items,
        CachedCharacterTooltipSnapshot snapshot,
        CachedTooltipItem item)
    {
        var itemId = NormalizeItemId(item.ItemId);
        if (itemId == 0 || item.Quantity <= 0)
            return;

        if (!items.TryGetValue(itemId, out var itemAccumulator))
        {
            itemAccumulator = new ItemTooltipAccumulator(itemId, item.ItemName);
            items[itemId] = itemAccumulator;
        }
        else if (string.IsNullOrWhiteSpace(itemAccumulator.ItemName) && !string.IsNullOrWhiteSpace(item.ItemName))
        {
            itemAccumulator.ItemName = item.ItemName;
        }

        itemAccumulator.Add(snapshot.ContentId, snapshot.CharacterName, snapshot.World, snapshot.UpdatedUtc, item.Quantity, item.LocationName);
    }

    private static UiMessage FormatRetainerLocation(string? retainerName)
        => string.IsNullOrWhiteSpace(retainerName) ? UiMessage.Key("S3F91391122918036") : UiMessage.Format("S405A683A7FD2F2C1", retainerName.Trim());

    private static UiMessage SimplifyTooltipLocation(string containerName)
    {
        if (string.IsNullOrWhiteSpace(containerName))
            return UiMessage.Key("S91DA9626894C82DD");

        var lower = containerName.ToLowerInvariant();
        if (lower.StartsWith("retainer:", StringComparison.Ordinal))
            return FormatRetainerLocation(containerName["retainer:".Length..]);
        if (lower.StartsWith("inventory", StringComparison.Ordinal) && !lower.Contains("retainer", StringComparison.Ordinal) && !lower.Contains("buddy", StringComparison.Ordinal))
            return UiMessage.Key("S71EEEA390FA8E110");
        if (lower.StartsWith("saddlebag", StringComparison.Ordinal) || lower.Contains("inventorybuddy", StringComparison.Ordinal))
            return UiMessage.Key("S71B1C74C486A5DCF");
        if (lower.StartsWith("premiumsaddlebag", StringComparison.Ordinal) || lower.StartsWith("premium saddlebag", StringComparison.Ordinal))
            return UiMessage.Key("S72FA4473E6BE82AC");
        if (lower.StartsWith("retainerpage", StringComparison.Ordinal) || lower.StartsWith("retainer page", StringComparison.Ordinal))
            return UiMessage.Key("S3F91391122918036");
        if (lower.StartsWith("retainermarket", StringComparison.Ordinal))
            return UiMessage.Key("S6E2BE98D70C994BC");
        if (lower.StartsWith("armoury", StringComparison.Ordinal) || lower.StartsWith("armory", StringComparison.Ordinal))
            return UiMessage.Key("S3A30B2D3A311DF69");
        if (lower.StartsWith("equipped", StringComparison.Ordinal))
            return UiMessage.Key("SC4DC8A3877A429EB");
        if (lower == "crystals")
            return UiMessage.Key("SB502B407719D0563");
        return containerName switch
        {
            "Armoire" => UiMessage.Key("S032AE6EFD99CE8CC"),
            "Glamour Dresser" => UiMessage.Key("S916D58222506FD4C"),
            _ => UiMessage.Raw(containerName),
        };
    }

    private static UiMessage BuildLocationMessage(Dictionary<string, UiMessage> locations)
    {
        if (locations.Count == 0)
            return UiMessage.Key("S91DA9626894C82DD");

        // Original identities control deterministic ordering/deduplication; display stays lazy.
        return UiMessage.Join(", ", locations.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(pair => pair.Value));
    }

    private sealed record CachedCharacterTooltipSnapshot(
        ulong ContentId,
        string CharacterName,
        string World,
        string UpdatedUtc,
        List<CachedTooltipItem> AllItems,
        List<CachedTooltipItem> RetainerItems);

    private readonly record struct CachedTooltipItem(
        uint ItemId,
        string ItemName,
        int Quantity,
        UiMessage LocationName);

    private sealed class ItemTooltipAccumulator
    {
        private readonly Dictionary<ulong, CharacterTooltipAccumulator> characters = new();

        public ItemTooltipAccumulator(uint itemId, string itemName)
        {
            ItemId = itemId;
            ItemName = itemName;
        }

        public uint ItemId { get; }
        public string ItemName { get; set; }

        public void Add(ulong contentId, string characterName, string world, string updatedUtc, int quantity, UiMessage locationName)
        {
            if (!characters.TryGetValue(contentId, out var character))
            {
                character = new CharacterTooltipAccumulator(contentId, characterName, world, updatedUtc);
                characters[contentId] = character;
            }

            character.TotalQuantity += quantity;
            character.Locations.TryAdd(locationName.Original, locationName);
            character.LocationQuantities.TryGetValue(locationName.Original, out var locationQuantity);
            character.LocationQuantities[locationName.Original] = locationQuantity + quantity;

            if (SnapshotTime.TryParseUtc(updatedUtc, out var parsedUpdated))
            {
                if (!SnapshotTime.TryParseUtc(character.UpdatedUtc, out var existingUpdated) || parsedUpdated > existingUpdated)
                    character.UpdatedUtc = SnapshotTime.Format(parsedUpdated);
            }
        }

        public OwnedItemTooltipSummary ToSummary()
        {
            var orderedCharacters = characters.Values
                .OrderByDescending(character => SnapshotTime.TryParseUtc(character.UpdatedUtc, out var updatedUtc) ? updatedUtc : DateTime.MinValue)
                .ThenByDescending(character => character.TotalQuantity)
                .ThenBy(character => character.CharacterName, StringComparer.OrdinalIgnoreCase)
                .Select(character => new OwnedItemTooltipCharacterSummary(
                    character.CharacterLabel,
                    BuildLocationMessage(character.Locations).Original,
                    character.TotalQuantity,
                    character.UpdatedUtc)
                {
                    ContentId = character.ContentId,
                    LocationMessage = BuildLocationMessage(character.Locations),
                    Locations = character.Locations
                        .OrderBy(pair => TooltipLocationOrder(pair.Key))
                        .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(pair => new OwnedItemTooltipLocationSummary(pair.Value, character.LocationQuantities[pair.Key]))
                        .ToArray(),
                })
                .ToList();

            return new OwnedItemTooltipSummary(
                ItemId,
                ItemName,
                orderedCharacters.Sum(character => character.TotalQuantity),
                orderedCharacters);
        }
    }

    private sealed class CharacterTooltipAccumulator
    {
        public CharacterTooltipAccumulator(ulong contentId, string characterName, string world, string updatedUtc)
        {
            ContentId = contentId;
            CharacterName = characterName;
            World = world;
            UpdatedUtc = updatedUtc;
        }

        public ulong ContentId { get; }
        public string CharacterName { get; }
        public string World { get; }
        public string UpdatedUtc { get; set; }
        public int TotalQuantity { get; set; }
        public Dictionary<string, UiMessage> Locations { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> LocationQuantities { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string CharacterLabel => string.IsNullOrWhiteSpace(World)
            ? CharacterName
            : $"{CharacterName} ({World})";
    }
}

public sealed record OwnedItemTooltipSummary(
    uint ItemId,
    string ItemName,
    int TotalQuantity,
    IReadOnlyList<OwnedItemTooltipCharacterSummary> Characters);

public sealed record OwnedItemTooltipCharacterSummary(
    string CharacterLabel,
    string LocationLabel,
    int TotalQuantity,
    string UpdatedUtc)
{
    internal ulong ContentId { get; init; }
    internal IReadOnlyList<OwnedItemTooltipLocationSummary> Locations { get; init; } = Array.Empty<OwnedItemTooltipLocationSummary>();
    internal UiMessage? LocationMessage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string LocationDisplay => UiMessage.Resolve(LocationMessage, LocationLabel);

    // Tooltip presentation metadata must not change the record's established data equality.
    public bool Equals(OwnedItemTooltipCharacterSummary? other)
        => other is not null && CharacterLabel == other.CharacterLabel && LocationLabel == other.LocationLabel
            && TotalQuantity == other.TotalQuantity && UpdatedUtc == other.UpdatedUtc;

    public override int GetHashCode() => HashCode.Combine(CharacterLabel, LocationLabel, TotalQuantity, UpdatedUtc);
}

internal sealed record OwnedItemTooltipLocationSummary(UiMessage LocationName, int Quantity);
