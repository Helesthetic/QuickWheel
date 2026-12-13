using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace QuickWheel.Core;

public enum AetheryteHouseKind
{
    None = 0,
    PrivateHouse = 1,
    FcHouse = 2,
    Apartment = 3,
    SharedHouse = 4,
}

public readonly record struct AetheryteSnapshot(
    uint AetheryteId,
    byte SubIndex,
    string DisplayName,
    string ZoneName,
    string RegionName,
    uint RegionIconId,
    uint ExVersionId,
    uint GilCost,
    bool IsFavourite,
    bool IsFree,
    AetheryteHouseKind HouseKind,
    byte Ward,
    byte Plot,
    bool IsMainCity = false)
{
    public bool IsHousing => HouseKind != AetheryteHouseKind.None;
    public string TargetKey => $"{AetheryteId}:{SubIndex}";
    public string CostText => GilCost == 0 ? "Free" : $"{GilCost} Gil";
}

public readonly record struct GearsetSnapshot(
    byte Id,
    string Name,
    uint ClassJobId,
    string JobAbbrev,
    string RoleKey,
    uint JobIconId,
    short ItemLevel,
    bool IsCurrent);

public enum CollectibleKind
{
    Emote = 0,
    Mount = 1,
    Minion = 2,
    Fashion = 3,
}

public readonly record struct CollectibleSnapshot(
    uint RowId,
    string Name,
    string Command,
    uint IconId,
    bool IsUnlocked);

public sealed class TeleportRegionGroup
{
    public string Name { get; init; } = string.Empty;
    public uint IconId { get; init; }
    public int FontAwesomeIcon { get; init; }
    public uint ExVersionId { get; init; }
    public bool IsHomeAndFavs { get; init; }
    public bool IsFriendEstateDetail { get; init; }
    public bool IsGearsetRole { get; init; }
    public bool IsMuted { get; init; }
    public string MutedReason { get; init; } = string.Empty;
    public AtlasFriendEntry? FriendOwner { get; init; }
    public List<AetheryteSnapshot> Aetherytes { get; init; } = [];
    public List<GearsetSnapshot> Gearsets { get; init; } = [];

    public int ItemCount => IsFriendEstateDetail
        ? (FriendOwner != null && FriendOwner.CachedEstates.Count > 0 ? FriendOwner.CachedEstates.Count : 1)
        : (IsGearsetRole ? Gearsets.Count : Aetherytes.Count);
}

public readonly record struct FriendSnapshot(
    ulong ContentId,
    string Name,
    string FcTag,
    bool IsOtherServer,
    uint HomeWorldId = 0,
    string HomeWorldName = "");

/// <summary>
/// Safe wrapper around FFXIV native UI & game services:
/// - Executing native FFXIV game commands (/gpose, /visor, /cpose, /hud, emotes)
/// - Native Auto Teleport via Telepo (supporting Cities, Private House, FC House, Shared House, Apartment)
/// - Detecting active native FFXIV chat / text input focus
/// - Playing subtle native FFXIV UI sound effects
/// </summary>
public sealed class GameBridge
{
    // Standard FFXIV UI sound IDs (subtle & unobtrusive)
    public const uint SoundHoverTick  = 1;  // Soft cursor move tick
    public const uint SoundConfirm    = 2;  // Crisp confirm click
    public const uint SoundCancel     = 3;  // Subtle back/cancel
    public const uint SoundSwitchRing = 6;  // Soft page switch

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IClientState _clientState;
    private readonly IPlayerState _playerState;
    private readonly ICondition _condition;
    private readonly IAetheryteList _aetheryteList;
    private readonly IDataManager _dataManager;
    private readonly IFramework _framework;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;

    private readonly Dictionary<ulong, AetheryteSnapshot> _aetheryteMap = [];
    private readonly List<AetheryteSnapshot> _sortedAetherytes = [];
    private readonly List<TeleportRegionGroup> _regionsOldestFirst = [];
    private readonly List<TeleportRegionGroup> _regionsNewestFirst = [];
    private readonly List<TeleportRegionGroup> _gearsetRoleGroups = [];
    private readonly List<FriendSnapshot> _sortedFriends = [];
    private readonly Dictionary<CollectibleKind, List<CollectibleSnapshot>> _collectibleRawCache = [];
    private readonly Dictionary<(CollectibleKind Kind, bool UnlockedOnly), (DateTime Utc, List<CollectibleSnapshot> Items)> _collectibleFilteredCache = [];
    private DateTime _lastAetheryteRefreshUtc = DateTime.MinValue;
    private DateTime _lastGearsetRefreshUtc = DateTime.MinValue;

    public GameBridge(
        IDalamudPluginInterface pluginInterface,
        IClientState clientState,
        IPlayerState playerState,
        ICondition condition,
        IAetheryteList aetheryteList,
        IDataManager dataManager,
        IFramework framework,
        IChatGui chatGui,
        IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _clientState = clientState;
        _playerState = playerState;
        _condition = condition;
        _aetheryteList = aetheryteList;
        _dataManager = dataManager;
        _framework = framework;
        _chatGui = chatGui;
        _log = log;
    }

    public uint GetCurrentWorldId()
    {
        if (!_clientState.IsLoggedIn)
            return 0;
        return _playerState.CurrentWorld.RowId;
    }

