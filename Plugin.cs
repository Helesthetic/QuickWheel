using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using QuickWheel.Core;
using QuickWheel.UI;

namespace QuickWheel;

public sealed class Plugin : IDalamudPlugin
{
    private const string WheelCommand = "/wheel";
    private const string ConfigCommand = "/qwheel";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IAetheryteList AetheryteList { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly WheelConfig _config;
    private readonly GameBridge _gameBridge;
    private readonly FriendEstateBridge _friendBridge;
    private readonly PluginInvoker _invoker;
    private readonly HotkeyController _hotkeys;
    private readonly GamepadController _gamepad;
    private readonly WheelOverlay _overlay;
    private readonly SettingsWindow _settings;

    public Plugin()
    {
        _config = PluginInterface.GetPluginConfig() as WheelConfig ?? new WheelConfig();
        _config.EnsureDefaults();

        _gameBridge = new GameBridge(PluginInterface, ClientState, PlayerState, Condition, AetheryteList, DataManager, Framework, ChatGui, Log);
        _friendBridge = new FriendEstateBridge(ClientState, Condition, GameGui, Framework, ChatGui, Log, SaveConfig);
        _invoker = new PluginInvoker(PluginInterface, CommandManager, TextureProvider, ChatGui, Log, _gameBridge, _friendBridge);
        _hotkeys = new HotkeyController();
        _gamepad = new GamepadController();
        _overlay = new WheelOverlay(_invoker, PluginInterface.UiBuilder.IconFontHandle);
        _settings = new SettingsWindow(
            _config,
            _invoker,
            _hotkeys,
            _gamepad,
            PluginInterface.UiBuilder.IconFontHandle,
            SaveConfig,
            OpenWheelFromButton);

        CommandManager.AddHandler(WheelCommand, new CommandInfo(OnWheelCommand)
        {
            HelpMessage = "Toggle QuickWheel radial menu. Use '/wheel config' for settings or '/wheel <ring>' to open a specific ring.",
        });

        CommandManager.AddHandler(ConfigCommand, new CommandInfo(OnConfigCommand)
        {
            HelpMessage = "Open QuickWheel settings and ring editor.",
        });

        // Stay usable inside GPose while respecting Scroll Lock UI hide for clean screenshots
        PluginInterface.UiBuilder.DisableGposeUiHide = true;
        PluginInterface.UiBuilder.DisableUserUiHide = false;

        PluginInterface.UiBuilder.Draw += OnDraw;
        PluginInterface.UiBuilder.OpenMainUi += OnOpenSettings;
        PluginInterface.UiBuilder.OpenConfigUi += OnOpenSettings;
    }

    private void SaveConfig()
    {
        PluginInterface.SavePluginConfig(_config);
    }

    private void OnOpenSettings()
    {
        _settings.IsOpen = true;
    }

    private void OpenWheelFromButton()
    {
        _hotkeys.ResetHoldState();
        _overlay.Open(_config, ClientState.IsGPosing);
    }

    private void OnWheelCommand(string command, string args)
    {
        string trimmed = args.Trim();
        if (string.Equals(trimmed, "config", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "settings", StringComparison.OrdinalIgnoreCase))
        {
            _settings.IsOpen = !_settings.IsOpen;
            return;
        }

        if (!string.IsNullOrEmpty(trimmed))
        {
            int idx = PluginInvoker.FindPageIndex(_config, trimmed);
            if (idx >= 0)
            {
                _overlay.Open(_config, ClientState.IsGPosing, forcedPageIndex: idx);
                return;
            }
        }

        if (_overlay.IsOpen)
            _overlay.Close(_config, playCancelSound: true);
        else
            _overlay.Open(_config, ClientState.IsGPosing);
    }

    private void OnConfigCommand(string command, string args)
    {
        _settings.IsOpen = !_settings.IsOpen;
    }

    private void OnDraw()
    {
        nint gameHwnd = PluginInterface.UiBuilder.WindowHandlePtr;

        bool isGpose = ClientState.IsGPosing;
        bool inCutscene = !isGpose &&
                          _config.DisableInCutscene &&
                          (PluginInterface.UiBuilder.CutsceneActive ||
                           Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                           Condition[ConditionFlag.WatchingCutscene]);

        bool blockedByCombat = !isGpose && _config.DisableInCombat && Condition[ConditionFlag.InCombat];
        bool blockedByDuty   = !isGpose && _config.DisableInDuty &&
                               (Condition[ConditionFlag.BoundByDuty] || Condition[ConditionFlag.BoundByDuty56]);

        bool allowOpen = ClientState.IsLoggedIn && !inCutscene && !blockedByCombat && !blockedByDuty;
        bool isTextInput = ImGui.GetIO().WantTextInput ||
                           (_config.BlockWhenGameChatActive && _gameBridge.IsGameTextInputActive());

        var hkResult = _hotkeys.PollTrigger(_config, gameHwnd, _overlay.IsOpen, allowOpen, isTextInput, isGpose);
        switch (hkResult.Event)
        {
            case HotkeyEvent.OpenWheel:
                _gamepad.ResetHoldState();
                _overlay.Open(_config, isGpose, hkResult.TargetPageIndex, fromGamepad: false);
                break;

            case HotkeyEvent.ReleaseConfirm:
                _overlay.ConfirmAndClose(_config);
                break;

            case HotkeyEvent.CancelWheel:
                _overlay.Close(_config, playCancelSound: false);
                break;

            case HotkeyEvent.ToggleWheel:
                _gamepad.ResetHoldState();
                if (_overlay.IsOpen && (hkResult.TargetPageIndex < 0 || hkResult.TargetPageIndex == _overlay.CurrentPageIndex))
                    _overlay.Close(_config, playCancelSound: true);
                else
                    _overlay.Open(_config, isGpose, hkResult.TargetPageIndex, fromGamepad: false);
                break;
        }

        // Poll Gamepad / Controller (XInput + OEM/DirectInput fallback)
        var gpEvent = _gamepad.PollTrigger(_config, gameHwnd, _overlay.IsOpen, allowOpen, isTextInput, isGpose, out var gpInput);
        switch (gpEvent)
        {
            case HotkeyEvent.OpenWheel:
                _hotkeys.ResetHoldState();
                _overlay.Open(_config, isGpose, forcedPageIndex: -1, fromGamepad: true);
                break;

            case HotkeyEvent.ReleaseConfirm:
                _overlay.ConfirmAndClose(_config);
                break;

            case HotkeyEvent.CancelWheel:
                _overlay.Close(_config, playCancelSound: false);
                break;

            case HotkeyEvent.ToggleWheel:
                _hotkeys.ResetHoldState();
                if (_overlay.IsOpen)
                    _overlay.Close(_config, playCancelSound: true);
                else
                    _overlay.Open(_config, isGpose, forcedPageIndex: -1, fromGamepad: true);
                break;
        }

        _overlay.Draw(_config, PluginInterface.UiBuilder.ShouldUseReducedMotion, isGpose, SaveConfig, gpInput);
        _settings.Draw(gameHwnd);
    }

    public void Dispose()
    {
        _friendBridge.Dispose();
        PluginInterface.UiBuilder.Draw -= OnDraw;
        PluginInterface.UiBuilder.OpenMainUi -= OnOpenSettings;
        PluginInterface.UiBuilder.OpenConfigUi -= OnOpenSettings;
        CommandManager.RemoveHandler(WheelCommand);
        CommandManager.RemoveHandler(ConfigCommand);
    }
}
