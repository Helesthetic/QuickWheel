using System.Text;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace QuickWheel.Core;

/// <summary>
/// Safe wrapper around FFXIV native UI services:
/// - Executing native FFXIV game commands (/gpose, /visor, /cpose, /hud, emotes)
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
    private readonly IFramework _framework;
    private readonly IPluginLog _log;

    public GameBridge(
        IDalamudPluginInterface pluginInterface,
        IClientState clientState,
        IFramework framework,
        IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _clientState = clientState;
        _framework = framework;
        _log = log;
    }

    /// <summary>
    /// Returns true when the player is actively typing in FFXIV's native chat box or any game text input field.
    /// Safe O(1) read; falls back to false if pointer is unavailable.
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
            // Never disrupt wheel interaction over optional audio feedback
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

        // Enforce FFXIV chat box UTF-8 byte safety limit (< 500 bytes)
        while (Encoding.UTF8.GetByteCount(clean) > 480 && clean.Length > 1)
            clean = clean[..^1];

        return clean;
    }
}