    public string GetWorldName(uint worldId)
    {
        if (worldId == 0)
            return string.Empty;
        try
        {
            var sheet = _dataManager.GetExcelSheet<World>();
            if (sheet != null && sheet.TryGetRow(worldId, out var row))
                return row.Name.ExtractText();
        }
        catch { }
        return string.Empty;
    }

    /// <summary>
    /// Returns true if the friend's estate can be teleported to from the player's current world/region.
    /// Uses live InfoProxyFriendList (IsOtherServer / HomeWorld) with cached HomeWorldId fallback for DC Travel.
    /// </summary>
    public bool IsFriendAvailableOnCurrentWorld(AtlasFriendEntry friend, out string mutedReason)
    {
        mutedReason = string.Empty;
        if (!_clientState.IsLoggedIn)
            return true;

        uint currentWorldId = GetCurrentWorldId();
        bool foundInProxy = false;
        bool isOtherServer = false;
        uint proxyHomeWorld = 0;

        try
        {
            LookupFriendServerUnsafe(friend.ContentId, out foundInProxy, out isOtherServer, out proxyHomeWorld);
        }
        catch { }

        if (proxyHomeWorld > 0 && friend.HomeWorldId != proxyHomeWorld)
        {
            friend.HomeWorldId = proxyHomeWorld;
            string wn = GetWorldName(proxyHomeWorld);
            if (!string.IsNullOrWhiteSpace(wn))
                friend.HomeWorldName = wn;
        }
        else if (friend.HomeWorldId > 0 && string.IsNullOrWhiteSpace(friend.HomeWorldName))
        {
            string wn = GetWorldName(friend.HomeWorldId);
            if (!string.IsNullOrWhiteSpace(wn))
                friend.HomeWorldName = wn;
        }

        if (foundInProxy)
        {
            if (isOtherServer || (proxyHomeWorld > 0 && currentWorldId > 0 && proxyHomeWorld != currentWorldId))
            {
                mutedReason = !string.IsNullOrWhiteSpace(friend.HomeWorldName)
                    ? $"{friend.HomeWorldName} · Other World"
                    : "Other World";
                return false;
            }

            return true;
        }

        // Fallback when DC/Region-traveling where friend may not be loaded in current proxy
        if (friend.HomeWorldId > 0 && currentWorldId > 0 && friend.HomeWorldId != currentWorldId)
        {
            mutedReason = !string.IsNullOrWhiteSpace(friend.HomeWorldName)
                ? $"{friend.HomeWorldName} · Other World"
                : "Other World";
            return false;
        }

        return true;
    }

    private static unsafe void LookupFriendServerUnsafe(ulong contentId, out bool found, out bool isOtherServer, out uint homeWorldId)
    {
        found = false;
        isOtherServer = false;
        homeWorldId = 0;

        var proxy = InfoProxyFriendList.Instance();
        if (proxy == null)
            return;

        uint count = proxy->GetEntryCount();
        for (uint i = 0; i < count; i++)
        {
            var entry = proxy->GetEntry(i);
            if (entry != null && entry->ContentId == contentId)
            {
                found = true;
                isOtherServer = entry->IsOtherServer;
                homeWorldId = entry->HomeWorld;
                return;
            }
        }
    }

    public static ulong MakeAetheryteKey(uint aetheryteId, byte subIndex)
        => ((ulong)aetheryteId << 8) | subIndex;

    public static bool TryParseTeleportTarget(string target, out uint aetheryteId, out byte subIndex)
    {
        aetheryteId = 0;
        subIndex = 0;
        if (string.IsNullOrWhiteSpace(target))
            return false;

        string trimmed = target.Trim();
        int sep = trimmed.IndexOf(':');
        if (sep > 0)
        {
            if (!uint.TryParse(trimmed[..sep], out aetheryteId) || aetheryteId == 0)
                return false;
            byte.TryParse(trimmed[(sep + 1)..], out subIndex);
            return true;
        }

        return uint.TryParse(trimmed, out aetheryteId) && aetheryteId > 0;
    }

    private static bool IsFcHousingAetheryteId(uint id) => id is 56 or 57 or 58 or 96 or 164;

    private static bool IsPrivateHousingAetheryteId(uint id) => id is 59 or 60 or 61 or 97 or 165;

    private static bool IsHousingAetheryteId(uint id) => IsFcHousingAetheryteId(id) || IsPrivateHousingAetheryteId(id);

