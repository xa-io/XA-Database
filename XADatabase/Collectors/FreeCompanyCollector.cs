using XADatabase.Localization;
﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using XADatabase.Data;
using XADatabase.Core.Collection;
using XADatabase.Core.Policies;
using XADatabase.Models;
using XADatabase.Services;

namespace XADatabase.Collectors;

public static class FreeCompanyCollector
{
    public static ulong LastFcId { get; private set; }

    internal static unsafe bool TryGetCurrentFcId(out ulong fcId)
    {
        var proxy = InfoProxyFreeCompany.Instance();
        fcId = proxy == null ? 0 : proxy->Id;
        return proxy != null;
    }

    private static void EnsureFcOwner(ulong fcId)
    {
        if (LastFcId == fcId) return;
        ClearPersistedValues();
        LastFcId = fcId;
    }

    private static readonly string[] GrandCompanyNames =
    {
        "None",
        "Maelstrom",
        "Order of the Twin Adder",
        "Immortal Flames",
    };

    /// <summary>
    /// Rank names extracted from InfoProxyFreeCompany.Ranks — keyed by array index (matches member Sort byte).
    /// Set after Collect() runs successfully.
    /// </summary>
    public static Dictionary<int, string> LastCollectedRankNames { get; private set; } = new();

    /// <summary>
    /// Last collected FC name from addon text node [23] (#8).
    /// Supplements InfoProxyFreeCompany.Name which may return empty via SpanToString.
    /// </summary>
    public static string LastFcName { get; private set; } = string.Empty;

    /// <summary>
    /// Last collected FC tag from addon text node [22] (#9) — e.g. " «Ozma»".
    /// </summary>
    public static string LastFcTag { get; private set; } = string.Empty;

    /// <summary>
    /// Last collected FC points value (persists across refreshes).
    /// Read from FreeCompany addon text node when addon is open.
    /// </summary>
    public static int LastFcPoints { get; private set; }

    /// <summary>
    /// Last collected FC chest gil amount (persists across refreshes).
    /// Read from the FreeCompanyChest addon while it is open.
    /// </summary>
    public static int LastFcGil { get; private set; }

    /// <summary>
    /// True once FC chest gil has been observed from a persisted snapshot or a live FC chest addon read.
    /// Lets the save path distinguish an authoritative chest-observed 0 from an uninitialized fallback 0.
    /// </summary>
    public static bool HasObservedFcChestGil { get; private set; }

    /// <summary>
    /// FC ID associated with the last authoritative FC chest gil value, when known.
    /// Prevents a live chest observation from leaking into another FC's cached snapshot.
    /// </summary>
    public static ulong LastObservedFcGilFcId { get; private set; }

    /// <summary>
    /// Last collected FC rank level (persists across refreshes).
    /// Read from FreeCompany addon text node [19] (#13) "Rank: 30".
    /// Supplements proxy->Rank as fallback when proxy returns 0.
    /// </summary>
    public static byte LastFcRank { get; private set; }

    /// <summary>
    /// Last collected estate description (persists across refreshes).
    /// E.g. "Plot 4, 9th Ward, Empyreum (Small)"
    /// </summary>
    public static string LastEstate { get; private set; } = string.Empty;

