using XADatabase.Localization;
﻿using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;
using XADatabase.Collectors;
using XADatabase.Core.Collection;
using XADatabase.Core.Localization;
using XADatabase.Core.Policies;
using XADatabase.Core.Quality;
using XADatabase.Database;
using XADatabase.Models;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using XADatabase.Services;

namespace XADatabase.Windows;

public partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private const string PluginVersion = BuildInfo.Version;
    private const int MaxTaskLogEntries = 50;
    private const double HoldToConfirmSeconds = 3.0;
    private static readonly JsonSerializerOptions CurrentCharacterItemsJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private Dictionary<string, uint>? classJobRowIdsByAbbreviation;

    // Cached collector results — refreshed on demand
    private List<CurrencyEntry> cachedCurrencies = new();
    private List<JobEntry> cachedJobs = new();
    private List<InventorySummary> cachedInventory = new();
    private List<ContainerItemEntry> cachedItems = new();
    private List<RetainerEntry> cachedRetainers = new();
    private List<RetainerListingEntry> cachedListings = new();
    private List<RetainerInventoryItem> cachedRetainerItems = new();
    private FreeCompanyEntry? cachedFc;
    private List<FcMemberEntry> cachedFcMembers = new();
    private SquadronInfo? cachedSquadron;
    private VoyageInfo? cachedVoyages;
    private List<CollectionSummary> cachedCollections = new();
    private List<ActiveQuestEntry> cachedQuests = new();
    private List<MsqMilestoneEntry> cachedMsqMilestones = new();
    private AetheryteSnapshot cachedAetherytes = new();
    private bool hasLiveAetheryteCapture;
    private string cachedPersonalEstate = string.Empty;
    private string cachedSharedEstates = string.Empty;
    private string cachedApartment = string.Empty;
    private ulong cacheOwnerContentId;
    private string cacheOwnerCharacterName = string.Empty;
    public bool DataCollected { get; private set; }
    private bool charListQueried;

    // Character selector for viewing alt data from DB
    private List<CharacterRow> knownCharacters = new();
    private int selectedCharacterIndex = -1;
    private ulong? viewingContentId;
    private string viewingCharName = string.Empty;
    private string charSelectorSearch = string.Empty;

    // Item search state
    private string itemSearchText = string.Empty;
    private List<ItemLocationResult> itemSearchResults = new();
    private SearchItemRequest? activeExactItemSearch;
    private bool selectSearchTabOnNextDraw;

    // Retainers tab: show all retainers with collapsible sections
    private bool showAllRetainers;

    // Last data refresh timestamp
    private DateTime lastRefreshTime = DateTime.MinValue;

    // Export status
    private string exportStatusMessage = string.Empty;
    private DateTime exportStatusExpiry = DateTime.MinValue;

    // Settings housing maintenance status
    private string settingsHousingStatus = string.Empty;
    private DateTime settingsHousingStatusExpiry = DateTime.MinValue;

    // Snapshot migration + task logging
    private bool taskLogEnabled;
    private readonly List<string> taskLogEntries = new();
    private SaveSnapshotResult? lastSnapshotResult;
    private string migrationStatusMessage = string.Empty;
    private DateTime migrationStatusExpiry = DateTime.MinValue;
    private DateTime? importLegacyHoldStartedAtUtc;
    private DateTime? clearAllHoldStartedAtUtc;
    private bool importLegacyHoldTriggered;
    private bool clearAllHoldTriggered;
    private bool legacyMigrationPending;
    private int legacyCharacterCount;
    private int xaCharacterSnapshotCount;
    private bool refreshAndSaveQueued;
    private SnapshotTrigger queuedRefreshAndSaveTrigger = SnapshotTrigger.Manual;
    private string queuedRefreshAndSaveDetail = string.Empty;
    private ulong queuedSaveContentId;
    private ulong lastPersistedSnapshotContentId;
    private XaCharacterSnapshotData? lastPersistedSnapshot;
    private readonly Dictionary<string, SectionState> lastCollectorSectionStates = new(StringComparer.Ordinal);

    public MainWindow(Plugin plugin)
        : base("XA Database##MainWindow", ImGuiWindowFlags.None)
    {
        this.plugin = plugin;
        InhibitAtkCollision = true;
        UpdateSizeConstraints(UiScaleSafe);
        RefreshMigrationState();
    }

    public void Dispose() { }

    public override void PreDraw()
    {
        UpdateSizeConstraints(UiScale);
        WindowName = plugin.Configuration.ShowVersionInWindowTitle
            ? $"XA Database v{PluginVersion}###MainWindow"
            : "XA Database###MainWindow";
    }

    private static float UiScale => ImGuiHelpers.GlobalScale;

    private static float UiScaleSafe => ImGuiHelpers.GlobalScale;

    private static float Scale(float value)
        => value * UiScale;

    private void RefreshItemTooltipCache()
    {
        plugin.ItemLocationTooltip.RefreshCache();
    }

    private void RefreshItemTooltipCacheForCurrentSnapshot(ulong contentId, string characterName, string world, string updatedUtc)
    {
        plugin.ItemLocationTooltip.UpdateCharacterSnapshot(
            contentId,
            characterName,
            world,
            updatedUtc,
            cachedItems,
            cachedRetainerItems);
    }

    private static Vector2 ScaledVector(float x, float y)
        => ImGuiHelpers.ScaledVector2(x, y);

    private void UpdateSizeConstraints(float scale)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(300f * scale, 240f * scale),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    // ───────────────────────────────────────────────
    //  IPC Data Accessors — called by IpcProvider via Plugin.cs
    // ───────────────────────────────────────────────

    /// <summary>Returns current character name, or empty if not loaded.</summary>
    public string GetCharacterName()
    {
        try
        {
            if (plugin.Services.PlayerState.IsLoaded)
                return plugin.Services.PlayerState.CharacterName.ToString();
        }
        catch { }

        return cacheOwnerCharacterName;
    }

    /// <summary>Returns current character's gil from cached currencies.</summary>
    public int GetGil()
    {
        var gil = cachedCurrencies.Find(c => CurrencyIdentity.IsGil(c.ItemId, c.Key, c.Name));
        return gil != null ? (int)gil.Amount : 0;
    }

    /// <summary>Returns total gil across all cached retainers.</summary>
    public long GetRetainerGil()
    {
        return GetRetainerGilValue();
    }

    private long GetRetainerGilValue()
    {
        return cachedRetainers.Count > 0 ? cachedRetainers.Sum(r => (long)r.Gil) : 0L;
    }

    public string GetFcName()
    {
        return cachedFc?.Name ?? string.Empty;
    }

    public string GetFcTag()
    {
        return cachedFc?.Tag ?? string.Empty;
    }

    public int GetFcPoints()
    {
        return cachedFc?.FcPoints ?? 0;
    }

    private int GetCurrentFcChestGil()
    {
        return cachedFc?.FcGil ?? 0;
    }

    /// <summary>Returns FC info as pipe-delimited string: Name|Tag|Points|Rank. Empty if no FC.</summary>
    public string GetFcInfo()
    {
        if (cachedFc == null) return string.Empty;
        return $"{cachedFc.Name}|{cachedFc.Tag}|{cachedFc.FcPoints}|{cachedFc.Rank}";
    }

    private sealed class CurrencyDisplayEntry
    {
        public string Key { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public long Amount { get; init; }
        public int Cap { get; init; }
        public bool IsGilLike { get; init; }
    }

    private List<CurrencyDisplayEntry> BuildCurrencyDisplayEntries()
    {
        var displayCurrencies = cachedCurrencies
            .Select(entry => new CurrencyDisplayEntry
            {
                Key = CurrencyIdentity.ResolveKey(entry.ItemId, entry.Key, entry.Name),
                Category = entry.Category,
                Name = entry.Name,
                Amount = entry.Amount,
                Cap = entry.Cap,
                IsGilLike = CurrencyIdentity.IsGil(entry.ItemId, entry.Key, entry.Name),
            })
            .ToList();

        int FindCommonCurrencyIndex(string key)
        {
            return displayCurrencies.FindIndex(entry =>
                entry.Category.Equals("Common", StringComparison.OrdinalIgnoreCase)
                && entry.Key.Equals(key, StringComparison.Ordinal));
        }

        if (cachedFc != null)
        {
            var fcChestEntry = new CurrencyDisplayEntry
            {
                Key = "fc-chest",
                Category = "Common",
                Name = "FC Chest",
                Amount = GetCurrentFcChestGil(),
                Cap = 999_999_999,
                IsGilLike = true,
            };

            var gilIndex = FindCommonCurrencyIndex(CurrencyIdentity.GilItemKey);
            if (gilIndex >= 0)
                displayCurrencies.Insert(gilIndex + 1, fcChestEntry);
            else
                displayCurrencies.Add(fcChestEntry);
        }

        var retainerGil = GetRetainerGilValue();
        if (cachedRetainers.Count == 0 && retainerGil <= 0)
            return displayCurrencies;

        var retainerGilEntry = new CurrencyDisplayEntry
        {
            Key = "retainer-gil",
            Category = "Common",
            Name = "Retainer Gil",
            Amount = retainerGil,
            Cap = 999_999_999,
            IsGilLike = true,
        };

        var fcChestIndex = FindCommonCurrencyIndex("fc-chest");
        if (fcChestIndex >= 0)
            displayCurrencies.Insert(fcChestIndex + 1, retainerGilEntry);
        else
        {
            var gilIndex = FindCommonCurrencyIndex(CurrencyIdentity.GilItemKey);
            if (gilIndex >= 0)
                displayCurrencies.Insert(gilIndex + 1, retainerGilEntry);
            else
                displayCurrencies.Add(retainerGilEntry);
        }

        return displayCurrencies;
    }

    private void ApplyFreeCompanyGilOwnership(ulong currentContentId, string currentCharacterName)
    {
        if (cachedFc == null)
            return;

        NormalizeFreeCompanyGilObservation(cachedFc);

        if (FreeCompanyCollector.HasObservedFcChestGil
            && (FreeCompanyCollector.LastObservedFcGilFcId == 0
                || cachedFc.FcId == 0
                || cachedFc.FcId == FreeCompanyCollector.LastObservedFcGilFcId))
        {
            cachedFc.FcGil = FreeCompanyCollector.LastFcGil;
            cachedFc.FcGilObserved = true;
            return;
        }

        if (cachedFc.FcGilObserved)
            return;

        if (!TryRestorePersistedFreeCompanyGil(currentContentId, out var sourceContentId))
            return;

        plugin.Services.Log.Debug(
            $"[XA] Restored FC chest gil {cachedFc.FcGil:N0} for {currentCharacterName} (cid={currentContentId}, sourceCid={sourceContentId}, fcId={cachedFc.FcId}).");
    }

    private bool IsCurrentCharacterFcMaster(string currentCharacterName)
    {
        if (cachedFc == null || cachedFc.FcId == 0)
            return false;

        var normalizedCurrentName = NormalizeCharacterName(currentCharacterName);
        var normalizedMasterName = NormalizeCharacterName(cachedFc.Master);
        return normalizedCurrentName.Length > 0
            && normalizedCurrentName.Equals(normalizedMasterName, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeCharacterName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var normalized = value.Trim();
        var atIndex = normalized.IndexOf('@');
        if (atIndex >= 0)
            normalized = normalized[..atIndex].Trim();

        return normalized;
    }

    private static void NormalizeFreeCompanyGilObservation(FreeCompanyEntry fc)
    {
        if (fc.FcGil > 0)
            fc.FcGilObserved = true;
    }

    private bool TryRestorePersistedFreeCompanyGil(ulong currentContentId, out ulong sourceContentId)
    {
        sourceContentId = 0;
        if (cachedFc == null || cachedFc.FcId == 0)
            return false;

        XaCharacterSnapshotData? bestSnapshot = null;
        foreach (var snapshot in plugin.Snapshots.All().Values)
        {
            var snapshotFc = snapshot.FreeCompany;
            if (snapshotFc == null || snapshotFc.FcId != cachedFc.FcId)
                continue;

            NormalizeFreeCompanyGilObservation(snapshotFc);
            if (!snapshotFc.FcGilObserved)
                continue;

            if (bestSnapshot == null
                || !SnapshotTime.IsSameOrNewer(bestSnapshot.Row.UpdatedUtc, snapshot.Row.UpdatedUtc)
                || (string.Equals(snapshot.Row.UpdatedUtc, bestSnapshot.Row.UpdatedUtc, StringComparison.Ordinal)
                    && snapshot.Row.ContentId == currentContentId))
            {
                bestSnapshot = snapshot;
            }
        }

        if (bestSnapshot?.FreeCompany == null)
            return false;

        cachedFc.FcGil = bestSnapshot.FreeCompany.FcGil;
        cachedFc.FcGilObserved = bestSnapshot.FreeCompany.FcGilObserved || bestSnapshot.FreeCompany.FcGil > 0;
        sourceContentId = bestSnapshot.Row.ContentId;
        return true;
    }

    /// <summary>Returns FC estate info (plot location string). Empty if none.</summary>
    public string GetPlotInfo()
    {
        if (cachedFc == null || string.IsNullOrEmpty(cachedFc.Estate)) return string.Empty;
        return cachedFc.Estate;
    }

    /// <summary>Returns personal estate and apartment as pipe-delimited: Estate|Apartment.</summary>
    public string GetPersonalPlotInfo()
    {
        return $"{cachedPersonalEstate}|{cachedApartment}";
    }

    public string GetApartment()
    {
        return cachedApartment;
    }

    public string GetCharacterSummaryJson()
    {
        try
        {
            var contentId = viewingContentId ?? (plugin.Services.PlayerState.IsLoaded ? plugin.Services.PlayerState.ContentId : 0UL);
            var characterName = viewingContentId.HasValue
                ? viewingCharName
                : GetCharacterName();
            var summary = new
            {
                ipcContractVersion = IpcContractInfo.CurrentVersion,
                characterSummaryVersion = IpcContractInfo.CharacterSummaryJsonVersion,
                version = BuildInfo.Version,
                contentId,
                characterName,
                gil = GetGil(),
                retainerGil = GetRetainerGilValue(),
                retainerCount = cachedRetainers.Count,
                fcName = GetFcName(),
                fcTag = GetFcTag(),
                fcPoints = GetFcPoints(),
                fcEstate = GetPlotInfo(),
                personalEstate = cachedPersonalEstate,
                apartment = cachedApartment,
                trigger = lastSnapshotResult?.Trigger.ToString() ?? string.Empty,
                aetherytes = InventoryCapturePolicy.IsSameOwner(cacheOwnerContentId, contentId)
                    ? cachedAetherytes
                    : new AetheryteSnapshot(),
                triggerDetail = lastSnapshotResult?.TriggerDetail ?? string.Empty,
                lastSnapshotAtUtc = lastSnapshotResult?.SavedAtUtc ?? string.Empty,
                snapshotQuality = lastSnapshotResult?.Quality ?? GetSnapshotQualityLabel(),
                warnings = lastSnapshotResult?.Warnings ?? new List<string>()
            };
            return JsonSerializer.Serialize(summary);
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] IPC GetCharacterSummaryJson error: {ex}");
            return string.Empty;
        }
    }

    public string GetAccountCharacterListJson()
    {
        var warnings = new List<string>();
        try
        {
            var snapshots = plugin.Snapshots.Roster()
                .Where(snapshot => plugin.IsCharacterVisible(snapshot.ContentId))
                .ToList();
            var legacyRows = plugin.CharacterRepo.GetAllLegacy()
                .Where(row => plugin.IsCharacterVisible(row.ContentId))
                .ToList();
            var characters = BuildMergedAccountCharacterListRows(snapshots, legacyRows);

            if (plugin.CharacterVisibility.IsFiltering)
                warnings.Add("Honor AutoRetainer Exclusions is active; only registered, non-excluded characters are included.");

            if (snapshots.Count == 0 && legacyRows.Count == 0)
                warnings.Add("No local XA Database character rows exist on this client.");
            else if (snapshots.Count == 0)
                warnings.Add("No xa_characters snapshot rows exist; using legacy/basic character rows only.");

            var legacyRowsWithoutJobs = characters.Count(static row =>
                string.Equals(row.Source, "legacy", StringComparison.OrdinalIgnoreCase) && row.Jobs.Count == 0);
            if (legacyRowsWithoutJobs > 0)
                warnings.Add($"Legacy/basic character row(s) have no job detail: {legacyRowsWithoutJobs}.");

            return SerializeAccountCharacterListResponse(true, snapshots.Count, legacyRows.Count, characters, warnings);
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] IPC GetAccountCharacterListJson error: {ex}");
            warnings.Add($"GetAccountCharacterListJson failed: {ex.Message}");
            return SerializeAccountCharacterListResponse(false, 0, 0, new List<AccountCharacterListIpcCharacter>(), warnings);
        }
    }

    private static string SerializeAccountCharacterListResponse(
        bool isFullRosterAvailable,
        int xaSnapshotRows,
        int legacyRows,
        List<AccountCharacterListIpcCharacter> characters,
        List<string> warnings)
    {
        var response = new AccountCharacterListIpcResponse
        {
            Version = IpcContractInfo.AccountCharacterListJsonVersion,
            IpcContractVersion = IpcContractInfo.CurrentVersion,
            GeneratedAtUtc = DateTime.UtcNow,
            IsFullRosterAvailable = isFullRosterAvailable,
            XaSnapshotRows = xaSnapshotRows,
            LegacyRows = legacyRows,
            MergedRows = characters.Count,
            DataCenterCounts = BuildRosterCountMap(characters, static row => row.DataCenterName),
            WorldCounts = BuildRosterCountMap(characters, static row => row.WorldName),
            Characters = characters,
            Warnings = warnings.Distinct(StringComparer.Ordinal).ToList(),
        };

        return JsonSerializer.Serialize(response, CurrentCharacterItemsJsonOptions);
    }

    private List<AccountCharacterListIpcCharacter> BuildMergedAccountCharacterListRows(
        IReadOnlyList<XaCharacterRosterData> snapshots,
        IReadOnlyList<CharacterRow> legacyRows)
    {
        var merged = new List<AccountCharacterListIpcCharacter>();
        var seenContentIds = new HashSet<ulong>();
        var seenCharacterKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var snapshot in snapshots)
            TryAddAccountCharacterListRow(merged, seenContentIds, seenCharacterKeys, BuildAccountCharacterListRow(snapshot));

        foreach (var legacyRow in legacyRows)
            TryAddAccountCharacterListRow(merged, seenContentIds, seenCharacterKeys, BuildAccountCharacterListRow(legacyRow));

        return merged
            .OrderByDescending(static row => ParseSnapshotSortUtc(row.LastSnapshotUtc))
            .ThenBy(static row => row.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static row => row.WorldName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void TryAddAccountCharacterListRow(
        List<AccountCharacterListIpcCharacter> rows,
        HashSet<ulong> seenContentIds,
        HashSet<string> seenCharacterKeys,
        AccountCharacterListIpcCharacter row)
    {
        if (row.ContentId == 0 && string.IsNullOrWhiteSpace(row.CharacterKey))
            return;

        if (row.ContentId != 0 && seenContentIds.Contains(row.ContentId))
            return;

        if (!string.IsNullOrWhiteSpace(row.CharacterKey) && seenCharacterKeys.Contains(row.CharacterKey))
            return;

        if (row.ContentId != 0)
            seenContentIds.Add(row.ContentId);
        if (!string.IsNullOrWhiteSpace(row.CharacterKey))
            seenCharacterKeys.Add(row.CharacterKey);

        rows.Add(row);
    }

    private AccountCharacterListIpcCharacter BuildAccountCharacterListRow(XaCharacterRosterData snapshot)
    {
        var rowIdsByAbbreviation = GetClassJobRowIdsByAbbreviation();
        var saved = plugin.Snapshots.Get(snapshot.ContentId);
        var resolvedJobs = saved != null ? ResolveStoredJobs(saved) :
            JobCollector.ResolveSavedJobs(plugin.Services.DataManager, snapshot.Jobs, [], snapshot.ContentId);
        var jobRows = JobAvailability.Project(resolvedJobs)
            .Where(static job => job.IsAvailable)
            .Select(job => new AccountCharacterListIpcJob
            {
                JobId = job.ClassJobId != 0 ? job.ClassJobId :
                    rowIdsByAbbreviation.TryGetValue(job.Abbreviation.Trim(), out var rowId) ? rowId : 0,
                JobAbbrev = job.Abbreviation,
                JobName = job.Name,
                Category = job.Category,
                Level = job.Level,
                LevelCap = job.LevelCap,
                IsUnlocked = job.IsAvailable,
                CanonicalJobId = job.CanonicalClassJobId,
                CanonicalJobAbbrev = job.CanonicalAbbreviation,
                IsJobUnlocked = job.IsJobUnlocked,
                UnlockEvidence = job.UnlockEvidence.ToString(),
                IsUnknown = job.IsUnknown,
            })
            .OrderBy(static job => job.JobId == 0 ? uint.MaxValue : job.JobId)
            .ThenBy(static job => job.JobAbbrev, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AccountCharacterListIpcCharacter
        {
            ContentId = snapshot.ContentId,
            CharacterKey = BuildRosterCharacterKey(snapshot.CharacterName, snapshot.World),
            CharacterName = snapshot.CharacterName,
            WorldName = snapshot.World,
            DataCenterName = snapshot.Datacenter,
            LastSnapshotUtc = snapshot.UpdatedUtc,
            SnapshotVersion = snapshot.SnapshotVersion,
            SnapshotQuality = ResolvePersistedSnapshotQuality(snapshot.ContentId, snapshot.UpdatedUtc, snapshot.ParseErrors),
            Source = "xa_characters",
            JobLevels = jobRows
                .Where(static job => job.JobId != 0)
                .GroupBy(static job => job.JobId)
                .ToDictionary(static group => group.Key, static group => group.Max(job => job.Level)),
            Jobs = jobRows,
        };
    }

    private static AccountCharacterListIpcCharacter BuildAccountCharacterListRow(CharacterRow legacyRow)
        => new()
        {
            ContentId = legacyRow.ContentId,
            CharacterKey = BuildRosterCharacterKey(legacyRow.Name, legacyRow.World),
            CharacterName = legacyRow.Name,
            WorldName = legacyRow.World,
            DataCenterName = XaCharacterSnapshotRepository.ResolveDatacenter(legacyRow.World, legacyRow.Datacenter),
            LastSnapshotUtc = string.IsNullOrWhiteSpace(legacyRow.LastSeenUtc) ? legacyRow.CreatedUtc : legacyRow.LastSeenUtc,
            SnapshotVersion = 0,
            SnapshotQuality = "legacy-basic",
            Source = "legacy",
        };

    private static Dictionary<string, int> BuildRosterCountMap(
        IReadOnlyList<AccountCharacterListIpcCharacter> characters,
        Func<AccountCharacterListIpcCharacter, string> selector)
        => characters
            .GroupBy(character => NormalizeRosterCountKey(selector(character)), StringComparer.OrdinalIgnoreCase)
            .OrderBy(static group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static group => group.Key, static group => group.Count(), StringComparer.OrdinalIgnoreCase);

    private static string NormalizeRosterCountKey(string value)
        => string.IsNullOrWhiteSpace(value) ? "Unknown" : value.Trim();

    private static string BuildRosterCharacterKey(string characterName, string worldName)
    {
        var name = string.IsNullOrWhiteSpace(characterName) ? "Unknown" : characterName.Trim();
        var world = string.IsNullOrWhiteSpace(worldName) ? "Unknown" : worldName.Trim();
        return $"{name}@{world}";
    }

    private static DateTime ParseSnapshotSortUtc(string value)
        => SnapshotTime.TryParseUtc(value, out var parsedUtc) ? parsedUtc : DateTime.MinValue;

    private Dictionary<string, uint> GetClassJobRowIdsByAbbreviation()
        => classJobRowIdsByAbbreviation ??= JobCollector.BuildAbbreviationRowIdMap(plugin.Services.DataManager);

    public string GetLastSnapshotResultJson()
    {
        try
        {
            return lastSnapshotResult != null ? JsonSerializer.Serialize(lastSnapshotResult) : string.Empty;
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] IPC GetLastSnapshotResultJson error: {ex}");
            return string.Empty;
        }
    }

    /// <summary>Cross-character item search by name. Returns pipe-delimited results (one per line).</summary>
    public string SearchItems(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length < 2) return string.Empty;
        try
        {
            var results = SearchSnapshotItemsByName(query, null);
            if (results.Count == 0) return string.Empty;
            return string.Join("\n", results.Select(r =>
                $"{r.CharacterName}|{r.World}|{r.ContainerName}|{r.ItemName}|{r.ItemId}|{r.Quantity}|{r.IsHq}"));
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] IPC SearchItems error: {ex}");
            return string.Empty;
        }
    }

    /// <summary>Returns unique Character@World keys whose persisted snapshot contains any exact requested item key.</summary>
    public string GetMatchingCharactersForItems(string itemKeysPayload)
    {
        if (string.IsNullOrWhiteSpace(itemKeysPayload))
            return string.Empty;
        try
        {
            var itemKeys = itemKeysPayload
                .Split(new[] { ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(key => !string.IsNullOrWhiteSpace(key))
                .ToHashSet(StringComparer.Ordinal);
            if (itemKeys.Count == 0)
                return string.Empty;

            var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var snapshot in plugin.Snapshots.ItemSections())
            {
                if (!plugin.IsCharacterVisible(snapshot.ContentId))
                    continue;

                if (!SnapshotContainsAnyMatchingItem(snapshot, itemKeys))
                    continue;
                matches.Add($"{snapshot.CharacterName}@{snapshot.World}");
            }

            return matches.Count == 0
                ? string.Empty
                : string.Join("\n", matches.OrderBy(key => key, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] IPC GetMatchingCharactersForItems error: {ex}");
            return string.Empty;
        }
    }

    /// <summary>Current-character scoped item search for automation-safe IPC consumers.</summary>
    public string SearchCurrentCharacterItemsJson(string requestJson)
    {
        var warnings = new List<string>();
        var request = ParseCurrentCharacterItemsRequest(requestJson, warnings);
        var requestItemIds = request.ItemIds ?? new List<uint>();
        var requestSources = request.Sources ?? new List<string>();
        var requestedItemIds = requestItemIds
            .Where(itemId => itemId > 0)
            .Distinct()
            .ToHashSet();
        var requestedSources = requestSources
            .Where(source => !string.IsNullOrWhiteSpace(source))
            .Select(source => source.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var includeRetainers = requestedSources.Count == 0
            || requestedSources.Any(source =>
                source.Equals("all", StringComparison.OrdinalIgnoreCase)
                || source.Equals("retainer", StringComparison.OrdinalIgnoreCase)
                || source.Equals("retainers", StringComparison.OrdinalIgnoreCase));

        if (requestedItemIds.Count == 0)
            warnings.Add("No itemIds were supplied; all supported current-character rows will be considered.");

        var unsupportedSources = requestedSources
            .Where(source =>
                !source.Equals("all", StringComparison.OrdinalIgnoreCase)
                && !source.Equals("retainer", StringComparison.OrdinalIgnoreCase)
                && !source.Equals("retainers", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (unsupportedSources.Count > 0)
            warnings.Add($"Unsupported sources ignored: {string.Join(", ", unsupportedSources)}.");

        var ready = plugin.Services.PlayerState.IsLoaded && plugin.Services.PlayerState.ContentId != 0;
        var contentId = ready ? plugin.Services.PlayerState.ContentId : 0UL;
        var characterName = ready ? GetCharacterName() : string.Empty;
        var world = ready ? ResolveCurrentHomeWorldName() : string.Empty;

        if (!ready)
        {
            warnings.Add("XA Database is not ready or no current content ID is available.");
            return SerializeCurrentCharacterItemsResponse(false, contentId, characterName, world, new List<CurrentCharacterItemIpcRow>(), warnings);
        }

        if (plugin.DatabaseService.IsCharacterTrackingBlocked(contentId))
        {
            warnings.Add("Character tracking is blocked.");
            return SerializeCurrentCharacterItemsResponse(false, contentId, characterName, world, new List<CurrentCharacterItemIpcRow>(), warnings);
        }

        if (!includeRetainers)
        {
            warnings.Add("No supported sources were requested. Supported source: retainers.");
            return SerializeCurrentCharacterItemsResponse(true, contentId, characterName, world, new List<CurrentCharacterItemIpcRow>(), warnings);
        }

        try
        {
            var snapshot = plugin.Snapshots.ItemSections().FirstOrDefault(candidate => candidate.ContentId == contentId);
            if (snapshot == null)
            {
                warnings.Add("No saved snapshot exists for the current character.");
                return SerializeCurrentCharacterItemsResponse(true, contentId, characterName, world, new List<CurrentCharacterItemIpcRow>(), warnings);
            }

            if (!string.IsNullOrWhiteSpace(snapshot.CharacterName))
                characterName = snapshot.CharacterName;
            if (!string.IsNullOrWhiteSpace(snapshot.World))
                world = snapshot.World;

            var snapshotQuality = ResolvePersistedSnapshotQuality(contentId, snapshot.UpdatedUtc, snapshot.ParseErrors);
            if (IsSnapshotUpdatedUtcStale(snapshot.UpdatedUtc))
                warnings.Add("Current-character snapshot is stale; retainer inventory may need a fresh save.");
            if (snapshot.ParseErrors.Count > 0)
                warnings.Add("Current-character snapshot contains one or more malformed persisted sections.");

            var normalizedRetainers = XaCharacterSnapshotRepository.NormalizeRetainerPayload(
                snapshot.Retainers,
                new List<RetainerListingEntry>(),
                snapshot.RetainerItems,
                contentId);
            if (normalizedRetainers.Retainers.Count == 0)
                warnings.Add("No current-character retainers are present in the saved snapshot.");
            if (normalizedRetainers.RetainerItems.Count == 0)
                warnings.Add("No current-character retainer inventory rows are present in the saved snapshot.");

            var retainerById = normalizedRetainers.Retainers.ToDictionary(retainer => retainer.RetainerId);
            var rows = new List<CurrentCharacterItemIpcRow>();
            foreach (var item in normalizedRetainers.RetainerItems)
            {
                if (requestedItemIds.Count > 0 && !requestedItemIds.Contains(item.ItemId))
                    continue;
                if (!request.IncludeZeroQuantity && item.Quantity <= 0)
                    continue;
                if (!retainerById.TryGetValue(item.RetainerId, out var retainer))
                    continue;

                rows.Add(new CurrentCharacterItemIpcRow
                {
                    Source = "retainer",
                    OwnerContentId = retainer.OwnerContentId == 0 ? contentId : retainer.OwnerContentId,
                    RetainerId = item.RetainerId,
                    RetainerName = item.RetainerName,
                    ContainerName = $"Retainer: {item.RetainerName}",
                    ItemId = item.ItemId,
                    ItemName = item.ItemName,
                    Quantity = item.Quantity,
                    IsHq = item.IsHq,
                    LastSeenUtc = snapshot.UpdatedUtc,
                    SnapshotQuality = snapshotQuality,
                });
            }

            return SerializeCurrentCharacterItemsResponse(true, contentId, characterName, world, rows, warnings);
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] IPC SearchCurrentCharacterItemsJson error: {ex}");
            warnings.Add($"SearchCurrentCharacterItemsJson failed: {ex.Message}");
            return SerializeCurrentCharacterItemsResponse(true, contentId, characterName, world, new List<CurrentCharacterItemIpcRow>(), warnings);
        }
    }

    private static CurrentCharacterItemsIpcRequest ParseCurrentCharacterItemsRequest(string requestJson, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(requestJson))
            return new CurrentCharacterItemsIpcRequest();

        try
        {
            var request = JsonSerializer.Deserialize<CurrentCharacterItemsIpcRequest>(requestJson, CurrentCharacterItemsJsonOptions)
                ?? new CurrentCharacterItemsIpcRequest();
            if (request.Version > IpcContractInfo.CurrentCharacterItemsJsonVersion)
                warnings.Add($"Request version {request.Version} is newer than supported version {IpcContractInfo.CurrentCharacterItemsJsonVersion}; best-effort parsing was used.");
            return request;
        }
        catch (JsonException)
        {
            warnings.Add("Request JSON was invalid; default request was used.");
            return new CurrentCharacterItemsIpcRequest();
        }
    }

    private static string SerializeCurrentCharacterItemsResponse(
        bool ready,
        ulong contentId,
        string characterName,
        string world,
        List<CurrentCharacterItemIpcRow> rows,
        List<string> warnings)
    {
        var response = new CurrentCharacterItemsIpcResponse
        {
            Version = IpcContractInfo.CurrentCharacterItemsJsonVersion,
            IpcContractVersion = IpcContractInfo.CurrentVersion,
            Ready = ready,
            Character = new CurrentCharacterItemsIpcCharacter
            {
                ContentId = contentId,
                Name = characterName,
                World = world,
            },
            Rows = rows,
            Warnings = warnings.Distinct(StringComparer.Ordinal).ToList(),
        };

        return JsonSerializer.Serialize(response, CurrentCharacterItemsJsonOptions);
    }

    private string ResolvePersistedSnapshotQuality(
        ulong contentId,
        string updatedUtc,
        IReadOnlyDictionary<string, string> parseErrors)
    {
        if (lastSnapshotResult != null && lastSnapshotResult.ContentId == contentId)
            return string.IsNullOrWhiteSpace(lastSnapshotResult.Quality)
                ? GetSnapshotQualityLabel(lastSnapshotResult)
                : lastSnapshotResult.Quality;

        return SnapshotQualityResolver.ToLabel(SnapshotQualityResolver.ClassifyPersisted(
            updatedUtc,
            parseErrors.Count > 0,
            DateTime.UtcNow,
            SnapshotStaleThresholdMinutes));
    }

    private static bool IsSnapshotUpdatedUtcStale(string updatedUtc)
        => SnapshotQualityResolver.IsStale(updatedUtc, DateTime.UtcNow, SnapshotStaleThresholdMinutes);

    private string ResolveCurrentHomeWorldName()
    {
        try { return plugin.Services.PlayerState.HomeWorld.Value.Name.ToString(); }
        catch { }

        try { return plugin.Services.ObjectTable.LocalPlayer?.HomeWorld.Value.Name.ToString() ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static bool SnapshotContainsAnyMatchingItem(XaCharacterItemsData snapshot, HashSet<string> itemKeys)
    {
        foreach (var item in snapshot.AllItems)
        {
            if (itemKeys.Contains(BuildItemMatchKey(item.ItemId, item.IsHq)))
                return true;
        }

        foreach (var item in snapshot.RetainerItems)
        {
            if (itemKeys.Contains(BuildItemMatchKey(item.ItemId, item.IsHq)))
                return true;
        }

        return false;
    }

    private static string BuildItemMatchKey(uint itemId, bool isHq)
    {
        return $"{itemId}:{(isHq ? 1 : 0)}";
    }

    /// <summary>
    /// Seed all cached data from DB for the current character so the UI shows
    /// persisted data immediately (retainers, FC, inventory, etc.) without
    /// requiring in-game window visits first.
    /// </summary>
    private void SeedFromDatabase()
    {
        var playerState = plugin.Services.PlayerState;
        if (!playerState.IsLoaded || plugin.DatabaseService.IsCharacterTrackingBlocked(playerState.ContentId))
            return;

        try
        {
            var contentId = playerState.ContentId;
            var snapshot = plugin.Snapshots.Get(contentId);
            if (snapshot != null)
                ApplySnapshotToCache(snapshot);

            plugin.Services.Log.Information("[XA] Seeded cached data from database for current character.");
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Error seeding data from DB: {ex}");
        }
    }

    public void RefreshData()
    {
        var playerState = plugin.Services.PlayerState;
        if (plugin.DatabaseService.IsCharacterTrackingBlocked(playerState.ContentId))
        {
            if (!viewingContentId.HasValue)
                ResetCharacterScopedCache();
            return;
        }
        if (!InventoryReadiness.CanCapture(plugin.Services))
            return;

        if (viewingContentId.HasValue && retainedLiveCharacterCache is { } retained
            && InventoryCapturePolicy.IsSameOwner(retained.OwnerContentId, playerState.ContentId))
            RestoreCharacterCacheState(retained);

        if (cacheOwnerContentId != 0 && cacheOwnerContentId != playerState.ContentId)
            ResetCharacterScopedCache();

        var localPlayer = plugin.Services.ObjectTable.LocalPlayer;
        var isOnHomeworld = localPlayer == null || localPlayer.CurrentWorld.RowId == localPlayer.HomeWorld.RowId;
        var hasReliableLiveCharacterContext = localPlayer != null
            && !plugin.Services.Condition[ConditionFlag.BetweenAreas]
            && !plugin.Services.Condition[ConditionFlag.BetweenAreas51];

        var persistedSnapshot = plugin.Snapshots.Get(playerState.ContentId);
        lastPersistedSnapshotContentId = playerState.ContentId;
        lastPersistedSnapshot = persistedSnapshot;
        if (!DataCollected && persistedSnapshot != null)
            ApplySnapshotToCache(persistedSnapshot);
        SeedLiveJournal(playerState.ContentId, persistedSnapshot?.Currencies);

        try
        {
            // The same character can change FC without logging out. Retire only
            // FC-owned state before observing the new membership and its addons.
            if (FreeCompanyCollector.TryGetCurrentFcId(out var observedFcId)
                && FreeCompanyIdentityPolicy.ShouldReset(cachedFc?.FcId ?? 0, observedFcId,
                    hasReliableLiveCharacterContext, localPlayer?.CompanyTag.TextValue.Trim()))
                ClearPersistedFreeCompanyState();
            lastCollectorSectionStates.Clear();
            ApplyCollectedSection("Currencies", CurrencyCollector.CollectSection(plugin.Services), value => cachedCurrencies = value);
            ApplyInventoryCapture(ItemCollector.CollectSection(plugin.Services));
            // Retainers: only overwrite if live collector returns data (requires summoning bell)
            var retainerSection = RetainerCollector.CollectRetainerListSection(plugin.Services, playerState.ContentId);
            var freshRetainers = retainerSection.Value;
            hasAuthoritativeLiveRetainerList = retainerSection.CanReplacePersisted;
            ApplyCollectedSection("Retainers", retainerSection, value => cachedRetainers = value);
            MergeActiveRetainerListings();
            MergeActiveRetainerInventory();
            var freeCompanySection = FreeCompanyCollector.CollectSection(plugin.Services, isOnHomeworld && hasReliableLiveCharacterContext);
            if (freeCompanySection.CanReplacePersisted && (cachedFc?.FcId ?? 0) != (freeCompanySection.Value?.FcId ?? 0))
            {
                cachedFcMembers = new List<FcMemberEntry>();
                cachedVoyages = null;
                VoyageCollector.ClearPersistedValues();
            }
            ApplyCollectedSection("Free company", freeCompanySection, value => cachedFc = value);
            ApplyCollectedSection("FC members", FcMemberCollector.CollectSection(plugin.Services, plugin.ProtectOtherPlayerContentId), value => cachedFcMembers = value);
            ApplyCollectedSection("Squadron", SquadronCollector.CollectSection(plugin.Services), value => cachedSquadron = value);

            // Collect voyage data (only available inside FC workshop)
            var voyageSection = freeCompanySection.State == SectionState.AuthoritativeEmpty
                ? SectionResult<VoyageInfo?>.AuthoritativeEmpty(null)
                : VoyageCollector.CollectSection(plugin.Services, playerState.ContentId, cachedFc?.FcId ?? 0);
            ApplyCollectedSection("Voyages", voyageSection, value => cachedVoyages = value);

            ApplyCollectedSection("Collections", CollectionCollector.CollectSection(plugin.Services), value => cachedCollections = value);
            ApplyCollectedSection("Active quests", QuestCollector.CollectActiveQuestsSection(plugin.Services), value => cachedQuests = value);
            ApplyCollectedSection("MSQ milestones", QuestCollector.CollectMsqProgressSection(plugin.Services), value => cachedMsqMilestones = value);
            ApplyCollectedSection("Aetherytes", AetheryteCollector.CollectSection(plugin.Services, playerState.ContentId), value =>
            {
                cachedAetherytes = new AetheryteSnapshot { CapturedUtc = SnapshotTime.Format(DateTime.UtcNow), Destinations = value };
                hasLiveAetheryteCapture = true;
            });
            ApplyCollectedSection("Housing", HousingCollector.CollectSection(plugin.Services, hasReliableLiveCharacterContext), value =>
            {
                cachedPersonalEstate = value.PersonalEstate;
                cachedSharedEstates = value.SharedEstates;
                cachedApartment = value.Apartment;
            });

            var journalSection = JournalCollector.CollectSection(plugin.Services);
            lastCollectorSectionStates["Journal"] = journalSection.State;
            if (journalSection.RequiresWarning)
                QueueCollectorWarning(RememberUiMessage(UiMessage.Format("SFD6A7F1D82E0E1E6", UiMessage.Authored(journalSection.State.ToString().ToLowerInvariant()), CaptureUiMessage(journalSection.Detail))));
            liveJournalObservation = JournalCollector.CaptureState();
            JournalCollector.ApplyToCurrencies(playerState.ContentId, cachedCurrencies);

            if (persistedSnapshot == null && retainerSection.State == SectionState.AuthoritativeEmpty && freshRetainers.Count == 0)
            {
                cachedRetainers.Clear();
                cachedListings.Clear();
                cachedRetainerItems.Clear();
            }

            ApplyPersistedRetainerState(persistedSnapshot);

            if (string.IsNullOrEmpty(cachedPersonalEstate) && !hasReliableLiveCharacterContext && persistedSnapshot != null)
                cachedPersonalEstate = persistedSnapshot.Row.PersonalEstate;
            if (string.IsNullOrEmpty(cachedSharedEstates) && persistedSnapshot != null)
                cachedSharedEstates = persistedSnapshot.Row.SharedEstates;
            if (string.IsNullOrEmpty(cachedApartment) && !hasReliableLiveCharacterContext && persistedSnapshot != null)
                cachedApartment = persistedSnapshot.Row.Apartment;
            if (persistedSnapshot != null)
                cachedPersonalEstate = XaCharacterSnapshotRepository.PreferSizedPersonalEstateValue(cachedPersonalEstate, persistedSnapshot.Row.PersonalEstate);

            if (cachedFc == null)
            {
                if (persistedSnapshot != null && (!isOnHomeworld || !hasReliableLiveCharacterContext) && persistedSnapshot.FreeCompany != null)
                {
                    cachedFc = new FreeCompanyEntry
                    {
                        FcId = persistedSnapshot.FreeCompany.FcId,
                        Name = persistedSnapshot.FreeCompany.Name,
                        Tag = persistedSnapshot.FreeCompany.Tag,
                        Master = persistedSnapshot.FreeCompany.Master,
                        Rank = persistedSnapshot.FreeCompany.Rank,
                        GrandCompany = persistedSnapshot.FreeCompany.GrandCompany,
                        GrandCompanyName = persistedSnapshot.FreeCompany.GrandCompanyName,
                        OnlineMembers = persistedSnapshot.FreeCompany.OnlineMembers,
                    TotalMembers = persistedSnapshot.FreeCompany.TotalMembers,
                    HomeWorldId = persistedSnapshot.FreeCompany.HomeWorldId,
                    FcPoints = persistedSnapshot.FreeCompany.FcPoints,
                    FcGil = persistedSnapshot.FreeCompany.FcGil,
                    FcGilObserved = persistedSnapshot.FreeCompany.FcGilObserved || persistedSnapshot.FreeCompany.FcGil > 0,
                    Estate = persistedSnapshot.FreeCompany.Estate,
                };
                }
                else if (isOnHomeworld && hasReliableLiveCharacterContext)
                {
                    ClearPersistedFreeCompanyState();
                }
            }
            else if (persistedSnapshot?.FreeCompany != null
                && FreeCompanyIdentityPolicy.CanReuse(cachedFc.FcId, persistedSnapshot.FreeCompany.FcId))
            {
                var persistedFc = persistedSnapshot.FreeCompany;
                if (string.IsNullOrEmpty(cachedFc.Name) && !string.IsNullOrEmpty(persistedFc.Name))
                    cachedFc.Name = persistedFc.Name;
                if (!hasReliableLiveCharacterContext && string.IsNullOrEmpty(cachedFc.Tag) && !string.IsNullOrEmpty(persistedFc.Tag))
                    cachedFc.Tag = persistedFc.Tag;
                if (string.IsNullOrEmpty(cachedFc.Master) && !string.IsNullOrEmpty(persistedFc.Master))
                    cachedFc.Master = persistedFc.Master;
                if (cachedFc.Rank == 0 && persistedFc.Rank > 0)
                    cachedFc.Rank = persistedFc.Rank;
                if (cachedFc.GrandCompany == 0 && persistedFc.GrandCompany > 0)
                    cachedFc.GrandCompany = persistedFc.GrandCompany;
                if (string.IsNullOrEmpty(cachedFc.GrandCompanyName) && !string.IsNullOrEmpty(persistedFc.GrandCompanyName))
                    cachedFc.GrandCompanyName = persistedFc.GrandCompanyName;
                if (cachedFc.TotalMembers == 0 && persistedFc.TotalMembers > 0)
                    cachedFc.TotalMembers = persistedFc.TotalMembers;
                if (cachedFc.HomeWorldId == 0 && persistedFc.HomeWorldId > 0)
                    cachedFc.HomeWorldId = persistedFc.HomeWorldId;
                if (cachedFc.FcPoints == 0 && persistedFc.FcPoints > 0)
                    cachedFc.FcPoints = persistedFc.FcPoints;
                if (cachedFc.FcGil == 0 && !cachedFc.FcGilObserved && persistedFc.FcGil > 0)
                    cachedFc.FcGil = persistedFc.FcGil;
                if (!cachedFc.FcGilObserved && (persistedFc.FcGilObserved || persistedFc.FcGil > 0))
                    cachedFc.FcGilObserved = true;
                if (string.IsNullOrEmpty(cachedFc.Estate) && !string.IsNullOrEmpty(persistedFc.Estate))
                    cachedFc.Estate = persistedFc.Estate;
            }

            if (cachedFc != null)
            {
                FreeCompanyCollector.SeedPersistedValues(cachedFc.FcPoints, cachedFc.Estate, cachedFc.Name, cachedFc.Tag, cachedFc.Rank, cachedFc.FcGil, cachedFc.FcGilObserved, cachedFc.FcId);
                if (cachedFc.FcPoints == 0 && FreeCompanyCollector.LastFcPoints > 0)
                    cachedFc.FcPoints = FreeCompanyCollector.LastFcPoints;
                if (cachedFc.FcGil == 0 && (FreeCompanyCollector.LastFcGil > 0 || FreeCompanyCollector.HasObservedFcChestGil))
                {
                    cachedFc.FcGil = FreeCompanyCollector.LastFcGil;
                    cachedFc.FcGilObserved = true;
                }
                if (cachedFc.Rank == 0 && FreeCompanyCollector.LastFcRank > 0)
                    cachedFc.Rank = FreeCompanyCollector.LastFcRank;
                if (string.IsNullOrEmpty(cachedFc.Estate) && !string.IsNullOrEmpty(FreeCompanyCollector.LastEstate))
                    cachedFc.Estate = FreeCompanyCollector.LastEstate;
                if (string.IsNullOrEmpty(cachedFc.Name) && !string.IsNullOrEmpty(FreeCompanyCollector.LastFcName))
                    cachedFc.Name = FreeCompanyCollector.LastFcName;
                if (!hasReliableLiveCharacterContext && string.IsNullOrEmpty(cachedFc.Tag) && !string.IsNullOrEmpty(FreeCompanyCollector.LastFcTag))
                    cachedFc.Tag = FreeCompanyCollector.LastFcTag;
            }

            ApplyFreeCompanyGilOwnership(playerState.ContentId, playerState.CharacterName.ToString());

            if (cachedFc != null && cachedFcMembers.Count == 0 && persistedSnapshot != null && persistedSnapshot.FcMembers.Count > 0
                && FreeCompanyIdentityPolicy.CanReuse(cachedFc.FcId, persistedSnapshot.FreeCompany?.FcId ?? 0))
            {
                cachedFcMembers = persistedSnapshot.FcMembers.Select(member => new FcMemberEntry
                {
                    ContentId = member.ContentId,
                    Name = member.Name,
                    Job = member.Job,
                    JobName = member.JobName,
                    OnlineStatus = member.OnlineStatus,
                    CurrentWorld = member.CurrentWorld,
                    CurrentWorldName = member.CurrentWorldName,
                    HomeWorld = member.HomeWorld,
                    HomeWorldName = member.HomeWorldName,
                    GrandCompany = member.GrandCompany,
                    RankSort = member.RankSort,
                    RankName = member.RankName,
                }).ToList();
            }
            ApplyFcMemberRankNames(persistedSnapshot);

            // Load persisted squadron data from DB if not in barracks
            if (cachedSquadron == null && persistedSnapshot != null)
                cachedSquadron = persistedSnapshot.Squadron;

            // Load persisted voyage data from DB if not in workshop
            if (cachedVoyages == null && cachedFc != null && persistedSnapshot != null
                && FreeCompanyIdentityPolicy.CanReuse(cachedFc.FcId, persistedSnapshot.FreeCompany?.FcId ?? 0))
                cachedVoyages = persistedSnapshot.Voyages;

            // Personal housing: no DB fallback needed here — GetOwnedHouseId works from anywhere.
            // The collector already validates sentinel data, so empty = character doesn't own that type.
            // Stale DB data is cleared on save.

            NormalizeCachedRetainerState(playerState.ContentId);

            lastRefreshTime = DateTime.UtcNow;
            cacheOwnerContentId = playerState.ContentId;
            cacheOwnerCharacterName = playerState.CharacterName.ToString();
            DataCollected = true;

            // Reset character selector to current character
            viewingContentId = null;
            selectedCharacterIndex = -1;
            viewingCharName = string.Empty;
            RememberLiveCharacterCache();

            plugin.Services.Log.Information("[XA] Data refreshed successfully.");
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Error refreshing data: {ex}");
        }
    }

    public SaveSnapshotResult RefreshAndSave(SnapshotTrigger trigger = SnapshotTrigger.Manual, string triggerDetail = "Manual refresh")
    {
        if (plugin.DatabaseService.IsCharacterTrackingBlocked(plugin.Services.PlayerState.ContentId))
            return FinishCaptureSkipped(trigger, triggerDetail, RememberUiMessage(UiMessage.Key("S77C25F89EDB3A236")));
        if (!InventoryReadiness.CanCapture(plugin.Services))
            return QueueRefreshAndSave(trigger, triggerDetail);

        var viewedState = viewingContentId.HasValue && trigger != SnapshotTrigger.Manual ? CaptureCharacterCacheState() : null;
        var viewedId = viewingContentId;
        var viewedName = viewingCharName;
        var viewedIndex = selectedCharacterIndex;
        try
        {
            RefreshData();
            return SaveToDatabase(trigger, triggerDetail);
        }
        finally
        {
            if (viewedState != null)
            {
                RestoreCharacterCacheState(viewedState);
                viewingContentId = viewedId;
                viewingCharName = viewedName;
                selectedCharacterIndex = viewedIndex;
            }
        }
    }

    public SaveSnapshotResult QueueRefreshAndSave(SnapshotTrigger trigger = SnapshotTrigger.Manual, string triggerDetail = "Manual refresh")
    {
        var owner = plugin.Services.ClientState.IsLoggedIn ? plugin.Services.PlayerState.ContentId : 0;
        if (owner == 0)
            return FinishCaptureSkipped(trigger, triggerDetail, RememberUiMessage(UiMessage.Key("SA2121F16853860BC")));
        if (plugin.DatabaseService.IsCharacterTrackingBlocked(owner))
            return FinishCaptureSkipped(trigger, triggerDetail, RememberUiMessage(UiMessage.Key("S13D41EA5C48B57AC")));

        refreshAndSaveQueued = true;
        queuedSaveContentId = owner;
        queuedRefreshAndSaveTrigger = trigger;
        queuedRefreshAndSaveDetail = triggerDetail;
        var queuedAtUtc = DateTime.UtcNow;

        var queuedResult = new SaveSnapshotResult
        {
            Success = false,
            Pending = true,
            ContentId = owner,
            Trigger = trigger,
            TriggerDetail = triggerDetail,
            SavedAtUtc = SnapshotTime.Format(queuedAtUtc),
            SavedAtLocal = SnapshotTime.FormatLocal(queuedAtUtc),
            RefreshedAtUtc = lastRefreshTime > DateTime.MinValue ? SnapshotTime.Format(lastRefreshTime) : string.Empty,
            RefreshedAtLocal = lastRefreshTime > DateTime.MinValue ? SnapshotTime.FormatLocal(lastRefreshTime) : string.Empty,
            Summary = RememberUiMessage(UiMessage.Format("SCF831580BA2855D7", CaptureTriggerDetail(triggerDetail))),
            Quality = "Saving"
        };

        lastSnapshotResult = queuedResult;
        AddTaskLog(RememberUiMessage(UiMessage.Format("S1C460C24A8D12A85", UiMessage.Authored(trigger.ToString()), CaptureTriggerDetail(triggerDetail))));
        return queuedResult;
    }

    public void ProcessDeferredWork()
    {
        ProcessPendingInventoryCapture();
        if (!refreshAndSaveQueued)
            return;

        if (!plugin.Services.ClientState.IsLoggedIn
            || !InventoryCapturePolicy.IsSameOwner(queuedSaveContentId, plugin.Services.PlayerState.ContentId)
            || plugin.DatabaseService.IsCharacterTrackingBlocked(queuedSaveContentId))
        {
            refreshAndSaveQueued = false;
            FinishCaptureSkipped(queuedRefreshAndSaveTrigger, queuedRefreshAndSaveDetail,
                RememberUiMessage(UiMessage.Key("S1B4E5599FCA6BAD6")));
            return;
        }
        if (!InventoryReadiness.CanCapture(plugin.Services))
            return;

        var trigger = queuedRefreshAndSaveTrigger;
        var detail = queuedRefreshAndSaveDetail;
        refreshAndSaveQueued = false;
        queuedRefreshAndSaveDetail = string.Empty;
        RefreshAndSave(trigger, detail);
    }

    /// <summary>
    /// Called by AddonWatcher when a tracked game window opens.
    /// For Workshop: collects voyage data immediately (only available while panel is open).
    /// </summary>
    public void OnAddonOpenTrigger(AddonTriggerEvent trigger)
    {
        if (plugin.DatabaseService.IsCharacterTrackingBlocked(plugin.Services.PlayerState.ContentId))
            return;
        CaptureLiveInventory();
        QueueInventoryCapture(storageOpened: trigger.Category is "Armoire" or "Glamour Dresser");
        if (!plugin.Services.PlayerState.IsLoaded || viewingContentId.HasValue)
            return;

        lastAddonTrigger = trigger;
        if (trigger.Category == "Estate")
            HousingCollector.ObserveEstateAddonDetail(trigger.AddonName, trigger.AddonDetail);
        AddTaskLog(RememberUiMessage(UiMessage.Format("S5E5F27DEE7512C5E", UiMessage.Authored(trigger.Category), trigger.AddonName)));

        if (trigger.Category != "Workshop")
            return;

        try
        {
            plugin.Services.Log.Information("[XA] Workshop addon opened — collecting voyage data.");
            ApplyCollectedSection(
                "Voyages",
                VoyageCollector.CollectSection(plugin.Services, plugin.Services.PlayerState.ContentId, cachedFc?.FcId ?? 0),
                value => cachedVoyages = value);
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Workshop open collect error: {ex}");
            QueueCollectorWarning(RememberUiMessage(UiMessage.Key("S47113583760F1AD1")));
        }
    }

    /// <summary>
    /// Called by AddonWatcher when a tracked game window closes (PreFinalize).
    /// Uses the addon pointer directly (GetAddonByName fails at PreFinalize).
    /// Reads addon text nodes at close time when data is fully populated,
    /// then triggers refresh+save.
    /// </summary>
    public void OnAddonSaveTrigger(AddonTriggerEvent trigger)
    {
        if (plugin.DatabaseService.IsCharacterTrackingBlocked(plugin.Services.PlayerState.ContentId))
            return;
        // Capture while the addon/container is still readable, even with autosave disabled.
        CaptureLiveInventory(saddlebagClosing: trigger.Category == "Saddlebag",
            glamourDresserClosing: trigger.AddonName is "MiragePrismBox" or "MiragePrismPrismBox");
        if (trigger.Category == "Journal" && trigger.AddonName == "Journal")
            CaptureLiveJournal(trigger.AddonPtr);
        if (!plugin.Services.ClientState.IsLoggedIn || !plugin.Services.PlayerState.IsLoaded)
            return;

        if (viewingContentId.HasValue)
        {
            if (plugin.Configuration.AddonWatcherEnabled)
                QueueRefreshAndSave(SnapshotTrigger.AddonWatcher, RememberAddonTriggerDetail(trigger));
            return;
        }

        lastAddonTrigger = trigger;
        if (trigger.Category == "Estate")
            HousingCollector.ObserveEstateAddonDetail(trigger.AddonName, trigger.AddonDetail);
        string closeCollectorFailure = string.Empty;

        // Read addon text at close time — data is fully populated by now.
        // Must use the event's addon pointer directly; GetAddonByName returns null at PreFinalize.
        try
        {
            switch (trigger.Category)
            {
                case "FC Members" when trigger.AddonName == "FreeCompany":
                    plugin.Services.Log.Information("[XA] FreeCompany closing — reading FC points via pointer.");
                    FreeCompanyCollector.CollectFromAddon(plugin.Services, trigger.AddonPtr);
                    break;

                case "FC Chest" when trigger.AddonName == "FreeCompanyChest":
                    plugin.Services.Log.Information("[XA] FreeCompanyChest closing — reading FC chest gil via pointer.");
                    FreeCompanyCollector.CollectChestGilFromAddon(plugin.Services, trigger.AddonPtr);
                    break;

                case "Estate" when trigger.AddonName == "HousingSignBoard":
                    plugin.Services.Log.Information("[XA] HousingSignBoard closing — reading housing info via pointer.");
                    HousingCollector.CollectFromAddon(plugin.Services, trigger.AddonPtr);
                    break;
            }
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Addon close collect error ({trigger.Category}/{trigger.AddonName}): {ex}");
            closeCollectorFailure = RememberUiMessage(UiMessage.Format("SBA45470FE0E22ABC", trigger.AddonName));
        }

        if (!plugin.Configuration.AddonWatcherEnabled)
            return;

        if (!string.IsNullOrWhiteSpace(closeCollectorFailure))
            QueueCollectorWarning(closeCollectorFailure);

        AddTaskLog(RememberUiMessage(UiMessage.Format("SB39E4A4790298D90", UiMessage.Authored(trigger.Category), trigger.AddonName)));
        plugin.Services.Log.Information($"[XA] Addon trigger ({trigger.Category}) — queueing refresh and save.");
        QueueRefreshAndSave(SnapshotTrigger.AddonWatcher, RememberAddonTriggerDetail(trigger));
    }

    public SaveSnapshotResult SaveToDatabase(SnapshotTrigger trigger = SnapshotTrigger.Manual, string triggerDetail = "Manual save")
    {
        var playerState = plugin.Services.PlayerState;
        var saveStartedUtc = DateTime.UtcNow;
        var fallbackResult = new SaveSnapshotResult
        {
            Success = false,
            Trigger = trigger,
            TriggerDetail = triggerDetail,
            SavedAtUtc = SnapshotTime.Format(saveStartedUtc),
            SavedAtLocal = SnapshotTime.FormatLocal(saveStartedUtc),
            Summary = RememberUiMessage(UiMessage.Key("S4169F30DF13B9BC3"))
        };

        SaveSnapshotResult FinishSkipped(string summary, string? warning = null)
        {
            fallbackResult.Summary = summary;
            if (!string.IsNullOrWhiteSpace(warning))
                fallbackResult.Warnings.Add(warning);
            fallbackResult.Quality = GetSnapshotQualityLabel(fallbackResult);
            lastSnapshotResult = fallbackResult;
            AddSaveHistoryEntry(fallbackResult);
            return fallbackResult;
        }

        var hasLiveIdentity = plugin.Services.ClientState.IsLoggedIn && playerState.IsLoaded && playerState.ContentId != 0;
        var canUseCachedLogoutIdentity = trigger == SnapshotTrigger.Logout
            && !viewingContentId.HasValue
            && cacheOwnerContentId != 0
            && !string.IsNullOrWhiteSpace(cacheOwnerCharacterName);

        if ((!hasLiveIdentity && !canUseCachedLogoutIdentity) || !DataCollected)
            return FinishSkipped(RememberUiMessage(UiMessage.Key("SDC524BD73DB451F0")));

        if (hasLiveIdentity && !InventoryCapturePolicy.IsSameOwner(cacheOwnerContentId, playerState.ContentId))
            return FinishSkipped(RememberUiMessage(UiMessage.Key("S32470734FF20AB91")));

        if (viewingContentId.HasValue)
            return FinishSkipped(
                RememberUiMessage(UiMessage.Key("S93601368FCC03824")),
                RememberUiMessage(UiMessage.Key("S27BBA7ADED27CBD4")));

        try
        {
            var usedCachedLogoutIdentity = !hasLiveIdentity;
            var contentId = hasLiveIdentity ? playerState.ContentId : cacheOwnerContentId;
            if (plugin.DatabaseService.IsCharacterTrackingBlocked(contentId))
                return FinishSkipped(RememberUiMessage(UiMessage.Key("S997922DD3C5AA112")));
            var name = hasLiveIdentity ? playerState.CharacterName.ToString() : cacheOwnerCharacterName;
            var savedAtUtc = SnapshotTime.Format(saveStartedUtc);
            var snapshotUpdatedAtUtc = SnapshotFreshnessPolicy.ResolveSnapshotUpdatedUtc(
                usedCachedLogoutIdentity,
                lastRefreshTime,
                saveStartedUtc);
            if (snapshotUpdatedAtUtc == DateTime.MinValue)
                return FinishSkipped(RememberUiMessage(UiMessage.Key("SA862C65B8647E545")));
            var snapshotUpdatedUtc = SnapshotTime.Format(snapshotUpdatedAtUtc);
            var refreshedAtUtc = lastRefreshTime > DateTime.MinValue ? SnapshotTime.Format(lastRefreshTime) : string.Empty;
            var localPlayer = plugin.Services.ObjectTable.LocalPlayer;
            var (world, datacenter, region) = ResolveStableWorldAndDatacenter(contentId);
            var isOnHomeworld = localPlayer == null || localPlayer.CurrentWorld.RowId == localPlayer.HomeWorld.RowId;
            var hasReliableLiveCharacterContext = localPlayer != null
                && !plugin.Services.Condition[ConditionFlag.BetweenAreas]
                && !plugin.Services.Condition[ConditionFlag.BetweenAreas51];
            var persistedSnapshot = lastPersistedSnapshotContentId == contentId
                ? lastPersistedSnapshot
                : plugin.Snapshots.Get(contentId);
            SeedLiveJournal(contentId, persistedSnapshot?.Currencies);
            JournalCollector.ApplyToCurrencies(contentId, cachedCurrencies);
            if (string.IsNullOrEmpty(cachedPersonalEstate) && !hasReliableLiveCharacterContext && persistedSnapshot != null)
                cachedPersonalEstate = persistedSnapshot.Row.PersonalEstate;
            if (string.IsNullOrEmpty(cachedSharedEstates) && persistedSnapshot != null)
                cachedSharedEstates = persistedSnapshot.Row.SharedEstates;
            if (string.IsNullOrEmpty(cachedApartment) && !hasReliableLiveCharacterContext && persistedSnapshot != null)
                cachedApartment = persistedSnapshot.Row.Apartment;
            if (persistedSnapshot != null)
                cachedPersonalEstate = XaCharacterSnapshotRepository.PreferSizedPersonalEstateValue(cachedPersonalEstate, persistedSnapshot.Row.PersonalEstate);
            if (cachedFc == null && persistedSnapshot?.FreeCompany != null && (!isOnHomeworld || !hasReliableLiveCharacterContext))
                cachedFc = persistedSnapshot.FreeCompany;
            if (cachedFc != null && cachedFcMembers.Count == 0 && persistedSnapshot != null && persistedSnapshot.FcMembers.Count > 0
                && FreeCompanyIdentityPolicy.CanReuse(cachedFc.FcId, persistedSnapshot.FreeCompany?.FcId ?? 0))
                cachedFcMembers = persistedSnapshot.FcMembers;
            ApplyFcMemberRankNames(persistedSnapshot);
            if (isOnHomeworld && cachedFc == null && hasReliableLiveCharacterContext)
                ClearPersistedFreeCompanyState();
            ApplyFreeCompanyGilOwnership(contentId, name);
            var validation = BuildValidationSummary(isOnHomeworld);
            if (usedCachedLogoutIdentity)
            {
                validation.Warnings.Add(
                    RememberUiMessage(UiMessage.Key("S6FEE88179FD7274A")));
            }
            AppendWarnings(validation.Warnings, ConsumePendingCollectorWarnings());
            var validationJson = JsonSerializer.Serialize(validation);
            var freshnessJson = JsonSerializer.Serialize(new
            {
                savedAtUtc,
                snapshotUpdatedUtc,
                lastRefreshUtc = lastRefreshTime > DateTime.MinValue ? SnapshotTime.Format(lastRefreshTime) : string.Empty,
                usedCachedLogoutIdentity,
                trigger = trigger.ToString(),
                isOnHomeworld,
                dataCollected = DataCollected,
                viewingStoredCharacter = viewingContentId.HasValue
            });
            if (InventoryReadiness.CanCapture(plugin.Services))
            {
                MergeActiveRetainerListings();
                MergeActiveRetainerInventory();
            }
            ApplyPersistedRetainerState(persistedSnapshot);
            NormalizeCachedRetainerState(contentId);
            var retainerGil = GetRetainerGilValue();
            var gil = GetGil();
            var sections = XaCharacterSnapshotRepository.BuildSections(
                contentId,
                name,
                world,
                datacenter,
                region,
                cachedPersonalEstate,
                cachedSharedEstates,
                cachedApartment,
                gil,
                retainerGil,
                cachedCurrencies,
                cachedJobs,
                cachedInventory,
                cachedItems,
                cachedRetainers,
                cachedListings,
                cachedRetainerItems,
                cachedFc,
                cachedFcMembers,
                cachedSquadron,
                cachedVoyages,
                cachedCollections,
                cachedQuests,
                cachedMsqMilestones,
                validationJson,
                cachedAetherytes);
            XaCharacterSnapshotRepository.PreserveUncollectedAetherytes(
                sections, persistedSnapshot, contentId, hasLiveAetheryteCapture);
            var normalizedRetainers = XaCharacterSnapshotRepository.NormalizeRetainerPayload(cachedRetainers, cachedListings, cachedRetainerItems, contentId);

            var candidateQuality = validation.Warnings.Count > 0 ? SnapshotQuality.Partial : SnapshotQuality.Fresh;
            if (persistedSnapshot != null)
            {
                var existingQuality = SnapshotQualityResolver.ClassifyPersisted(
                    persistedSnapshot.Row.UpdatedUtc,
                    persistedSnapshot.ParseErrors.Count > 0,
                    saveStartedUtc,
                    SnapshotStaleThresholdMinutes);
                if (!SnapshotReplacementPolicy.CanReplace(
                        persistedSnapshot.Row.ContentId,
                        persistedSnapshot.Row.UpdatedUtc,
                        existingQuality,
                        contentId,
                        snapshotUpdatedUtc,
                        candidateQuality,
                        candidateRetainsExistingSections: true))
                {
                    fallbackResult.RetainedExistingSnapshot = true;
                    fallbackResult.Warnings.AddRange(validation.Warnings);
                    return FinishSkipped(
                        RememberUiMessage(UiMessage.Key("S091F53012D432DF3")),
                        RememberUiMessage(UiMessage.Key("S197C6DC814E75B70")));
                }
            }

            plugin.DatabaseService.BeginTransaction();
            try
            {
                plugin.DatabaseService.UpsertXaCharacterSnapshot(
                    contentId,
                    name,
                    world,
                    datacenter,
                    region,
                    cachedFc?.FcId ?? 0,
                    cachedFc?.Name ?? string.Empty,
                    cachedFc?.Tag ?? string.Empty,
                    cachedFc?.FcPoints ?? 0,
                    cachedFc?.Estate ?? string.Empty,
                    cachedPersonalEstate,
                    cachedSharedEstates,
                    cachedApartment,
                    gil,
                    retainerGil,
                    normalizedRetainers.Retainers.Count,
                    XaCharacterSnapshotRepository.GetHighestJobLevel(cachedJobs),
                    XaCharacterSnapshotRepository.BuildRetainerOwnerReferencesJson(normalizedRetainers.Retainers, contentId),
                    freshnessJson,
                    sections,
                    Schema.CurrentSnapshotVersion,
                    savedAtUtc,
                    trigger.ToString(),
                    triggerDetail,
                    false,
                    snapshotUpdatedUtc);
                plugin.DatabaseService.CommitTransaction();
            }
            catch
            {
                plugin.DatabaseService.RollbackTransaction();
                throw;
            }

            UpsertKnownCharacterCache(contentId, name, world, datacenter, region, snapshotUpdatedUtc);
            lastPersistedSnapshotContentId = 0;
            lastPersistedSnapshot = null;
            if (!plugin.Snapshots.Upsert(contentId))
                plugin.Services.Log.Warning("[XA] The persisted snapshot cache retained a newer or higher-quality value after save.");
            RefreshItemTooltipCacheForCurrentSnapshot(contentId, name, world, snapshotUpdatedUtc);
            RefreshItemSearchResults();

            var result = new SaveSnapshotResult
            {
                Success = true,
                ContentId = contentId,
                CharacterName = name,
                HomeWorld = world,
                Trigger = trigger,
                TriggerDetail = triggerDetail,
                SavedAtUtc = savedAtUtc,
                SavedAtLocal = SnapshotTime.FormatLocal(saveStartedUtc),
                RefreshedAtUtc = refreshedAtUtc,
                RefreshedAtLocal = lastRefreshTime > DateTime.MinValue ? SnapshotTime.FormatLocal(lastRefreshTime) : string.Empty,
                Gil = gil,
                RetainerGil = retainerGil,
                RetainerCount = cachedRetainers.Count,
                SavedFreeCompany = cachedFc != null,
                SavedVoyages = cachedVoyages != null,
                Summary = RememberUiMessage(UiMessage.Format("S6E7E3FC8E8CA98FE", name, world)),
                Warnings = validation.Warnings,
                Quality = string.Empty
            };
            result.Quality = GetSnapshotQualityLabel(result);
            lastSnapshotResult = result;

            plugin.Services.Log.Information($"[XA] Saved snapshot for {name} @ {world} to database.");
            AddTaskLog(RememberUiMessage(UiMessage.Format("SD330614BD85EA7A2", name, world, UiMessage.Authored(trigger.ToString()), UiMessage.Authored(result.Quality))));
            AddSaveHistoryEntry(result);

            // Echo notification in chat if enabled
            if (plugin.Configuration.EchoOnSave)
            {
                try
                {
                    plugin.Services.ChatGui.Print(new XivChatEntry
                    {
                        Type = XivChatType.Echo,
                        Message = new SeString(new TextPayload(UiLocale.Get("SDE303D9350FD81D1"))),
                    });
                }
                catch { /* silently ignore if chat fails */ }
            }

            return result;
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Error saving to database: {ex}");
            var failedAtUtc = DateTime.UtcNow;
            var result = new SaveSnapshotResult
            {
                Success = false,
                Trigger = trigger,
                TriggerDetail = triggerDetail,
                SavedAtUtc = SnapshotTime.Format(failedAtUtc),
                SavedAtLocal = SnapshotTime.FormatLocal(failedAtUtc),
                Summary = RememberUiMessage(UiMessage.Format("S8D12B702F0536B92", UiMessage.FromException(ex))),
                Warnings = new List<string> { RememberUiMessage(UiMessage.FromException(ex)) },
                Quality = string.Empty
            };
            result.Quality = GetSnapshotQualityLabel(result);
            lastSnapshotResult = result;
            AddTaskLog(RememberUiMessage(UiMessage.Format("SD55645A6E1EA8A64", UiMessage.FromException(ex))));
            AddSaveHistoryEntry(result);
            return result;
        }
    }

    private void UpsertKnownCharacterCache(
        ulong contentId,
        string name,
        string world,
        string datacenter,
        string region,
        string savedAtUtc)
    {
        if (!plugin.IsCharacterVisible(contentId))
        {
            knownCharacters.RemoveAll(character => character.ContentId == contentId);
            return;
        }

        var row = knownCharacters.Find(c => c.ContentId == contentId);
        if (row == null)
        {
            row = new CharacterRow
            {
                ContentId = contentId,
                CreatedUtc = savedAtUtc,
            };
            knownCharacters.Add(row);
        }

        row.Name = name;
        row.World = world;
        row.Datacenter = datacenter;
        row.Region = region;
        row.LastSeenUtc = savedAtUtc;
        row.PersonalEstate = cachedPersonalEstate;
        row.SharedEstates = cachedSharedEstates;
        row.Apartment = cachedApartment;

        knownCharacters = knownCharacters
            .OrderBy(c => c.Name, LocalizedText.Comparer)
            .ThenBy(c => c.World, LocalizedText.Comparer)
            .ToList();
        charListQueried = true;
        xaCharacterSnapshotCount = Math.Max(xaCharacterSnapshotCount, knownCharacters.Count);
    }

    private void ApplyCollectedSection<T>(string name, SectionResult<T> result, Action<T> apply)
    {
        lastCollectorSectionStates[name] = result.State;
        var decision = SectionCommitPolicy.Commit(name, result.Value, result);
        if (result.CanReplacePersisted)
            apply(decision.Value);

        foreach (var warning in decision.Warnings)
        {
            var message = result.CanReplacePersisted
                ? UiMessage.Format("SAEB5A6A9785A3CC1", UiMessage.Authored(name), CaptureUiMessage(result.Detail))
                : UiMessage.Format("SDEB3B90A8780B039", UiMessage.Authored(name), UiMessage.Authored(result.State.ToString().ToLowerInvariant()),
                    string.IsNullOrWhiteSpace(result.Detail) ? UiMessage.Raw(string.Empty)
                        : UiMessage.Concat(UiMessage.Raw(" ("), CaptureUiMessage(result.Detail), UiMessage.Raw(")")));
            if (string.Equals(warning, message.Original, StringComparison.Ordinal))
                DisplayMessages.AddOrUpdate(warning, message);
            QueueCollectorWarning(warning);
        }
    }

    public SaveSnapshotResult SaveForLogout(string triggerDetail = "Client logout")
    {
        CaptureLiveInventory();
        ClearPendingCaptureAndSave();
        if (!viewingContentId.HasValue)
            return SaveToDatabase(SnapshotTrigger.Logout, triggerDetail);

        var retainedLive = retainedLiveCharacterCache;
        var currentContentId = plugin.Services.ClientState.IsLoggedIn && plugin.Services.PlayerState.IsLoaded
            ? plugin.Services.PlayerState.ContentId
            : 0UL;
        if (retainedLive == null
            || !PluginLifecycleSchedule.CanUseRetainedLiveCacheForLogout(
                viewingStoredCharacter: true,
                retainedDataCollected: retainedLive.DataCollected,
                retainedContentId: retainedLive.OwnerContentId,
                currentContentId: currentContentId))
        {
            return SaveToDatabase(SnapshotTrigger.Logout, triggerDetail);
        }

        var viewedState = CaptureCharacterCacheState();
        var viewedContentId = viewingContentId;
        var viewedCharacterName = viewingCharName;
        var viewedCharacterIndex = selectedCharacterIndex;

        try
        {
            RestoreCharacterCacheState(retainedLive);
            viewingContentId = null;
            viewingCharName = string.Empty;
            selectedCharacterIndex = -1;

            var result = SaveToDatabase(SnapshotTrigger.Logout, triggerDetail);
            if (result.Success)
                retainedLiveCharacterCache = CaptureCharacterCacheState();
            return result;
        }
        finally
        {
            RestoreCharacterCacheState(viewedState);
            viewingContentId = viewedContentId;
            viewingCharName = viewedCharacterName;
            selectedCharacterIndex = viewedCharacterIndex;
        }
    }

    private bool SectionWasCollected(string name, bool fallback)
    {
        return lastCollectorSectionStates.TryGetValue(name, out var state)
            ? state is SectionState.Available or SectionState.AuthoritativeEmpty
            : fallback;
    }

    private CollectorValidationSummary BuildValidationSummary(bool isOnHomeworld)
    {
        return new CollectorValidationSummary
        {
            InventoryCollected = SectionWasCollected("Inventory summaries", cachedInventory.Count > 0)
                && SectionWasCollected("Items", cachedItems.Count > 0),
            RetainersCollected = SectionWasCollected("Retainers", cachedRetainers.Count > 0),
            FreeCompanyCollected = SectionWasCollected("Free company", cachedFc != null && isOnHomeworld),
            VoyagesCollected = SectionWasCollected("Voyages", cachedVoyages != null),
            CollectionsCollected = SectionWasCollected("Collections", cachedCollections.Count > 0),
            QuestsCollected = SectionWasCollected("Active quests", cachedQuests.Count > 0)
                && SectionWasCollected("MSQ milestones", cachedMsqMilestones.Count > 0),
            AetherytesCollected = SectionWasCollected("Aetherytes", false),
        };
    }

    private string BuildCharacterSnapshotJson(
        string characterName,
        string world,
        string datacenter,
        string savedAtUtc,
        bool importedFromLegacy,
        SnapshotTrigger trigger,
        string triggerDetail,
        CollectorValidationSummary validation)
    {
        var snapshot = new
        {
            snapshotVersion = Schema.CurrentSnapshotVersion,
            exportedUtc = savedAtUtc,
            importedFromLegacy,
            trigger = trigger.ToString(),
            triggerDetail,
            character = new
            {
                contentId = viewingContentId ?? (plugin.Services.PlayerState.IsLoaded ? plugin.Services.PlayerState.ContentId : 0UL),
                name = characterName,
                world,
                datacenter,
                personalEstate = cachedPersonalEstate,
                sharedEstates = cachedSharedEstates,
                apartment = cachedApartment,
                gil = GetGil(),
                retainerGil = GetRetainerGilValue(),
            },
            freeCompany = cachedFc,
            fcMembers = cachedFcMembers,
            currencies = cachedCurrencies,
            jobs = cachedJobs,
            inventory = cachedInventory,
            items = cachedItems,
            retainers = cachedRetainers,
            listings = cachedListings,
            retainerItems = cachedRetainerItems,
            squadron = cachedSquadron,
            voyages = cachedVoyages,
            collections = cachedCollections,
            activeQuests = cachedQuests,
            msqMilestones = cachedMsqMilestones,
            aetherytes = cachedAetherytes,
            validation,
        };

        return JsonSerializer.Serialize(snapshot);
    }

    private void AddTaskLog(string message)
    {
        if (!taskLogEnabled)
            return;

        taskLogEntries.Insert(0, RememberUiMessage(UiMessage.Concat(UiMessage.Raw($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} "), CaptureUiMessage(message))));
        if (taskLogEntries.Count > MaxTaskLogEntries)
            taskLogEntries.RemoveRange(MaxTaskLogEntries, taskLogEntries.Count - MaxTaskLogEntries);
    }

    private void SetMigrationStatus(string message)
    {
        migrationStatusMessage = message;
        migrationStatusExpiry = DateTime.UtcNow.AddSeconds(10);
    }

    private void RefreshMigrationState()
    {
        legacyCharacterCount = plugin.DatabaseService.GetLegacyCharacterCount();
        xaCharacterSnapshotCount = plugin.DatabaseService.GetXaCharacterCount();
        legacyMigrationPending = plugin.DatabaseService.HasLegacyDataPendingMigration();
    }

    private void ImportLegacyTablesToXaCharacters()
    {
        try
        {
            var characters = plugin.CharacterRepo.GetAllLegacy();
            if (characters.Count == 0)
            {
                SetMigrationStatus(RememberUiMessage(UiMessage.Key("S7A33CB497CA4B0CD")));
                return;
            }

            var backupPath = plugin.DatabaseService.BackupDatabaseFile("pre-legacy-import");
            if (backupPath == null)
            {
                SetMigrationStatus(RememberUiMessage(UiMessage.Key("S3BD72F47EFD04A92")));
                AddTaskLog(RememberUiMessage(UiMessage.Key("S1CFD321B2044FF88")));
                return;
            }

            var existingSnapshots = plugin.Snapshots.All();
            var importedCount = 0;
            var retainedCount = 0;
            plugin.DatabaseService.BeginTransaction();
            try
            {
                foreach (var character in characters)
                {
                    if (plugin.DatabaseService.IsCharacterTrackingBlocked(character.ContentId))
                        continue;
                    var exportedUtc = SnapshotTime.NormalizeOrFallback(character.LastSeenUtc, DateTime.UtcNow);
                    if (existingSnapshots.TryGetValue(character.ContentId, out var existingSnapshot))
                    {
                        var existingQuality = SnapshotQualityResolver.ClassifyPersisted(
                            existingSnapshot.Row.UpdatedUtc,
                            existingSnapshot.ParseErrors.Count > 0,
                            DateTime.UtcNow,
                            SnapshotStaleThresholdMinutes);
                        if (!SnapshotReplacementPolicy.CanReplace(
                                existingSnapshot.Row.ContentId,
                                existingSnapshot.Row.UpdatedUtc,
                                existingQuality,
                                character.ContentId,
                                exportedUtc,
                                SnapshotQuality.LegacyBasic))
                        {
                            retainedCount++;
                            continue;
                        }
                    }

                    var currencies = plugin.CurrencyRepo.GetLatest(character.ContentId);
                    var jobs = plugin.JobRepo.GetLatest(character.ContentId);
                    var inventory = plugin.InventoryRepo.GetLatest(character.ContentId);
                    var items = plugin.ContainerItemRepo.GetAll(character.ContentId);
                    var retainers = plugin.RetainerRepo.GetRetainers(character.ContentId);
                    var listings = plugin.RetainerRepo.GetAllListings(character.ContentId);
                    var retainerItems = plugin.RetainerRepo.GetAllRetainerItems(character.ContentId);
                    var fc = plugin.FcRepo.GetForCharacter(character.ContentId);
                    var fcMembers = fc != null ? plugin.FcMemberRepo.GetMembers(fc.FcId) : new List<FcMemberEntry>();
                    var squadron = plugin.SquadronRepo.GetForCharacter(character.ContentId);
                    var voyages = fc != null ? plugin.VoyageRepo.GetForFc(fc.FcId) : null;
                    var collections = plugin.CollectionRepo.GetLatest(character.ContentId);
                    var quests = plugin.CollectionRepo.GetQuests(character.ContentId);
                    var msq = plugin.CollectionRepo.GetMsqMilestones(character.ContentId);
                    var gil = currencies.Find(c => CurrencyIdentity.IsGil(c.ItemId, c.Key, c.Name))?.Amount ?? 0;
                    var retainerGil = retainers.Sum(r => (long)r.Gil);
                    var safeGil = (int)Math.Min(int.MaxValue, gil);
                    var validation = new CollectorValidationSummary
                    {
                        InventoryCollected = inventory.Count > 0 || items.Count > 0,
                        RetainersCollected = retainers.Count > 0,
                        FreeCompanyCollected = fc != null,
                        VoyagesCollected = voyages != null,
                        CollectionsCollected = collections.Count > 0,
                        QuestsCollected = quests.Count > 0 || msq.Count > 0,
                    };
                    if (fc == null)
                        validation.Warnings.Add(RememberUiMessage(UiMessage.Key("S49B82D6448C20053")));

                    var validationJson = JsonSerializer.Serialize(validation);
                    var resolvedDatacenter = XaCharacterSnapshotRepository.ResolveDatacenter(character.World, character.Datacenter);
                    var resolvedRegion = XaCharacterSnapshotRepository.ResolveRegion(character.World, character.Region);
                    var sections = XaCharacterSnapshotRepository.BuildSections(
                        character.ContentId,
                        character.Name,
                        character.World,
                        resolvedDatacenter,
                        resolvedRegion,
                        character.PersonalEstate,
                        character.SharedEstates,
                        character.Apartment,
                        safeGil,
                        retainerGil,
                        currencies,
                        jobs,
                        inventory,
                        items,
                        retainers,
                        listings,
                        retainerItems,
                        fc,
                        fcMembers,
                        squadron,
                        voyages,
                        collections,
                        quests,
                        msq,
                        validationJson);
                    var normalizedRetainers = XaCharacterSnapshotRepository.NormalizeRetainerPayload(retainers, listings, retainerItems, character.ContentId);

                    plugin.DatabaseService.UpsertXaCharacterSnapshot(
                        character.ContentId,
                        character.Name,
                        character.World,
                        resolvedDatacenter,
                        resolvedRegion,
                        fc?.FcId ?? 0,
                        fc?.Name ?? string.Empty,
                        fc?.Tag ?? string.Empty,
                        fc?.FcPoints ?? 0,
                        fc?.Estate ?? string.Empty,
                        character.PersonalEstate,
                        character.SharedEstates,
                        character.Apartment,
                        safeGil,
                        retainerGil,
                        normalizedRetainers.Retainers.Count,
                        XaCharacterSnapshotRepository.GetHighestJobLevel(jobs),
                        XaCharacterSnapshotRepository.BuildRetainerOwnerReferencesJson(normalizedRetainers.Retainers, character.ContentId),
                        JsonSerializer.Serialize(new
                        {
                            exportedUtc,
                            importedFromLegacy = true,
                            source = "legacy_import"
                        }),
                        sections,
                        Schema.CurrentSnapshotVersion,
                        exportedUtc,
                        SnapshotTrigger.LegacyImport.ToString(),
                        "Legacy table import",
                        true,
                        exportedUtc);
                    importedCount++;
                }

                if (!plugin.DatabaseService.TryDropLegacyTablesAfterImport(backupPath, out var refusalReason))
                    throw new InvalidOperationException(refusalReason);

                plugin.DatabaseService.CommitTransaction();
            }
            catch
            {
                plugin.DatabaseService.RollbackTransaction();
                throw;
            }
            knownCharacters = GetVisibleCharacters();
            InvalidateDashboardSnapshotCache();
            RefreshItemTooltipCache();
            charListQueried = true;
            RefreshMigrationState();
            SetMigrationStatus(RememberUiMessage(UiMessage.Format("SBBE5A18AE4D74103", importedCount, retainedCount)));
            AddTaskLog(RememberUiMessage(UiMessage.Format("S84B52E6E0DC000ED", importedCount, retainedCount)));
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Legacy import failed: {ex}");
            SetMigrationStatus(RememberUiMessage(UiMessage.Format("SC7B8066B8698C156", UiMessage.FromException(ex))));
            AddTaskLog(RememberUiMessage(UiMessage.Format("SA1868771C2BB703D", UiMessage.FromException(ex))));
        }
    }

    private void ClearAllTablesAndStartFresh()
    {
        try
        {
            plugin.DatabaseService.ClearAllCharacterData();
            liveStorageObservations.Clear();
            BeginCharacterSession();
            JournalCollector.ClearPersistedValues();
            cachedAetherytes = new AetheryteSnapshot();
            hasLiveAetheryteCapture = false;
            knownCharacters.Clear();
            InvalidateDashboardSnapshotCache();
            RefreshItemTooltipCache();
            charListQueried = false;
            itemSearchResults.Clear();
            cachedCurrencies.Clear();
            cachedJobs.Clear();
            cachedInventory.Clear();
            cachedItems.Clear();
            cachedRetainers.Clear();
            cachedListings.Clear();
            cachedRetainerItems.Clear();
            cachedFc = null;
            cachedFcMembers.Clear();
            cachedSquadron = null;
            cachedVoyages = null;
            cachedCollections.Clear();
            cachedQuests.Clear();
            cachedMsqMilestones.Clear();
            cachedPersonalEstate = string.Empty;
            cachedSharedEstates = string.Empty;
            cachedApartment = string.Empty;
            DataCollected = false;
            cacheOwnerContentId = 0;
            cacheOwnerCharacterName = string.Empty;
            retainedLiveCharacterCache = null;
            viewingContentId = null;
            selectedCharacterIndex = -1;
            viewingCharName = string.Empty;
            lastSnapshotResult = null;
            saveHistoryEntries.Clear();
            pendingCollectorWarnings.Clear();
            lastAddonTrigger = null;
            HousingCollector.ResetPersonalHousingState();
            RefreshMigrationState();
            SetMigrationStatus(RememberUiMessage(UiMessage.Key("SE685A07AD757F3C4")));
            AddTaskLog(RememberUiMessage(UiMessage.Key("S26667B9A51BE83FC")));
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Clear-all failed: {ex}");
            SetMigrationStatus(RememberUiMessage(UiMessage.Format("SB80380DD3DDB3EC1", UiMessage.FromException(ex))));
            AddTaskLog(RememberUiMessage(UiMessage.Format("SAE5F833FA701EC8D", UiMessage.FromException(ex))));
        }
    }

    private void DrawLegacyMigrationWarning()
    {
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(1.0f, 0.8f, 0.3f, 1.0f), UiLocale.Get("S7E2026FB03F67459"));
        ImGui.TextWrapped(UiLocale.Get("S418A747504BD0569"));
        ImGui.TextDisabled(UiLocale.FormatKey("S30F815D2D6D15DB9", legacyCharacterCount, xaCharacterSnapshotCount));
        DrawHoldToConfirmButton(UiLocale.Native("SF01F1FD8B6E14373"), ref importLegacyHoldStartedAtUtc, ref importLegacyHoldTriggered, ImportLegacyTablesToXaCharacters);
        ImGui.SameLine();
        DrawHoldToConfirmButton(UiLocale.Native("S58DB5696A387A60F"), ref clearAllHoldStartedAtUtc, ref clearAllHoldTriggered, ClearAllTablesAndStartFresh);

        if (!string.IsNullOrEmpty(migrationStatusMessage) && DateTime.UtcNow < migrationStatusExpiry)
        {
            ImGui.TextColored(new Vector4(0.4f, 1.0f, 0.4f, 1.0f), DisplayUiMessage(migrationStatusMessage));
        }

        ImGui.Spacing();
    }

    private void DrawHoldToConfirmButton(string label, ref DateTime? holdStartedAtUtc, ref bool holdTriggered, System.Action onConfirmed)
    {
        var now = DateTime.UtcNow;
        UiNative.Button(label);
        var active = ImGui.IsItemActive();
        var progress = 0.0;

        if (active)
        {
            holdStartedAtUtc ??= now;
            progress = Math.Min(1.0, (now - holdStartedAtUtc.Value).TotalSeconds / HoldToConfirmSeconds);
            if (progress >= 1.0 && !holdTriggered)
            {
                holdTriggered = true;
                holdStartedAtUtc = null;
                onConfirmed();
            }
        }
        else
        {
            holdStartedAtUtc = null;
            holdTriggered = false;
        }

        if (progress > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(UiLocale.FormatKey("S7F36639E6C55C0E4", progress * 100));
        }
    }

    private static bool IsDeleteModifierHeld()
    {
        var io = ImGui.GetIO();
        return io.KeyCtrl && io.KeyShift;
    }

    private static void PushDeleteButtonColors(bool enabled)
    {
        var buttonColor = enabled
            ? new Vector4(0.78f, 0.18f, 0.18f, 1.0f)
            : new Vector4(0.35f, 0.12f, 0.12f, 0.55f);
        var hoveredColor = enabled
            ? new Vector4(0.90f, 0.26f, 0.26f, 1.0f)
            : new Vector4(0.42f, 0.16f, 0.16f, 0.60f);
        var activeColor = enabled
            ? new Vector4(0.65f, 0.14f, 0.14f, 1.0f)
            : new Vector4(0.30f, 0.10f, 0.10f, 0.55f);

        ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(buttonColor));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetColorU32(hoveredColor));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ImGui.GetColorU32(activeColor));
    }

    private static void PopDeleteButtonColors()
    {
        ImGui.PopStyleColor(3);
    }

    private bool TryGetCurrentDeleteTarget(out ulong contentId, out string characterLabel)
    {
        if (viewingContentId.HasValue)
        {
            contentId = viewingContentId.Value;
            characterLabel = string.IsNullOrWhiteSpace(viewingCharName) ? contentId.ToString() : viewingCharName;
            return !plugin.DatabaseService.IsCharacterTrackingBlocked(contentId);
        }

        if (plugin.Services.PlayerState.IsLoaded)
        {
            contentId = plugin.Services.PlayerState.ContentId;
            var characterName = plugin.Services.PlayerState.CharacterName.ToString();
            var worldName = string.Empty;
            try { worldName = plugin.Services.PlayerState.HomeWorld.Value.Name.ToString(); } catch { }
            characterLabel = string.IsNullOrWhiteSpace(worldName) ? characterName : $"{characterName} @ {worldName}";
            if (string.IsNullOrWhiteSpace(characterLabel))
                characterLabel = contentId.ToString();
            return contentId != 0 && !plugin.DatabaseService.IsCharacterTrackingBlocked(contentId);
        }

        contentId = 0;
        characterLabel = string.Empty;
        return false;
    }

    private bool DeleteCharacterSnapshot(ulong contentId, string characterLabel, out string errorMessage)
        => DeleteCharacterSnapshots(new[] { contentId }, out errorMessage);

    private void SetSettingsStatus(string message)
    {
        settingsHousingStatus = message;
        settingsHousingStatusExpiry = DateTime.UtcNow.AddSeconds(8);
    }

    private void LoadCharacterFromDb(ulong contentId)
    {
        if (plugin.DatabaseService.IsCharacterTrackingBlocked(contentId))
            return;
        try
        {
            var snapshot = plugin.Snapshots.Get(contentId);
            if (snapshot == null)
                return;

            RememberLiveCharacterCache();
            ResetCharacterScopedCache();
            ApplySnapshotToCache(snapshot);
            DataCollected = true;
            viewingContentId = contentId;

            var charRow = knownCharacters.Find(c => c.ContentId == contentId);
            viewingCharName = charRow != null ? $"{charRow.Name} @ {charRow.World}" : contentId.ToString();

            plugin.Services.Log.Information($"[XA] Loaded DB data for {viewingCharName} (cid={contentId}, retainers={cachedRetainers.Count}, currencies={cachedCurrencies.Count}, jobs={cachedJobs.Count})");
        }
        catch (Exception ex)
        {
            plugin.Services.Log.Error($"[XA] Error loading character from DB: {ex}");
        }
    }

    /// <summary>
    /// Called from Plugin.OnFrameworkUpdate when player first loads.
    /// Runs expensive DB seed + data refresh outside of Draw() to avoid HITCH warnings.
    /// </summary>
    public bool DoInitialSeed()
    {
        retainedLiveCharacterCache = null;
        ResetCharacterScopedCache();
        viewingContentId = null;
        selectedCharacterIndex = -1;
        viewingCharName = string.Empty;
        charSelectorSearch = string.Empty;
        SeedFromDatabase();
        knownCharacters = GetVisibleCharacters();
        if (plugin.DatabaseService.IsCharacterTrackingBlocked(plugin.Services.PlayerState.ContentId))
            return true; // A deliberately blocked owner needs no initial capture retries.
        var result = RefreshAndSave(SnapshotTrigger.Login, "Initial load");
        return PluginLifecycleSchedule.IsInitialSeedComplete(
            result.Success,
            result.RetainedExistingSnapshot);
    }

    public override void Draw()
    {
        var isLoggedIn = plugin.Services.PlayerState.IsLoaded;
        var trackingBlocked = isLoggedIn && plugin.DatabaseService.IsCharacterTrackingBlocked(plugin.Services.PlayerState.ContentId);
        var showLegacyWarning = legacyMigrationPending;

        // Load character list from DB once (for selector, works logged in or out)
        if (knownCharacters.Count == 0 && !charListQueried)
        {
            charListQueried = true;
            knownCharacters = GetVisibleCharacters();
            InvalidateDashboardSnapshotCache();
        }

        // Refresh button (only when logged in)
        if (isLoggedIn)
        {
            ImGui.BeginDisabled(trackingBlocked);
            if (UiNative.Button(UiLocale.Native("S445D87360CB85067")))
                QueueRefreshAndSave();
            ImGui.EndDisabled();
            if (trackingBlocked)
                ImGui.TextDisabled(UiLocale.Get("S852ED02F998DD412"));
            if (knownCharacters.Count > 0 && !showLegacyWarning)
                ImGui.SameLine();
        }

        if (showLegacyWarning)
            DrawLegacyMigrationWarning();

        // Character selector combo (always shown if we have characters in DB)
        if (knownCharacters.Count > 0)
        {
            if (!isLoggedIn) ImGui.TextDisabled(UiLocale.Get("SAA3F5DEBF5EB6E68"));
            if (!isLoggedIn) ImGui.SameLine();
            var charSelectorWidth = MathF.Max(Scale(125f), MathF.Min(Scale(210f), ImGui.GetContentRegionAvail().X));
            ImGui.SetNextItemWidth(charSelectorWidth);
            ImGui.SetNextWindowSizeConstraints(new Vector2(charSelectorWidth, 0), new Vector2(charSelectorWidth, Scale(420f)));
            var previewLabel = viewingContentId.HasValue ? viewingCharName
                : isLoggedIn ? UiLocale.Get("S38C294AF3A56473B") : UiLocale.Get("SDCD82030EF28EC51");
            if (ImGui.BeginCombo("##CharSelector", previewLabel, ImGuiComboFlags.HeightLarge))
            {
                // Search filter
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##CharSearch", UiLocale.Get("SF62AB4CE4380C1B9"), ref charSelectorSearch, 128);
                ImGui.Spacing();

                // Live data option (only when logged in)
                if (isLoggedIn)
                {
                    if (UiNative.Selectable(UiLocale.Native("S38C294AF3A56473B"), !viewingContentId.HasValue))
                    {
                        viewingContentId = null;
                        selectedCharacterIndex = -1;
                        viewingCharName = string.Empty;
                        charSelectorSearch = string.Empty;
                        RefreshData();
                    }
                }

                // DB characters (filtered by search)
                for (int i = 0; i < knownCharacters.Count; i++)
                {
                    var c = knownCharacters[i];
                    var label = $"{c.Name} @ {c.World}";

                    if (!string.IsNullOrEmpty(charSelectorSearch)
                        && !LocalizedText.Contains(label, charSelectorSearch))
                        continue;

                    var isSelected = viewingContentId.HasValue && viewingContentId.Value == c.ContentId;
                    if (ImGui.Selectable(label, isSelected))
                    {
                        selectedCharacterIndex = i;
                        charSelectorSearch = string.Empty;
                        LoadCharacterFromDb(c.ContentId);
                    }
                }

                ImGui.EndCombo();
            }

            // [X] clear button — reset to live/unselected
            if (viewingContentId.HasValue)
            {
                ImGui.SameLine();
                if (UiNative.SmallButton(UiLocale.Native("SD962A15D61493343")))
                {
                    viewingContentId = null;
                    selectedCharacterIndex = -1;
                    viewingCharName = string.Empty;
                    if (isLoggedIn)
                        RefreshData();
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(UiLocale.Get("SCEA4D2E010B8FD52"));
            }
        }

        DrawLatestSnapshotStatusPanel();

        // Reserve space for the sticky footer status bar
        var footerHeight = ImGui.GetFrameHeightWithSpacing() + Scale(4f);
        var contentHeight = ImGui.GetContentRegionAvail().Y - footerHeight;

        // Tab bar in scrollable child region
        using (var child = ImRaii.Child("TabContent", new Vector2(0, contentHeight)))
        {
            if (child.Success)
            {
                using (var tabBar = ImRaii.TabBar("XATabBar"))
                {
                    if (tabBar.Success)
                    {
                        DrawOverviewTab();
                        DrawSearchTab();
                        DrawInventoryTab();
                        DrawRetainersTab();
                        DrawCurrenciesTab();
                        DrawJobsTab();
                        DrawFcHousingTab();
                        DrawProgressTab();
                        DrawDashboardTab();
                        DrawSettingsTab();
                        DrawIpcTab();
                    }
                }
            }
        }

        // Sticky status bar — always visible at bottom
        ImGui.Separator();
        DrawStatusBar();
    }

    private void DrawStatusBar()
    {
        ImGui.TextDisabled(UiLocale.FormatKey("S826EE60777A292CF", PluginVersion));
        ImGui.SameLine();
        ImGui.TextDisabled("|");
        ImGui.SameLine();
        ImGui.TextDisabled(UiLocale.Get("SF24884EE8565D312"));

        // Show last-updated timestamp
        if (lastRefreshTime > DateTime.MinValue)
        {
            var elapsed = DateTime.UtcNow - lastRefreshTime;
            string agoText;
            if (elapsed.TotalSeconds < 60)
                agoText = UiLocale.Get("S7DDB44D8A533A753");
            else if (elapsed.TotalMinutes < 60)
                agoText = UiLocale.FormatKey("S80E8BFB2C2E94921", (int)elapsed.TotalMinutes);
            else
                agoText = UiLocale.FormatKey("SC25F85967D4C3D73", (int)elapsed.TotalHours, elapsed.Minutes);

            ImGui.SameLine();
            ImGui.TextDisabled("|");
            ImGui.SameLine();
            ImGui.TextDisabled(UiLocale.FormatKey("S38A186BB32684C56", agoText));
        }

        if (viewingContentId.HasValue)
        {
            var charRow = knownCharacters.Find(c => c.ContentId == viewingContentId.Value);
            if (charRow != null && !string.IsNullOrEmpty(charRow.LastSeenUtc))
            {
                ImGui.SameLine();
                ImGui.TextDisabled("|");
                ImGui.SameLine();
                ImGui.TextDisabled(UiLocale.FormatKey("S8E720885AEEB6B2D", charRow.LastSeenUtc));
            }
        }

        if (lastSnapshotResult != null)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("|");
            ImGui.SameLine();
            ImGui.TextDisabled(lastSnapshotResult.Pending ? UiLocale.Get("S180888143EFE0354") : lastSnapshotResult.Success ? UiLocale.T(lastSnapshotResult.Trigger.ToString()) : UiLocale.Get("S53AD6F999B1F062F"));
            ImGui.SameLine();
            ImGui.TextDisabled("|");
            ImGui.SameLine();
            ImGui.TextColored(GetSnapshotQualityColor(lastSnapshotResult), UiLocale.T(GetSnapshotQualityLabel(lastSnapshotResult)));
            if (lastSnapshotResult.Warnings.Count > 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled("|");
                ImGui.SameLine();
                ImGui.TextDisabled(UiLocale.FormatKey("S971BC2700A186A8C", lastSnapshotResult.Warnings.Count));
            }
        }

        if (!string.IsNullOrEmpty(settingsHousingStatus) && DateTime.UtcNow < settingsHousingStatusExpiry)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("|");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(0.4f, 1.0f, 0.4f, 1.0f), DisplayUiMessage(settingsHousingStatus));
        }
    }
}

public enum SnapshotTrigger
{
    Manual,
    Login,
    Logout,
    AddonWatcher,
    AutoSaveTimer,
    XASlave,
    LegacyImport,
}

public sealed class SaveSnapshotResult
{
    public int PayloadVersion { get; init; } = IpcContractInfo.LastSnapshotResultJsonVersion;
    public bool Success { get; init; }
    public bool Pending { get; init; }
    public ulong ContentId { get; init; }
    public string CharacterName { get; init; } = string.Empty;
    public string HomeWorld { get; init; } = string.Empty;
    public SnapshotTrigger Trigger { get; init; }
    public string TriggerDetail { get; init; } = string.Empty;
    public string SavedAtUtc { get; init; } = string.Empty;
    public string SavedAtLocal { get; init; } = string.Empty;
    public string RefreshedAtUtc { get; init; } = string.Empty;
    public string RefreshedAtLocal { get; init; } = string.Empty;
    public int Gil { get; init; }
    public long RetainerGil { get; init; }
    public int RetainerCount { get; init; }
    public bool SavedFreeCompany { get; init; }
    public bool SavedVoyages { get; init; }
    public string Summary { get; set; } = string.Empty;
    public string Quality { get; set; } = string.Empty;
    public List<string> Warnings { get; init; } = new();
    internal bool RetainedExistingSnapshot { get; set; }
}

public sealed class CollectorValidationSummary
{
    public bool InventoryCollected { get; init; }
    public bool RetainersCollected { get; init; }
    public bool FreeCompanyCollected { get; init; }
    public bool VoyagesCollected { get; init; }
    public bool CollectionsCollected { get; init; }
    public bool QuestsCollected { get; init; }
    public bool AetherytesCollected { get; init; }
    public List<string> Warnings { get; init; } = new();
}

internal sealed record SearchItemRequest(uint ItemId, bool IsHq, string ItemName);

internal sealed class CurrentCharacterItemsIpcRequest
{
    public int Version { get; set; } = IpcContractInfo.CurrentCharacterItemsJsonVersion;
    public List<uint> ItemIds { get; set; } = new();
    public List<string> Sources { get; set; } = new();
    public bool IncludeZeroQuantity { get; set; }
}

internal sealed class CurrentCharacterItemsIpcResponse
{
    public int Version { get; set; }
    public int IpcContractVersion { get; set; }
    public bool Ready { get; set; }
    public CurrentCharacterItemsIpcCharacter Character { get; set; } = new();
    public List<CurrentCharacterItemIpcRow> Rows { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

internal sealed class CurrentCharacterItemsIpcCharacter
{
    public ulong ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string World { get; set; } = string.Empty;
}

internal sealed class CurrentCharacterItemIpcRow
{
    public string Source { get; set; } = string.Empty;
    public ulong OwnerContentId { get; set; }
    public ulong RetainerId { get; set; }
    public string RetainerName { get; set; } = string.Empty;
    public string ContainerName { get; set; } = string.Empty;
    public uint ItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public bool IsHq { get; set; }
    public string LastSeenUtc { get; set; } = string.Empty;
    public string SnapshotQuality { get; set; } = string.Empty;
}

internal sealed class AccountCharacterListIpcResponse
{
    public int Version { get; set; }
    public int IpcContractVersion { get; set; }
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsFullRosterAvailable { get; set; }
    public int XaSnapshotRows { get; set; }
    public int LegacyRows { get; set; }
    public int MergedRows { get; set; }
    public Dictionary<string, int> DataCenterCounts { get; set; } = new();
    public Dictionary<string, int> WorldCounts { get; set; } = new();
    public List<AccountCharacterListIpcCharacter> Characters { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

internal sealed class AccountCharacterListIpcCharacter
{
    public ulong ContentId { get; set; }
    public string CharacterKey { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public string DataCenterName { get; set; } = string.Empty;
    public string LastSnapshotUtc { get; set; } = string.Empty;
    public int SnapshotVersion { get; set; }
    public string SnapshotQuality { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public Dictionary<uint, int> JobLevels { get; set; } = new();
    public List<AccountCharacterListIpcJob> Jobs { get; set; } = new();
}

internal sealed class AccountCharacterListIpcJob
{
    public uint JobId { get; set; }
    public string JobAbbrev { get; set; } = string.Empty;
    public string JobName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public int Level { get; set; }
    public int LevelCap { get; set; }
    public bool IsUnlocked { get; set; }
    public uint CanonicalJobId { get; set; }
    public string CanonicalJobAbbrev { get; set; } = string.Empty;
    public bool IsJobUnlocked { get; set; }
    public string UnlockEvidence { get; set; } = string.Empty;
    public bool IsUnknown { get; set; }
}