    public void RefreshAetherytes(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _lastAetheryteRefreshUtc).TotalSeconds < 2.0)
            return;

        _lastAetheryteRefreshUtc = now;
        _aetheryteMap.Clear();
        _sortedAetherytes.Clear();
        _regionsOldestFirst.Clear();
        _regionsNewestFirst.Clear();

        if (!_clientState.IsLoggedIn)
            return;

        try
        {
            var aethSheet = _dataManager.GetExcelSheet<Aetheryte>();
            var terrSheet = _dataManager.GetExcelSheet<TerritoryType>();

            if (!TryPopulateFromTelepo(aethSheet, terrSheet))
                PopulateFromDalamudFallback(aethSheet, terrSheet);

            // Sort: Private House -> FC House -> Apartment -> Shared House -> Favorites -> Free -> Alphabetical
            _sortedAetherytes.Sort((a, b) =>
            {
                int housePriorityA = GetHouseSortPriority(a.HouseKind);
                int housePriorityB = GetHouseSortPriority(b.HouseKind);
                int houseCmp = housePriorityA.CompareTo(housePriorityB);
                if (houseCmp != 0) return houseCmp;

                int favCmp = b.IsFavourite.CompareTo(a.IsFavourite);
                if (favCmp != 0) return favCmp;

                int freeCmp = (b.IsFree || b.GilCost == 0).CompareTo(a.IsFree || a.GilCost == 0);
                if (freeCmp != 0) return freeCmp;

                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            BuildRegionGroups();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Failed to enumerate unlocked Aetherytes.");
        }
    }

    private void BuildRegionGroups()
    {
        var homeAndFavs = new TeleportRegionGroup
        {
            Name = "Home & Favs",
            IconId = 111u,
            ExVersionId = 999u,
            IsHomeAndFavs = true,
        };

        var regionDict = new Dictionary<string, TeleportRegionGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (var a in _sortedAetherytes)
        {
            if (a.IsHousing || a.IsFavourite || a.IsFree || a.GilCost == 0)
            {
                if (homeAndFavs.Aetherytes.Count < 16)
                    homeAndFavs.Aetherytes.Add(a);
            }

            if (a.IsHousing)
                continue;

            string rName = string.IsNullOrWhiteSpace(a.RegionName) ? "Other" : a.RegionName;
            if (!regionDict.TryGetValue(rName, out var grp))
            {
                grp = new TeleportRegionGroup
                {
                    Name = rName,
                    IconId = a.RegionIconId > 0 ? a.RegionIconId : 111u,
                    ExVersionId = a.ExVersionId,
                    IsHomeAndFavs = false,
                };
                regionDict[rName] = grp;
            }
            if (grp.Aetherytes.Count < 16)
                grp.Aetherytes.Add(a);
        }

        // Sort Aetherytes inside each region: Main City locked at top (12 o'clock), then favorites, then A-Z
        foreach (var grp in regionDict.Values)
        {
            grp.Aetherytes.Sort((a, b) =>
            {
                int cityCmp = b.IsMainCity.CompareTo(a.IsMainCity);
                if (cityCmp != 0) return cityCmp;
                int favCmp = b.IsFavourite.CompareTo(a.IsFavourite);
                if (favCmp != 0) return favCmp;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
        }

        var rawRegions = regionDict.Values.ToList();

        // Oldest expansion first (ARR -> DT)
        var oldest = rawRegions
            .OrderBy(r => r.ExVersionId)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Newest expansion first (DT -> EW -> ShB -> SB -> HW -> ARR)
        var newest = rawRegions
            .OrderByDescending(r => r.ExVersionId)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (homeAndFavs.Aetherytes.Count > 0)
        {
            _regionsOldestFirst.Add(homeAndFavs);
            _regionsNewestFirst.Add(homeAndFavs);
        }

        _regionsOldestFirst.AddRange(oldest);
        _regionsNewestFirst.AddRange(newest);
    }

    public IReadOnlyList<TeleportRegionGroup> GetTeleportRegions(bool newestFirst, bool forceRefresh = false)
    {
        RefreshAetherytes(forceRefresh);
        return newestFirst ? _regionsNewestFirst : _regionsOldestFirst;
    }

    private static int GetHouseSortPriority(AetheryteHouseKind kind) => kind switch
    {
        AetheryteHouseKind.PrivateHouse => 0,
        AetheryteHouseKind.FcHouse      => 1,
        AetheryteHouseKind.Apartment    => 2,
        AetheryteHouseKind.SharedHouse  => 3,
        _ => 10,
    };

    private unsafe bool TryPopulateFromTelepo(
        Lumina.Excel.ExcelSheet<Aetheryte>? aethSheet,
        Lumina.Excel.ExcelSheet<TerritoryType>? terrSheet)
    {
        var telepo = Telepo.Instance();
        if (telepo == null)
            return false;

        // Refresh FFXIV's native teleport list so Private House, FC House, & Apartments are always up-to-date
        telepo->UpdateAetheryteList();
        var list = telepo->TeleportList;
        if (list.Count == 0)
            return false;

        for (int i = 0; i < list.Count; i++)
        {
            var info = list[i];
            if (info.AetheryteId == 0)
                continue;

            bool hasValidHouseId = info.HouseId.Id != 0 &&
                                   info.HouseId.Id != ulong.MaxValue &&
                                   info.HouseId.TerritoryTypeId != 0 &&
                                   info.HouseId.TerritoryTypeId != ushort.MaxValue &&
                                   info.HouseId.WardIndex < 60 &&
                                   info.HouseId.PlotIndex < 120;

            bool isHousing = info.IsApartment ||
                             info.IsSharedHouse ||
                             hasValidHouseId ||
                             IsHousingAetheryteId(info.AetheryteId);

            AetheryteHouseKind houseKind = AetheryteHouseKind.None;
            if (isHousing)
            {
                if (info.IsApartment || info.EstateType is EstateType.ApartmentBuilding or EstateType.ApartmentRoom)
                {
                    houseKind = AetheryteHouseKind.Apartment;
                }
                else if (info.IsSharedHouse || info.EstateType == EstateType.SharedEstate)
                {
                    houseKind = AetheryteHouseKind.SharedHouse;
                }
                else if (info.EstateType == EstateType.PersonalEstate || IsPrivateHousingAetheryteId(info.AetheryteId))
                {
                    houseKind = AetheryteHouseKind.PrivateHouse;
                }
                else
                {
                    houseKind = AetheryteHouseKind.FcHouse;
                }
            }

            byte ward = info.Ward is > 0 and <= 60
                ? info.Ward
                : (hasValidHouseId ? (byte)(info.HouseId.WardIndex + 1) : (byte)0);
            byte plot = info.Plot is > 0 and <= 120
                ? info.Plot
                : (hasValidHouseId ? (byte)(info.HouseId.PlotIndex + 1) : (byte)0);

            AddAetheryteEntry(
                aethSheet,
                terrSheet,
                info.AetheryteId,
                info.SubIndex,
                info.TerritoryId,
                info.GilCost,
                info.IsFavourite,
                info.IsFreeAetheryte,
                houseKind,
                ward,
                plot);
        }

        return _sortedAetherytes.Count > 0;
    }

    private void PopulateFromDalamudFallback(
        Lumina.Excel.ExcelSheet<Aetheryte>? aethSheet,
        Lumina.Excel.ExcelSheet<TerritoryType>? terrSheet)
    {
        foreach (var entry in _aetheryteList)
        {
            if (entry.AetheryteId == 0)
                continue;

            bool isHousing = entry.IsApartment || entry.IsSharedHouse || (entry.Ward is > 0 and <= 60) || IsHousingAetheryteId(entry.AetheryteId);
            AetheryteHouseKind houseKind = AetheryteHouseKind.None;
            if (isHousing)
            {
                if (entry.IsApartment)
                    houseKind = AetheryteHouseKind.Apartment;
                else if (entry.IsSharedHouse)
                    houseKind = AetheryteHouseKind.SharedHouse;
                else if (IsPrivateHousingAetheryteId(entry.AetheryteId))
                    houseKind = AetheryteHouseKind.PrivateHouse;
                else
                    houseKind = AetheryteHouseKind.FcHouse;
            }

            AddAetheryteEntry(
                aethSheet,
                terrSheet,
                entry.AetheryteId,
                entry.SubIndex,
                (ushort)entry.TerritoryId,
                entry.GilCost,
                entry.IsFavourite,
                entry.GilCost == 0,
                houseKind,
                entry.Ward,
                entry.Plot);
        }
    }

    private void AddAetheryteEntry(
        Lumina.Excel.ExcelSheet<Aetheryte>? aethSheet,
        Lumina.Excel.ExcelSheet<TerritoryType>? terrSheet,
        uint aetheryteId,
        byte subIndex,
        ushort territoryId,
        uint gilCost,
        bool isFavourite,
        bool isFree,
        AetheryteHouseKind houseKind,
        byte ward,
        byte plot)
    {
        string placeName = string.Empty;
        string zoneName = string.Empty;
        string districtName = string.Empty;
        string regionName = string.Empty;
        uint regionIconId = 0;
        uint exVersionId = 0;
        bool isMainCity = false;

        if (aethSheet != null && aethSheet.TryGetRow(aetheryteId, out var aethRow))
        {
            placeName = aethRow.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
            isMainCity = houseKind == AetheryteHouseKind.None && aethRow.AethernetGroup > 0;
            var aethTerr = aethRow.Territory.ValueNullable;
            if (aethTerr.HasValue)
            {
                districtName = aethTerr.Value.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
                zoneName = aethTerr.Value.PlaceNameZone.ValueNullable?.Name.ExtractText() ?? string.Empty;
                regionName = aethTerr.Value.PlaceNameRegion.ValueNullable?.Name.ExtractText() ?? string.Empty;
                if (aethTerr.Value.PlaceNameRegionIcon > 0)
                    regionIconId = (uint)aethTerr.Value.PlaceNameRegionIcon;
                exVersionId = aethTerr.Value.ExVersion.RowId;
            }
        }

        if (territoryId > 0 && terrSheet != null && terrSheet.TryGetRow(territoryId, out var terrRow))
        {
            if (string.IsNullOrWhiteSpace(districtName))
                districtName = terrRow.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(zoneName))
                zoneName = terrRow.PlaceNameZone.ValueNullable?.Name.ExtractText() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(regionName))
                regionName = terrRow.PlaceNameRegion.ValueNullable?.Name.ExtractText() ?? string.Empty;
            if (regionIconId == 0 && terrRow.PlaceNameRegionIcon > 0)
                regionIconId = (uint)terrRow.PlaceNameRegionIcon;
            if (exVersionId == 0 && terrRow.ExVersion.RowId > 0)
                exVersionId = terrRow.ExVersion.RowId;
        }

        if (string.IsNullOrWhiteSpace(districtName))
            districtName = GuessHousingDistrict(aetheryteId);

        string displayName;
        if (houseKind != AetheryteHouseKind.None)
        {
            string loc = !string.IsNullOrWhiteSpace(districtName) ? districtName : placeName;
            string wp = (ward > 0 && plot > 0) ? $" W{ward} P{plot}" : (ward > 0 ? $" W{ward}" : string.Empty);
            displayName = houseKind switch
            {
                AetheryteHouseKind.PrivateHouse => $"Private House · {loc}{wp}",
                AetheryteHouseKind.FcHouse      => $"FC House · {loc}{wp}",
                AetheryteHouseKind.Apartment    => $"Apartment · {loc}{(ward > 0 ? $" W{ward}" : string.Empty)}",
                AetheryteHouseKind.SharedHouse  => $"Shared House · {loc}{wp}",
                _ => loc,
            };
        }
        else
        {
            displayName = !string.IsNullOrWhiteSpace(placeName)
                ? placeName
                : (!string.IsNullOrWhiteSpace(districtName) ? districtName : $"Aetheryte #{aetheryteId}");
        }

        var snap = new AetheryteSnapshot(
            aetheryteId,
            subIndex,
            displayName,
            zoneName,
            regionName,
            regionIconId,
            exVersionId,
            gilCost,
            isFavourite,
            isFree,
            houseKind,
            ward,
            plot,
            isMainCity);

        ulong key = MakeAetheryteKey(aetheryteId, subIndex);
        if (_aetheryteMap.TryAdd(key, snap))
            _sortedAetherytes.Add(snap);
    }

    private static string GuessHousingDistrict(uint aetheryteId) => aetheryteId switch
    {
        56 or 59   => "Mist",
        57 or 60   => "The Lavender Beds",
        58 or 61   => "The Goblet",
        96 or 97   => "Shirogane",
        164 or 165 => "Empyreum",
        _ => "Residential District",
    };

    public IReadOnlyList<AetheryteSnapshot> GetUnlockedAetherytes(bool forceRefresh = false)
    {
        RefreshAetherytes(forceRefresh);
        return _sortedAetherytes;
    }

    public bool TryGetAetheryte(uint aetheryteId, byte subIndex, out AetheryteSnapshot snapshot)
    {
        return _aetheryteMap.TryGetValue(MakeAetheryteKey(aetheryteId, subIndex), out snapshot);
    }

    /// <summary>
    /// Casts native Teleport to the specified unlocked Aetheryte/Estate on the main framework tick.
    /// </summary>
    public void ExecuteTeleport(uint aetheryteId, byte subIndex, string label)
    {
        if (aetheryteId == 0)
            return;

        _ = _framework.RunOnTick(() =>
        {
            try
            {
                if (!_clientState.IsLoggedIn)
                    return;

                if (_clientState.IsGPosing)
                {
                    _chatGui.PrintError("[QuickWheel] Cannot teleport while inside GPose.");
                    return;
                }

                if (_condition[ConditionFlag.InCombat])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot teleport while in combat.");
                    return;
                }

                if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51] ||
                    _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot teleport during area transitions or cutscenes.");
                    return;
                }

                if (_condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot teleport while inside a duty.");
                    return;
                }

                if (!TryTeleportViaTelepoUnsafe(aetheryteId, subIndex, out bool foundInList))
                {
                    if (!foundInList)
                        _chatGui.PrintError($"[QuickWheel] Aetheryte \"{label}\" is not unlocked on this character.");
                    else
                        _chatGui.PrintError($"[QuickWheel] Failed to start teleport to \"{label}\".");
                }
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "QuickWheel: Failed to cast Teleport to {Id}:{Sub}.", aetheryteId, subIndex);
                _chatGui.PrintError($"[QuickWheel] Teleport error: {ex.Message}");
            }
        });
    }

    private static unsafe bool TryTeleportViaTelepoUnsafe(uint aetheryteId, byte subIndex, out bool foundInList)
    {
        foundInList = false;
        var telepo = Telepo.Instance();
        if (telepo == null)
            return false;

        telepo->UpdateAetheryteList();
        var list = telepo->TeleportList;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].AetheryteId == aetheryteId && list[i].SubIndex == subIndex)
            {
                foundInList = true;
                break;
            }
        }

        if (!foundInList)
            return false;

        return telepo->Teleport(aetheryteId, subIndex);
    }

    public IReadOnlyList<FriendSnapshot> GetFriends(bool requestIfEmpty = false)
    {
        _sortedFriends.Clear();
        if (!_clientState.IsLoggedIn)
            return _sortedFriends;

        try
        {
            PopulateFriendsUnsafe(requestIfEmpty);
            _sortedFriends.Sort((a, b) =>
            {
                int srvCmp = a.IsOtherServer.CompareTo(b.IsOtherServer);
                if (srvCmp != 0) return srvCmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Failed to enumerate friend list.");
        }

        return _sortedFriends;
    }

    private unsafe void PopulateFriendsUnsafe(bool requestIfEmpty)
    {
        var proxy = InfoProxyFriendList.Instance();
        if (proxy == null)
            return;

        uint count = proxy->GetEntryCount();
        if (count == 0 && requestIfEmpty)
        {
            proxy->RequestData();
            count = proxy->GetEntryCount();
        }

        for (uint i = 0; i < count; i++)
        {
            var entry = proxy->GetEntry(i);
            if (entry == null || entry->ContentId == 0 || entry->WaitingForFriendListApproval)
                continue;

            string name = entry->NameString;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            string fcTag = entry->FCTagString;
            uint homeWorld = entry->HomeWorld;
            string homeWorldName = GetWorldName(homeWorld);
            _sortedFriends.Add(new FriendSnapshot(entry->ContentId, name, fcTag, entry->IsOtherServer, homeWorld, homeWorldName));
        }
    }

    public static bool TryParseFriendContentId(string target, out ulong contentId)
    {
        contentId = 0;
        if (string.IsNullOrWhiteSpace(target))
            return false;

        string trimmed = target.Trim();
        int sep = trimmed.IndexOf('|');
        string idPart = sep > 0 ? trimmed[..sep].Trim() : trimmed;
        return ulong.TryParse(idPart, out contentId) && contentId != 0;
    }

    public static string ExtractFriendDisplayName(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            return string.Empty;
        int sep = target.IndexOf('|');
        return sep > 0 && sep + 1 < target.Length ? target[(sep + 1)..].Trim() : target.Trim();
    }

    /// <summary>
    /// Opens FFXIV's native Estate Teleportation dialog directly for the specified friend's ContentId.
    /// </summary>
    public void ExecuteFriendEstateTeleport(ulong contentId, string label)
    {
        if (contentId == 0)
            return;

        _ = _framework.RunOnTick(() =>
        {
            try
            {
                if (!_clientState.IsLoggedIn)
                    return;

                if (_clientState.IsGPosing)
                {
                    _chatGui.PrintError("[QuickWheel] Cannot open Friend Estate Teleportation while inside GPose.");
                    return;
                }

                if (_condition[ConditionFlag.InCombat])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot teleport while in combat.");
                    return;
                }

                if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51] ||
                    _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot teleport during area transitions or cutscenes.");
                    return;
                }

                if (_condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot teleport while inside a duty.");
                    return;
                }

                if (!OpenFriendEstateUnsafe(contentId))
                    _chatGui.PrintError($"[QuickWheel] Failed to open Estate Teleportation for \"{label}\".");
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "QuickWheel: Failed to open friend estate teleportation for {Id}.", contentId);
                _chatGui.PrintError($"[QuickWheel] Error opening friend estate: {ex.Message}");
            }
        });
    }

    private static unsafe bool OpenFriendEstateUnsafe(ulong contentId)
    {
        var agent = AgentFriendlist.Instance();
        if (agent == null)
            return false;

        agent->OpenFriendEstateTeleportation(contentId);
        return true;
    }

    /// <summary>
    /// Returns true when the player is actively typing in FFXIV's native chat box or any game text input field.
    /// </summary>
    public unsafe bool IsGameTextInputActive()
    {
        try
        {
            if (!_clientState.IsLoggedIn)
                return false;

            var atk = RaptureAtkModule.Instance();
            return atk != null && atk->IsTextInputActive();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Executes a native FFXIV game command (e.g., /gpose, /visor, /cpose, /hud, /sit)
    /// safely on the main framework tick via UIModule.ProcessChatBoxEntry.
    /// </summary>
    public void ExecuteGameCommand(string rawCommand)
    {
        string sanitized = SanitizeCommand(rawCommand);
        if (string.IsNullOrEmpty(sanitized))
            return;

        _ = _framework.RunOnTick(() =>
        {
            try
            {
                if (!_clientState.IsLoggedIn)
                    return;

                ExecuteGameCommandUnsafe(sanitized);
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "QuickWheel: Failed to execute native game command '{Cmd}'.", sanitized);
            }
        });
    }

    /// <summary>
    /// Plays a subtle native FFXIV UI sound effect if enabled in both QuickWheel and Dalamud settings.
    /// </summary>
    public void PlayUiSound(uint soundId, bool userEnabled)
    {
        if (!userEnabled || !_pluginInterface.UiBuilder.PluginUISoundEffectsEnabled || !_clientState.IsLoggedIn)
            return;

        try
        {
            PlayUiSoundUnsafe(soundId);
        }
        catch
        {
            // Optional audio feedback should never interrupt interaction
        }
    }

    private static unsafe void ExecuteGameCommandUnsafe(string command)
    {
        var uiModule = UIModule.Instance();
        if (uiModule == null)
            return;

        Utf8String* utf8 = Utf8String.FromString(command);
        if (utf8 == null)
            return;

        try
        {
            uiModule->ProcessChatBoxEntry(utf8, nint.Zero, false);
        }
        finally
        {
            utf8->Dtor(true);
        }
    }

    private static unsafe void PlayUiSoundUnsafe(uint soundId)
    {
        UIGlobals.PlaySoundEffect(soundId);
    }

    /// <summary>
    /// Reads the player's saved FFXIV Gearsets from RaptureGearsetModule and groups them by Role
    /// (Tank, Healer, Melee, Phys Ranged, Magic Ranged, Crafter, Gatherer). Cached for 1s to avoid per-frame allocations.
    /// </summary>
    public IReadOnlyList<TeleportRegionGroup> GetGearsetRoleGroups(bool forceRefresh = false)
    {
        if (!_clientState.IsLoggedIn)
        {
            _gearsetRoleGroups.Clear();
            return _gearsetRoleGroups;
        }

        var now = DateTime.UtcNow;
        if (!forceRefresh && _gearsetRoleGroups.Count > 0 && (now - _lastGearsetRefreshUtc).TotalSeconds < 1.0)
            return _gearsetRoleGroups;

        _lastGearsetRefreshUtc = now;
        _gearsetRoleGroups.Clear();

        var rawGearsets = new List<GearsetSnapshot>(24);
        try
        {
            PopulateGearsetsUnsafe(rawGearsets);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Failed to read RaptureGearsetModule.");
            return _gearsetRoleGroups;
        }

        if (rawGearsets.Count == 0)
            return _gearsetRoleGroups;

        (string Key, string Label, uint RoleIcon, int FaFallback)[] roleDefs =
        [
            ("Tank",    "Tank",       62581u, 0xF132),
            ("Healer",  "Healer",     62582u, 0xF0FE),
            ("Melee",   "Melee DPS",  62584u, 0xF0E7),
            ("Ranged",  "Phys Ranged",62586u, 0xF05B),
            ("Caster",  "Caster DPS", 62587u, 0xF0D0),
            ("Crafter", "Crafter",    62588u, 0xF0AD),
            ("Gatherer","Gatherer",   62589u, 0xF06C),
        ];

        foreach (var (key, label, roleIcon, faFallback) in roleDefs)
        {
            var list = rawGearsets
                .Where(g => g.RoleKey == key)
                .OrderByDescending(g => g.ItemLevel)
                .ThenBy(g => g.Id)
                .ToList();

            if (list.Count == 0)
                continue;

            _gearsetRoleGroups.Add(new TeleportRegionGroup
            {
                Name = label,
                IconId = roleIcon,
                FontAwesomeIcon = faFallback,
                IsGearsetRole = true,
                Gearsets = list,
            });
        }

        return _gearsetRoleGroups;
    }

    private unsafe void PopulateGearsetsUnsafe(List<GearsetSnapshot> output)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return;

        var jobSheet = _dataManager.GetExcelSheet<ClassJob>();
        int currentIdx = module->CurrentGearsetIndex;

        for (int i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i))
                continue;

            var gs = module->GetGearset(i);
            if (gs == null || gs->ClassJob == 0)
                continue;

            uint jobId = gs->ClassJob;
            string abbrev = $"J{jobId}";
            string roleKey = ClassifyJobRole(jobId, jobSheet, out abbrev);
            string name = gs->NameString;
            if (string.IsNullOrWhiteSpace(name))
                name = abbrev;

            uint jobIcon = 62100u + jobId;
            output.Add(new GearsetSnapshot(
                gs->Id,
                name.Trim(),
                jobId,
                abbrev,
                roleKey,
                jobIcon,
                gs->ItemLevel,
                i == currentIdx));
        }
    }

    private static string ClassifyJobRole(uint jobId, Lumina.Excel.ExcelSheet<ClassJob>? jobSheet, out string abbrev)
    {
        abbrev = $"J{jobId}";
        byte role = 0;
        if (jobSheet != null && jobSheet.TryGetRow(jobId, out var row))
        {
            string a = row.Abbreviation.ExtractText();
            if (!string.IsNullOrWhiteSpace(a))
                abbrev = a;
            role = row.Role;
        }

        // Crafters (CRP..CUL: 8..15) and Gatherers (MIN..FSH: 16..18)
        if (jobId is >= 8 and <= 15) return "Crafter";
        if (jobId is >= 16 and <= 18) return "Gatherer";

        if (role == 1) return "Tank";
        if (role == 4) return "Healer";
        if (role == 2) return "Melee";

        // Split Role 3 (Ranged DPS) into Physical Ranged vs Magical Ranged (Caster)
        if (jobId is 5 or 23 or 31 or 38) // ARC, BRD, MCH, DNC
            return "Ranged";

        return "Caster";
    }

    /// <summary>
    /// Equips the specified FFXIV Gearset natively via RaptureGearsetModule with combat/GPose guards.
    /// </summary>
    public void ExecuteEquipGearset(byte gearsetId, string label)
    {
        _ = _framework.RunOnTick(() =>
        {
            try
            {
                if (!_clientState.IsLoggedIn)
                    return;

                if (_clientState.IsGPosing)
                {
                    _chatGui.PrintError("[QuickWheel] Cannot switch gearsets while inside GPose.");
                    return;
                }

                if (_condition[ConditionFlag.InCombat])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot switch gearsets while in combat.");
                    return;
                }

                if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51] ||
                    _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene])
                {
                    _chatGui.PrintError("[QuickWheel] Cannot switch gearsets during area transitions or cutscenes.");
                    return;
                }

                if (!EquipGearsetUnsafe(gearsetId))
                    _chatGui.PrintError($"[QuickWheel] Failed to equip gearset \"{label}\".");
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "QuickWheel: Failed to equip gearset {Id}.", gearsetId);
                _chatGui.PrintError($"[QuickWheel] Error switching gearset: {ex.Message}");
            }
        });
    }

    private static unsafe bool EquipGearsetUnsafe(byte gearsetId)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null || !module->IsValidGearset(gearsetId))
            return false;

        return module->EquipGearset(gearsetId) == 0;
    }

    /// <summary>
    /// Lazy-loaded visual picker catalog for Emotes, Mounts, Minions, and Fashion Accessories
    /// with live unlock filtering via FFXIV UIState (cached for 2s to eliminate per-frame allocations).
    /// </summary>
    public IReadOnlyList<CollectibleSnapshot> GetCollectibles(CollectibleKind kind, bool unlockedOnly, bool forceRefresh = false)
    {
        if (!_collectibleRawCache.TryGetValue(kind, out var raw))
        {
            raw = BuildCollectibleCatalog(kind);
            _collectibleRawCache[kind] = raw;
        }

        if (!_clientState.IsLoggedIn)
            return raw;

        var key = (kind, unlockedOnly);
        var now = DateTime.UtcNow;
        if (!forceRefresh && _collectibleFilteredCache.TryGetValue(key, out var cached) && (now - cached.Utc).TotalSeconds < 2.0)
            return cached.Items;

        var result = new List<CollectibleSnapshot>(raw.Count);
        foreach (var item in raw)
        {
            bool unlocked = IsCollectibleUnlockedUnsafe(kind, item.RowId);
            if (unlockedOnly && !unlocked)
                continue;
            result.Add(item with { IsUnlocked = unlocked });
        }

        _collectibleFilteredCache[key] = (now, result);
        return result;
    }

    private List<CollectibleSnapshot> BuildCollectibleCatalog(CollectibleKind kind)
    {
        var list = new List<CollectibleSnapshot>(256);
        try
        {
            switch (kind)
            {
                case CollectibleKind.Emote:
                {
                    var sheet = _dataManager.GetExcelSheet<Emote>();
                    if (sheet == null) break;
                    foreach (var row in sheet)
                    {
                        if (row.RowId == 0 || row.Icon == 0) continue;
                        string name = row.Name.ExtractText();
                        string cmd = row.TextCommand.ValueNullable?.Command.ExtractText() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(cmd)) continue;
                        list.Add(new CollectibleSnapshot(row.RowId, name, cmd, row.Icon, false));
                    }
                    break;
                }
                case CollectibleKind.Mount:
                {
                    var sheet = _dataManager.GetExcelSheet<Mount>();
                    if (sheet == null) break;
                    foreach (var row in sheet)
                    {
                        if (row.RowId == 0 || row.Icon == 0) continue;
                        string name = CapitalizeFirst(row.Singular.ExtractText());
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        list.Add(new CollectibleSnapshot(row.RowId, name, $"/mount \"{name}\"", row.Icon, false));
                    }
                    break;
                }
                case CollectibleKind.Minion:
                {
                    var sheet = _dataManager.GetExcelSheet<Companion>();
                    if (sheet == null) break;
                    foreach (var row in sheet)
                    {
                        if (row.RowId == 0 || row.Icon == 0) continue;
                        string name = CapitalizeFirst(row.Singular.ExtractText());
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        list.Add(new CollectibleSnapshot(row.RowId, name, $"/minion \"{name}\"", row.Icon, false));
                    }
                    break;
                }
                case CollectibleKind.Fashion:
                {
                    var sheet = _dataManager.GetExcelSheet<Ornament>();
                    if (sheet == null) break;
                    foreach (var row in sheet)
                    {
                        if (row.RowId == 0 || row.Icon == 0) continue;
                        string name = CapitalizeFirst(row.Singular.ExtractText());
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        list.Add(new CollectibleSnapshot(row.RowId, name, $"/fashion \"{name}\"", row.Icon, false));
                    }
                    break;
                }
            }

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Failed to build collectible catalog for {Kind}.", kind);
        }

        return list;
    }

    private unsafe bool IsCollectibleUnlockedUnsafe(CollectibleKind kind, uint rowId)
    {
        try
        {
            var uiState = UIState.Instance();
            var playerState = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();

            return kind switch
            {
                CollectibleKind.Emote   => uiState == null || IsEmoteUnlocked(uiState, rowId),
                CollectibleKind.Mount   => playerState == null || playerState->IsMountUnlocked(rowId),
                CollectibleKind.Minion  => uiState == null || uiState->IsCompanionUnlocked(rowId),
                CollectibleKind.Fashion => playerState == null || playerState->IsOrnamentUnlocked(rowId),
                _ => true,
            };
        }
        catch
        {
            return true;
        }
    }

    private unsafe bool IsEmoteUnlocked(UIState* uiState, uint emoteId)
    {
        var sheet = _dataManager.GetExcelSheet<Emote>();
        if (sheet == null || !sheet.TryGetRow(emoteId, out var row))
            return false;

        uint unlockLink = row.UnlockLink;
        if (unlockLink == 0)
            return true;

        return uiState->IsUnlockLinkUnlockedOrQuestCompleted(unlockLink);
    }

    private static string CapitalizeFirst(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        string t = text.Trim();
        return char.IsUpper(t[0]) ? t : char.ToUpperInvariant(t[0]) + t[1..];
    }

    private static string SanitizeCommand(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        string clean = raw.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        if (clean.Length == 0)
            return string.Empty;

        if (!clean.StartsWith('/'))
            clean = "/" + clean;

        while (Encoding.UTF8.GetByteCount(clean) > 480 && clean.Length > 1)
            clean = clean[..^1];

        return clean;
    }
}