    public static SectionResult<FreeCompanyEntry?> CollectSection(XaServices services, bool canProveAuthoritativeEmpty)
    {
        try
        {
            var localPlayer = services.ObjectTable.LocalPlayer;
            var liveTag = services.ClientState.IsLoggedIn && services.PlayerState.IsLoaded
                && localPlayer != null
                && !services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
                && !services.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]
                    ? localPlayer.CompanyTag.TextValue.Trim() : null;
            if (TryGetCurrentFcId(out var fcId) && (fcId != 0 || canProveAuthoritativeEmpty && liveTag == string.Empty))
                EnsureFcOwner(fcId);
            TryCollectFromOpenAddons(services);
            var value = Collect(liveTag);
            if (value == null)
            {
                return canProveAuthoritativeEmpty && liveTag == string.Empty
                    ? SectionResult<FreeCompanyEntry?>.AuthoritativeEmpty(null)
                    : SectionResult<FreeCompanyEntry?>.Unavailable(null, UiMessage.Retain(UiMessage.Key("S2BD7A28650E52CD8")));
            }

            return SectionResult<FreeCompanyEntry?>.Available(value);
        }
        catch (Exception ex)
        {
            services.Log.Error(ex, "[XA] Free-company collection failed.");
            return SectionResult<FreeCompanyEntry?>.Failed(null, UiMessage.Retain(UiMessage.FromException(ex)));
        }
    }

    public static unsafe FreeCompanyEntry? Collect(string? liveTag = null)
    {
        var proxy = InfoProxyFreeCompany.Instance();
        if (proxy == null)
            return null;

        // No FC if ID is 0
        if (proxy->Id == 0)
            return null;

        EnsureFcOwner(proxy->Id);

        var gcByte = (int)proxy->GrandCompany;
        var gcName = gcByte >= 0 && gcByte < GrandCompanyNames.Length ? GrandCompanyNames[gcByte] : "Unknown";

        // Read FC name and master from FixedSizeArray spans
        // SpanToString may return empty for Name — fallback to addon-read LastFcName
        var fcName = SpanToString(proxy->Name);
        if (string.IsNullOrEmpty(fcName) && !string.IsNullOrEmpty(LastFcName))
            fcName = LastFcName;
        var fcMaster = SpanToString(proxy->Master);

        // A retained member page can still belong to the previous FC. The loaded
        // local player's tag wins, even when it authoritatively becomes empty.
        var fcTag = FreeCompanyIdentityPolicy.ResolveTag(proxy->Id, liveTag,
            LastFcId, LastFcTag, FcMemberCollector.LastCollectedFcId, FcMemberCollector.LastCollectedFcTag);
        if (liveTag != null) LastFcTag = fcTag;

        // Custom FC rank names: direct struct access remains untrusted until
        // runtime-verified under API 15, so addon/fallback rank naming stays preferred.
        LastCollectedRankNames = new Dictionary<int, string>();

        return new FreeCompanyEntry
        {
            FcId = proxy->Id,
            Name = fcName,
            Tag = fcTag,
            Master = fcMaster,
            GrandCompany = (byte)proxy->GrandCompany,
            GrandCompanyName = gcName,
            OnlineMembers = proxy->OnlineMembers,
            TotalMembers = proxy->TotalMembers,
            HomeWorldId = proxy->HomeWorldId,
            FcPoints = LastFcPoints,
            FcGil = LastFcGil,
            FcGilObserved = HasObservedFcChestGil || LastFcGil > 0,
            Estate = HousingPlotSizeData.ApplySizeSuffix(LastEstate),
            Rank = proxy->Rank > 0 ? proxy->Rank : LastFcRank,
        };
    }

    /// <summary>
    /// Seed the static FC fallback values from persisted DB values.
    /// Called on startup so that Collect() returns non-zero values even before the addon is opened.
    /// </summary>
    public static void SeedPersistedValues(int fcPoints, string estate, string fcName = "", string fcTag = "", byte fcRank = 0, int fcGil = 0, bool fcGilObserved = false, ulong fcId = 0)
    {
        if (fcId == 0) return;
        EnsureFcOwner(fcId);
        if (LastFcPoints == 0 && fcPoints > 0)
            LastFcPoints = fcPoints;
        // Once chest gil has been observed this session, LastFcGil == 0 can be an authoritative
        // chest-read 0 — persisted seeding must not overwrite it with an older non-zero value.
        var hadObservedFcChestGil = HasObservedFcChestGil;
        if (!HasObservedFcChestGil && (fcGil > 0 || fcGilObserved))
        {
            HasObservedFcChestGil = true;
            if (fcId != 0)
                LastObservedFcGilFcId = fcId;
        }
        if (!hadObservedFcChestGil && LastFcGil == 0 && (fcGil > 0 || fcGilObserved))
            LastFcGil = fcGil;
        if (string.IsNullOrEmpty(LastEstate) && !string.IsNullOrEmpty(estate))
            LastEstate = HousingPlotSizeData.ApplySizeSuffix(estate);
        if (string.IsNullOrEmpty(LastFcName) && !string.IsNullOrEmpty(fcName))
            LastFcName = fcName;
        if (string.IsNullOrEmpty(LastFcTag) && !string.IsNullOrEmpty(fcTag))
            LastFcTag = fcTag;
        if (LastFcRank == 0 && fcRank > 0)
            LastFcRank = fcRank;
    }

    /// <summary>Apply a committed manual reset only to the matching collector owner.</summary>
    public static void ResetChestGil(ulong fcId, ulong cachedFcId)
    {
        if (fcId == 0
            || (LastObservedFcGilFcId != fcId
                && !(LastObservedFcGilFcId == 0 && cachedFcId == fcId)))
            return;

        LastFcGil = 0;
        HasObservedFcChestGil = true;
        LastObservedFcGilFcId = fcId;
    }

    public static void ClearPersistedValues()
    {
        LastFcId = 0;
        LastCollectedRankNames = new Dictionary<int, string>();
        LastAddonMemberRanks = new Dictionary<string, string>();
        LastFcName = string.Empty;
        LastFcTag = string.Empty;
        LastFcPoints = 0;
        LastFcGil = 0;
        HasObservedFcChestGil = false;
        LastObservedFcGilFcId = 0;
        LastFcRank = 0;
        LastEstate = string.Empty;
    }

    /// <summary>
    /// Try reading FC points and estate from currently-open addons (via GetAddonByName).
    /// Safe to call anytime — returns silently if addons are not open.
    /// Used by Refresh+Save so data appears while the windows are still open.
    /// </summary>
    public static unsafe void TryCollectFromOpenAddons(XaServices services)
    {
        try
        {
            var fcAddon = GetAddonByName("FreeCompany");
            if (fcAddon != null && fcAddon->IsVisible && fcAddon->IsReady)
            {
                services.Log.Debug("[XA] FreeCompany addon is open — reading FC points.");
                CollectFromAddon(services, (nint)fcAddon);
            }

            var fcChestAddon = GetAddonByName("FreeCompanyChest");
            if (fcChestAddon != null && fcChestAddon->IsVisible && fcChestAddon->IsReady)
            {
                services.Log.Debug("[XA] FreeCompanyChest addon is open — reading FC chest gil.");
                CollectChestGilFromAddon(services, (nint)fcChestAddon);
            }
        }
        catch (Exception ex)
        {
            services.Log.Error($"[XA] TryCollect FC error: {ex.Message}");
        }

        // Try reading rank names from FC member list
        TryCollectRankNamesFromAddon(services);
    }

    /// <summary>
    /// Read FC points and estate info from the FreeCompany addon text nodes.
    /// Call this when the FreeCompany addon is open (PostSetup or on demand).
    /// FreeCompany addon node [15] (#17) = FC points text (e.g. "40,070")
    /// </summary>
    public static unsafe void CollectFromAddon(XaServices services, nint addonPtr)
    {
        try
        {
            if (!TryGetCurrentFcId(out var fcId) || fcId == 0) return;
            EnsureFcOwner(fcId);
            if (addonPtr == nint.Zero)
            {
                services.Log.Debug("[XA] FreeCompany addon pointer is zero");
                return;
            }
            var addon = (AtkUnitBase*)addonPtr;
            services.Log.Debug($"[XA] FreeCompany addon: IsVisible={addon->IsVisible}, NodeCount={addon->UldManager.NodeListCount}");

            var allText = AddonTextReader.ReadAllText(addon);

            foreach (var (path, nodeId, text) in allText)
            {
                // FC Name — node [23] (#8) e.g. "We Got Sucked"
                if (path == "[23]" && nodeId == 8 && !string.IsNullOrWhiteSpace(text))
                {
                    LastFcName = text.Trim();
                    services.Log.Information($"[XA] FC name from addon: \"{LastFcName}\"");
                }

                // FC Tag — node [22] (#9) e.g. " «Ozma»"
                if (path == "[22]" && nodeId == 9 && !string.IsNullOrWhiteSpace(text))
                {
                    var tag = text.Trim().Replace("«", "").Replace("»", "").Trim();
                    if (tag.Length > 0)
                    {
                        LastFcTag = tag;
                        services.Log.Information($"[XA] FC tag from addon: \"{LastFcTag}\"");
                    }
                }

                // FC Rank — node [19] (#13) "Rank: 30"
                if (path == "[19]" && nodeId == 13 && text.StartsWith("Rank:", StringComparison.OrdinalIgnoreCase))
                {
                    var rankStr = text.Replace("Rank:", "", StringComparison.OrdinalIgnoreCase).Trim();
                    if (byte.TryParse(rankStr, out var rank) && rank >= 1 && rank <= 30)
                    {
                        LastFcRank = rank;
                        services.Log.Information($"[XA] FC rank from {path} (#{nodeId}): {rank} (raw: \"{text}\")");
                    }
                }

                // FC Points — numeric value > 100
                var cleaned = text.Replace(",", "").Replace(".", "").Trim();
                if (int.TryParse(cleaned, out var points) && points > 100)
                {
                    LastFcPoints = points;
                    services.Log.Information($"[XA] FC points from {path} (#{nodeId}): {points} (raw: \"{text}\")");
                }
            }
        }
        catch (Exception ex)
        {
            services.Log.Error($"[XA] CollectFromAddon error: {ex.Message}");
        }
    }

    /// <summary>
    /// Read FC chest gil from the FreeCompanyChest addon text nodes.
    /// Known gil node: [93]→[2] (#2), e.g. "69".
    /// </summary>
    public static unsafe void CollectChestGilFromAddon(XaServices services, nint addonPtr)
    {
        try
        {
            if (!TryGetCurrentFcId(out var fcId) || fcId == 0) return;
            EnsureFcOwner(fcId);
            if (addonPtr == nint.Zero)
            {
                services.Log.Debug("[XA] FreeCompanyChest addon pointer is zero");
                return;
            }

            var addon = (AtkUnitBase*)addonPtr;
            services.Log.Debug($"[XA] FreeCompanyChest addon: IsVisible={addon->IsVisible}, NodeCount={addon->UldManager.NodeListCount}");

            var allText = AddonTextReader.ReadAllText(addon);
            foreach (var (path, nodeId, text) in allText)
            {
                if (path != "[93]→[2]" || nodeId != 2)
                    continue;

                if (!TryParseGilValue(text, out var gil))
                    continue;

                LastFcGil = gil;
                HasObservedFcChestGil = true;
                var proxy = InfoProxyFreeCompany.Instance();
                LastObservedFcGilFcId = proxy != null ? proxy->Id : 0;
                services.Log.Information($"[XA] FC chest gil from {path} (#{nodeId}): {gil} (raw: \"{text}\")");
                break;
            }
        }
        catch (Exception ex)
        {
            services.Log.Error($"[XA] CollectChestGilFromAddon error: {ex.Message}");
        }
    }

    /// <summary>
    /// Last collected member name → rank name mapping from FreeCompanyMember addon.
    /// Keyed by member name (e.g. "Sprite Island" → "Master").
    /// </summary>
    public static Dictionary<string, string> LastAddonMemberRanks { get; private set; } = new();

    /// <summary>
    /// Read FC member rank names from FreeCompanyMember addon text nodes.
    /// This addon opens when the Members tab is clicked in the FreeCompany window.
    ///
    /// Node structure inside NodeList[32] (List Component):
    ///   [32]→[N] = ListItemRenderer per member (N=2,3,4...)
    ///   [32]→[N]→[13] (#23) = Rank name (e.g. "Master", "Member")
    ///   [32]→[N]→[17] (#19) = Location/Last seen (e.g. "Kugane", "6h", "27d")
    ///   [32]→[N]→[23] (#13) = Level (e.g. "90")
    ///   [32]→[N]→[28] (#8) = Character name (e.g. "Sprite Island")
    ///   [32]→[N]→[30]→[4] (#4) = Message (usually "-")
    /// </summary>
    public static unsafe void TryCollectRankNamesFromAddon(XaServices services)
    {
        try
        {
            if (!TryGetCurrentFcId(out var fcId) || fcId == 0) return;
            EnsureFcOwner(fcId);
            var members = InfoProxyFreeCompanyMember.Instance();
            if (members == null || !FreeCompanyIdentityPolicy.CanReuse(fcId, members->FreeCompanyId)) return;
            var memberAddon = GetAddonByName("FreeCompanyMember");
            if (memberAddon == null || !memberAddon->IsVisible || !memberAddon->IsReady) return;

            var allText = AddonTextReader.ReadAllText(memberAddon);

            // Parse member entries: [32]→[N]→[28] (#8) = name, [32]→[N]→[13] (#23) = rank
            // Group by the [N] index to pair name+rank per member
            var memberData = new Dictionary<string, (string? Name, string? Rank)>(); // key = "[N]" index

            foreach (var (path, nodeId, text) in allText)
            {
                if (string.IsNullOrWhiteSpace(text)) continue;

                // Match pattern: [32]→[N]→[child]
                if (!path.StartsWith("[32]→[")) continue;
                var parts = path.Split('→');
                if (parts.Length < 3) continue;

                var memberIdx = parts[1]; // e.g. "[2]", "[3]", "[4]"
                var childPath = string.Join("→", parts.Skip(2)); // e.g. "[13]", "[28]", "[30]→[4]"

                if (!memberData.ContainsKey(memberIdx))
                    memberData[memberIdx] = (null, null);

                var entry = memberData[memberIdx];

                // [32]→[N]→[28] (#8) = Character name
                if (childPath == "[28]" && nodeId == 8)
                    entry.Name = text.Trim();

                // [32]→[N]→[13] (#23) = Rank name
                if (childPath == "[13]" && nodeId == 23)
                    entry.Rank = text.Trim();

                memberData[memberIdx] = entry;
            }

            // Build name → rank mapping (deduplication: skip entries without both name and rank)
            var nameToRank = new Dictionary<string, string>();
            foreach (var (idx, data) in memberData)
            {
                if (!string.IsNullOrEmpty(data.Name) && !string.IsNullOrEmpty(data.Rank))
                {
                    if (!nameToRank.ContainsKey(data.Name))
                    {
                        nameToRank[data.Name] = data.Rank;
                        services.Log.Debug($"[XA] FCMember addon: \"{data.Name}\" → rank \"{data.Rank}\"");
                    }
                }
            }

            if (nameToRank.Count > 0)
            {
                LastAddonMemberRanks = nameToRank;
                services.Log.Information($"[XA] FCMember addon ranks: {string.Join(", ", nameToRank.Select(kv => $"\"{kv.Key}\"=\"{kv.Value}\""))}");
            }
        }
        catch (Exception ex)
        {
            services.Log.Error($"[XA] TryCollectRankNames error: {ex.Message}");
        }
    }

    /// <summary>
    /// Read estate info from the HousingSignBoard addon text nodes.
    /// Node [50] (#21) = estate text (e.g. "Plot 4, 9th Ward, Empyreum (Small)")
    /// </summary>
    public static unsafe void CollectEstateFromAddon(XaServices services, nint addonPtr)
    {
        try
        {
            if (!TryGetCurrentFcId(out var fcId) || fcId == 0) return;
            EnsureFcOwner(fcId);
            if (addonPtr == nint.Zero)
            {
                services.Log.Debug("[XA] HousingSignBoard addon pointer is zero");
                return;
            }
            var addon = (AtkUnitBase*)addonPtr;
            services.Log.Debug($"[XA] HousingSignBoard addon: IsVisible={addon->IsVisible}, NodeCount={addon->UldManager.NodeListCount}");

            var allText = AddonTextReader.ReadAllText(addon);

            // Search for text containing "Ward" and a number (the actual address, not the label)
            foreach (var (path, nodeId, text) in allText)
            {
                if (text.Contains("Ward") && (text.Contains("Plot") || text.Contains(",")))
                {
                    // Skip labels like "Address", "Plot Details" — actual address has commas
                    if (text.Contains(","))
                    {
                        LastEstate = HousingPlotSizeData.ApplySizeSuffix(text.Trim());
                        services.Log.Information($"[XA] Estate from {path} (#{nodeId}): \"{LastEstate}\"");
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            services.Log.Error($"[XA] CollectEstateFromAddon error: {ex.Message}");
        }
    }

    private static unsafe AtkUnitBase* GetAddonByName(string addonName)
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null)
            return null;

        return stage->RaptureAtkUnitManager->GetAddonByName(addonName);
    }

    private static string SpanToString(Span<byte> span)
    {
        int len = span.IndexOf((byte)0);
        if (len < 0) len = span.Length;
        if (len == 0) return string.Empty;
        return Encoding.UTF8.GetString(span.Slice(0, len));
    }

    private static bool TryParseGilValue(string text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var digits = new string(text.Where(char.IsDigit).ToArray());
        return digits.Length > 0 && int.TryParse(digits, out value);
    }
}
