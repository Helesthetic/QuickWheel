using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace QuickWheel.Core;

public readonly record struct PluginSnapshot(
    string InternalName,
    string Name,
    bool IsLoaded,
    bool HasMainUi,
    bool HasConfigUi);

public readonly record struct CommandSnapshot(
    string Command,
    string HelpMessage);

public sealed class PluginInvoker
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly ITextureProvider _textureProvider;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;
    private readonly GameBridge _gameBridge;
    private readonly FriendEstateBridge _friendBridge;

    private readonly Dictionary<string, PluginSnapshot> _pluginCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, ISharedImmediateTexture> _gameIconCache = [];
    private readonly List<PluginSnapshot> _sortedPlugins = [];
    private readonly List<CommandSnapshot> _sortedCommands = [];
    private DateTime _lastRefreshUtc = DateTime.MinValue;

    public GameBridge GameBridge => _gameBridge;
    public FriendEstateBridge FriendBridge => _friendBridge;

    public PluginInvoker(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        ITextureProvider textureProvider,
        IChatGui chatGui,
        IPluginLog log,
        GameBridge gameBridge,
        FriendEstateBridge friendBridge)
    {
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _textureProvider = textureProvider;
        _chatGui = chatGui;
        _log = log;
        _gameBridge = gameBridge;
        _friendBridge = friendBridge;
        RefreshCache(force: true);
    }

    public void RefreshCache(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _lastRefreshUtc).TotalSeconds < 1.5)
            return;

        _lastRefreshUtc = now;
        _pluginCache.Clear();
        _sortedPlugins.Clear();
        _gameBridge.RefreshAetherytes(force);

        try
        {
            foreach (var p in _pluginInterface.InstalledPlugins)
            {
                if (string.IsNullOrWhiteSpace(p.InternalName))
                    continue;

                var snap = new PluginSnapshot(
                    p.InternalName,
                    string.IsNullOrWhiteSpace(p.Name) ? p.InternalName : p.Name,
                    p.IsLoaded,
                    p.HasMainUi,
                    p.HasConfigUi);

                _pluginCache[p.InternalName] = snap;
                _sortedPlugins.Add(snap);
            }

            _sortedPlugins.Sort((a, b) =>
            {
                int loadedCmp = b.IsLoaded.CompareTo(a.IsLoaded);
                if (loadedCmp != 0) return loadedCmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Failed to enumerate installed plugins.");
        }
    }

    public void RefreshCommands()
    {
        _sortedCommands.Clear();
        try
        {
            foreach (var kv in _commandManager.Commands)
                _sortedCommands.Add(new CommandSnapshot(kv.Key, kv.Value.HelpMessage ?? string.Empty));

            _sortedCommands.Sort((a, b) => string.Compare(a.Command, b.Command, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Failed to enumerate registered commands.");
        }
    }

    public IReadOnlyList<PluginSnapshot> GetInstalledPlugins()
    {
        RefreshCache();
        return _sortedPlugins;
    }

    public IReadOnlyList<CommandSnapshot> GetRegisteredCommands()
    {
        if (_sortedCommands.Count == 0)
            RefreshCommands();
        return _sortedCommands;
    }

    public bool TryGetPluginSnapshot(string internalName, out PluginSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(internalName))
        {
            snapshot = default;
            return false;
        }

        return _pluginCache.TryGetValue(internalName.Trim(), out snapshot);
    }

    /// <summary>
    /// Lazy-cached hi-res FFXIV game icon lookup. Safe & O(1) inside ImGui Draw.
    /// </summary>
    public bool TryGetGameIconWrap(uint iconId, out IDalamudTextureWrap? wrap)
    {
        wrap = null;
        if (iconId == 0)
            return false;

        try
        {
            if (!_gameIconCache.TryGetValue(iconId, out var shared))
            {
                shared = _textureProvider.GetFromGameIcon(new GameIconLookup(iconId, hiRes: true));
                _gameIconCache[iconId] = shared;
            }

            return shared.TryGetWrap(out wrap, out _) && wrap != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Fast O(1) availability check safe to call during ImGui Draw.
    /// </summary>
    public bool IsSlotAvailable(WheelSlot slot, WheelConfig config)
    {
        switch (slot.ActionType)
        {
            case WheelActionType.GameCommand:
                return !string.IsNullOrWhiteSpace(slot.Target);

            case WheelActionType.Teleport:
                return GameBridge.TryParseTeleportTarget(slot.Target, out uint aethId, out byte subIdx) &&
                       _gameBridge.TryGetAetheryte(aethId, subIdx, out _);

            case WheelActionType.FriendEstate:
                return GameBridge.TryParseFriendContentId(slot.Target, out _);

            case WheelActionType.MultiAction:
                return slot.ComboSteps.Count > 0 && slot.ComboSteps.Any(s => !string.IsNullOrWhiteSpace(s.Target));

            case WheelActionType.PluginMainUi:
            case WheelActionType.PluginConfigUi:
                if (string.IsNullOrWhiteSpace(slot.Target))
                    return false;
                if (_pluginCache.TryGetValue(slot.Target.Trim(), out var snap) && snap.IsLoaded)
                    return true;
                return !string.IsNullOrWhiteSpace(slot.FallbackCommand) && IsCommandRegistered(slot.FallbackCommand);

            case WheelActionType.SlashCommand:
                return !string.IsNullOrWhiteSpace(slot.Target) && IsCommandRegistered(slot.Target);

            case WheelActionType.SwitchPage:
                return !string.IsNullOrWhiteSpace(slot.Target) && FindPageIndex(config, slot.Target) >= 0;

            default:
                return false;
        }
    }

    public string GetSlotCenterSubtitle(WheelSlot slot)
    {
        return slot.ActionType switch
        {
            WheelActionType.PluginMainUi   => "Open UI",
            WheelActionType.PluginConfigUi => "Config",
            WheelActionType.SlashCommand   => slot.Target,
            WheelActionType.SwitchPage     => "Switch Ring",
            WheelActionType.GameCommand    => $"Game · {slot.Target}",
            WheelActionType.MultiAction    => $"Combo · {slot.ComboSteps.Count} steps",
            WheelActionType.Teleport       => FormatTeleportSubtitle(slot.Target),
            WheelActionType.FriendEstate   => "Friend Estate",
            _ => string.Empty,
        };
    }

    private string FormatTeleportSubtitle(string target)
    {
        if (GameBridge.TryParseTeleportTarget(target, out uint aethId, out byte subIdx) &&
            _gameBridge.TryGetAetheryte(aethId, subIdx, out var snap))
        {
            return $"Teleport · {snap.CostText}";
        }
        return "Teleport";
    }

    /// <summary>
    /// Executes the selected wheel slot. Returns true if the wheel should close afterward.
    /// </summary>
    public bool Execute(WheelSlot slot, WheelConfig config, Action<int> switchPageCallback)
    {
        try
        {
            switch (slot.ActionType)
            {
                case WheelActionType.SwitchPage:
                {
                    if (string.IsNullOrWhiteSpace(slot.Target))
                        return true;

                    int targetIdx = FindPageIndex(config, slot.Target);
                    if (targetIdx >= 0)
                    {
                        switchPageCallback(targetIdx);
                        return false; // Keep wheel open when switching rings
                    }

                    _chatGui.PrintError($"[QuickWheel] Ring \"{slot.Target}\" tidak ditemukan.");
                    return true;
                }

                case WheelActionType.PluginMainUi:
                    if (!string.IsNullOrWhiteSpace(slot.Target))
                        InvokePluginUi(slot.Target, slot.FallbackCommand, preferConfig: false);
                    return true;

                case WheelActionType.PluginConfigUi:
                    if (!string.IsNullOrWhiteSpace(slot.Target))
                        InvokePluginUi(slot.Target, slot.FallbackCommand, preferConfig: true);
                    return true;

                case WheelActionType.SlashCommand:
                    if (!string.IsNullOrWhiteSpace(slot.Target))
                        ExecuteSlashCommand(slot.Target, slot.Label);
                    return true;

                case WheelActionType.GameCommand:
                    if (!string.IsNullOrWhiteSpace(slot.Target))
                        _gameBridge.ExecuteGameCommand(slot.Target);
                    return true;

                case WheelActionType.Teleport:
                    if (GameBridge.TryParseTeleportTarget(slot.Target, out uint aethId, out byte subIdx))
                        _gameBridge.ExecuteTeleport(aethId, subIdx, slot.Label);
                    else
                        _chatGui.PrintError($"[QuickWheel] Target Teleport \"{slot.Label}\" belum dipilih.");
                    return true;

                case WheelActionType.FriendEstate:
                    if (GameBridge.TryParseFriendContentId(slot.Target, out ulong friendCid))
                        _gameBridge.ExecuteFriendEstateTeleport(friendCid, slot.Label);
                    else
                        _chatGui.PrintError($"[QuickWheel] Teman untuk \"{slot.Label}\" belum dipilih.");
                    return true;

                case WheelActionType.MultiAction:
                    ExecuteCombo(slot);
                    return true;

                default:
                    return true;
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "QuickWheel: Error executing slot '{Label}' ({Type}: {Target})",
                slot.Label, slot.ActionType, slot.Target);
            _chatGui.PrintError($"[QuickWheel] Gagal menjalankan \"{slot.Label}\": {ex.Message}");
            return true;
        }
    }

    private void ExecuteCombo(WheelSlot slot)
    {
        if (slot.ComboSteps.Count == 0)
        {
            _chatGui.PrintError($"[QuickWheel] Combo \"{slot.Label}\" belum memiliki langkah aksi.");
            return;
        }

        foreach (var step in slot.ComboSteps)
        {
            if (string.IsNullOrWhiteSpace(step.Target))
                continue;

            try
            {
                switch (step.ActionType)
                {
                    case WheelActionType.PluginMainUi:
                        InvokePluginUi(step.Target, step.FallbackCommand, preferConfig: false, quietMissing: true);
                        break;

                    case WheelActionType.PluginConfigUi:
                        InvokePluginUi(step.Target, step.FallbackCommand, preferConfig: true, quietMissing: true);
                        break;

                    case WheelActionType.SlashCommand:
                        TryRunSlashCommand(step.Target);
                        break;

                    case WheelActionType.GameCommand:
                        _gameBridge.ExecuteGameCommand(step.Target);
                        break;
                }
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "QuickWheel: Combo step failed ({Type}: {Target})", step.ActionType, step.Target);
            }
        }
    }

    private void InvokePluginUi(string rawTarget, string fallbackCommand, bool preferConfig, bool quietMissing = false)
    {
        string target = rawTarget.Trim();
        IExposedPlugin? matched = null;

        foreach (var p in _pluginInterface.InstalledPlugins)
        {
            if (string.Equals(p.InternalName, target, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Name, target, StringComparison.OrdinalIgnoreCase))
            {
                matched = p;
                break;
            }
        }

        if (matched is { IsLoaded: true })
        {
            if (preferConfig)
            {
                if (matched.HasConfigUi) { matched.OpenConfigUi(); return; }
                if (!string.IsNullOrWhiteSpace(fallbackCommand) && TryRunSlashCommand(fallbackCommand)) return;
                if (matched.HasMainUi) { matched.OpenMainUi(); return; }
            }
            else
            {
                if (matched.HasMainUi) { matched.OpenMainUi(); return; }
                if (!string.IsNullOrWhiteSpace(fallbackCommand) && TryRunSlashCommand(fallbackCommand)) return;
                if (matched.HasConfigUi) { matched.OpenConfigUi(); return; }
            }

            if (!quietMissing)
                _chatGui.PrintError($"[QuickWheel] Plugin \"{matched.Name}\" aktif tetapi tidak memiliki jendela UI maupun Fallback Command.");
            return;
        }

        if (!string.IsNullOrWhiteSpace(fallbackCommand) && TryRunSlashCommand(fallbackCommand))
            return;

        if (!quietMissing)
        {
            if (matched != null)
                _chatGui.PrintError($"[QuickWheel] Plugin \"{matched.Name}\" sedang tidak aktif (disabled).");
            else
                _chatGui.PrintError($"[QuickWheel] Plugin \"{target}\" belum terpasang.");
        }
    }

    private void ExecuteSlashCommand(string rawCommand, string label)
    {
        if (!TryRunSlashCommand(rawCommand))
            _chatGui.PrintError($"[QuickWheel] Command \"{rawCommand}\" ({label}) tidak ditemukan di Dalamud.");
    }

    private bool TryRunSlashCommand(string rawCommand)
    {
        string cmd = rawCommand.Trim();
        if (string.IsNullOrEmpty(cmd))
            return false;

        if (!cmd.StartsWith('/'))
            cmd = "/" + cmd;

        return _commandManager.ProcessCommand(cmd);
    }

    private bool IsCommandRegistered(string rawCommand)
    {
        string cmd = rawCommand.Trim();
        if (string.IsNullOrEmpty(cmd))
            return false;

        if (!cmd.StartsWith('/'))
            cmd = "/" + cmd;

        int space = cmd.IndexOf(' ');
        string baseCmd = space > 0 ? cmd[..space] : cmd;
        return _commandManager.Commands.ContainsKey(baseCmd);
    }

    public static int FindPageIndex(WheelConfig config, string pageNameOrIndex)
    {
        string trimmed = pageNameOrIndex.Trim();
        for (int i = 0; i < config.Pages.Count; i++)
        {
            if (string.Equals(config.Pages[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        if (int.TryParse(trimmed, out int idx) && idx >= 1 && idx <= config.Pages.Count)
            return idx - 1;

        return -1;
    }
}
