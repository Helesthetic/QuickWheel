using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace QuickWheel.Core;

public readonly record struct AetheryteSnapshot(
    uint AetheryteId,
    byte SubIndex,
    string DisplayName,
    string ZoneName,
    uint GilCost,
    bool IsFavourite,
    bool IsHousing,
    bool IsApartment,
    bool IsSharedHouse,
    byte Ward,
    byte Plot)
{
    public string TargetKey => $"{AetheryteId}:{SubIndex}";
    public string CostText => GilCost == 0 ? "Free" : $"{GilCost} Gil";
}

/// <summary>
/// Safe wrapper around FFXIV native UI & game services:
/// - Executing native FFXIV game commands (/gpose, /visor, /cpose, /hud, emotes)
/// - Native Auto Teleport via IAetheryteList & Telepo.Instance()->Teleport(...)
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
    private readonly ICondition _condition;
    private readonly IAetheryteList _aetheryteList;
    private readonly IFramework _framework;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;

    private readonly Dictionary<ulong, AetheryteSnapshot> _aetheryteMap = [];
    private readonly List<AetheryteSnapshot> _sortedAetherytes = [];
    private DateTime _lastAetheryteRefreshUtc = DateTime.MinValue;

    public GameBridge(
        IDalamudPluginInterface pluginInterface,
        IClientState clientState,
        ICondition condition,
        IAetheryteList aetheryteList,
        IFramework framework,
        IChatGui chatGui,
        IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _clientState = clientState;
        _condition = condition;
        _aetheryteList = aetheryteList;
        _framework = framework;
        _chatGui = chatGui;
        _log = log;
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

    public void RefreshAetherytes(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _lastAetheryteRefreshUtc).TotalSeconds < 2.0)
            return;

        _lastAetheryteRefreshUtc = now;
        _aetheryteMap.Clear();
        _sortedAetherytes.Clear();

        if (!_clientState.IsLoggedIn)
            return;

        try
        {
            foreach (var entry in _aetheryteList)
            {
                if (entry.AetheryteId == 0)
                    continue;

                var aethRow = entry.AetheryteData.ValueNullable;
                string placeName = aethRow?.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
                string zoneName = aethRow?.Territory.ValueNullable?.PlaceNameZone.ValueNullable?.Name.ExtractText() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(placeName))
                    placeName = $"Aetheryte #{entry.AetheryteId}";

                bool isHousing = entry.IsApartment || entry.IsSharedHouse || entry.Ward > 0;
                string displayName;
                if (entry.IsApartment)
                    displayName = entry.Ward > 0 ? $"Apartment · {placeName} W{entry.Ward}" : $"Apartment · {placeName}";
                else if (entry.IsSharedHouse)
                    displayName = $"Shared House · {placeName} W{entry.Ward} P{entry.Plot}";
                else if (entry.Ward > 0 && entry.Plot > 0)
                    displayName = $"Estate · {placeName} W{entry.Ward} P{entry.Plot}";
                else
                    displayName = placeName;

                var snap = new AetheryteSnapshot(
                    entry.AetheryteId,
                    entry.SubIndex,
                    displayName,
                    zoneName,
                    entry.GilCost,
                    entry.IsFavourite,
                    isHousing,
                    entry.IsApartment,
                    entry.IsSharedHouse,
                    entry.Ward,
                    entry.Plot);

                ulong key = MakeAetheryteKey(entry.AetheryteId, entry.SubIndex);
                if (_aetheryteMap.TryAdd(key, snap))
                    _sortedAetherytes.Add(snap);
            }

            // Sort: Housing first, then Favorites, then Free, then Alphabetical
            _sortedAetherytes.Sort((a, b) =>
            {
                int houseCmp = b.IsHousing.CompareTo(a.IsHousing);
                if (houseCmp != 0) return houseCmp;
                int favCmp = b.IsFavourite.CompareTo(a.IsFavourite);
                if (favCmp != 0) return favCmp;
                int freeCmp = (b.GilCost == 0).CompareTo(a.GilCost == 0);
                if (freeCmp != 0) return freeCmp;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Failed to enumerate unlocked Aetherytes.");
        }
    }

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
    /// Casts native Teleport to the specified unlocked Aetheryte on the main framework tick.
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
                    _chatGui.PrintError("[QuickWheel] Tidak bisa Teleport saat sedang berada di dalam GPose.");
                    return;
                }

                if (_condition[ConditionFlag.InCombat])
                {
                    _chatGui.PrintError("[QuickWheel] Tidak bisa Teleport saat sedang dalam pertarungan (In Combat).");
                    return;
                }

                if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51] ||
                    _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene])
                {
                    _chatGui.PrintError("[QuickWheel] Tidak bisa Teleport saat sedang transisi area / cutscene.");
                    return;
                }

                if (_condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56])
                {
                    _chatGui.PrintError("[QuickWheel] Tidak bisa Teleport saat berada di dalam Duty.");
                    return;
                }

                bool unlocked = false;
                foreach (var entry in _aetheryteList)
                {
                    if (entry.AetheryteId == aetheryteId && entry.SubIndex == subIndex)
                    {
                        unlocked = true;
                        break;
                    }
                }

                if (!unlocked)
                {
                    _chatGui.PrintError($"[QuickWheel] Aetheryte \"{label}\" belum terbuka pada karakter ini.");
                    return;
                }

                if (!ExecuteTeleportUnsafe(aetheryteId, subIndex))
                    _chatGui.PrintError($"[QuickWheel] Gagal memulai Teleport ke \"{label}\".");
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "QuickWheel: Failed to cast Teleport to {Id}:{Sub}.", aetheryteId, subIndex);
                _chatGui.PrintError($"[QuickWheel] Error saat Teleport: {ex.Message}");
            }
        });
    }

    private static unsafe bool ExecuteTeleportUnsafe(uint aetheryteId, byte subIndex)
    {
        var telepo = Telepo.Instance();
        if (telepo == null)
            return false;

        return telepo->Teleport(aetheryteId, subIndex);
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
