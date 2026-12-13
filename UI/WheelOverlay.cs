using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using QuickWheel.Core;

namespace QuickWheel.UI;

/// <summary>
/// Ultra-lightweight O(1) Minimalist Dark Glass radial wheel renderer.
/// Supports native FFXIV Game Icons, FontAwesome icons, Icon/Label scaling,
/// subtle Flick Guide, Hover Auto-Switch sub-rings, and optional FFXIV UI sounds.
/// Zero draw calls and zero heap allocations when closed.
/// </summary>
public sealed class WheelOverlay
{
    private readonly PluginInvoker _invoker;
    private readonly IFontHandle _iconFont;

    private bool _isOpen;
    private bool _isIsolatedSession;
    private bool _isGamepadSession;
    private bool _gamepadAtlasInOuter;
    private float _gamepadAtlasLockTimer;
    private float _gamepadExecTimer;
    private Vector2 _center;
    private int _currentPageIndex;
    private int _hoveredIndex = -1;
    private int _prevHoveredIndex = -1;
    private float _openAnim;
    private float _hoverSwitchTimer;
    private float _hoverSwitchCooldown;
    private readonly float[] _hoverAnims = new float[16];

    // Concentric 2-Ring Teleport Atlas state
    private int _atlasSubPage;
    private int _atlasLockedRegionIdx = -1;
    private int _atlasFadingRegionIdx = -1;
    private int _atlasPendingRegionIdx = -1;
    private float _atlasPendingTimer;
    private float _atlasCollapseTimer;
    private bool _atlasPointerInOuter;
    private int _atlasHoveredAethIdx = -1;
    private int _atlasPrevHoveredAethIdx = -1;
    private float _atlasOuterAnim;
    private readonly float[] _atlasInnerHoverAnims = new float[16];
    private readonly float[] _atlasOuterHoverAnims = new float[16];
    private readonly List<TeleportRegionGroup> _atlasVisibleRegions = [];

    public const float AtlasOuterRingGap = 7f;
    public const float AtlasOuterRingWidth = 92f;

    public bool IsOpen => _isOpen;
    public int CurrentPageIndex => _currentPageIndex;

    /// <summary>
    /// Computes resolution/DPI scale so the wheel maintains identical physical proportions on 1080p, 1440p (2K),
    /// 2160p (4K), ultrawide displays, and GPose hotsampling without double-scaling Dalamud fonts.
    /// </summary>
    public static float GetResolutionScale(WheelConfig config)
    {
        if (!config.AutoScaleResolution)
            return 1f;

        var vp = ImGui.GetMainViewport();
        float heightScale = vp.Size.Y > 100f ? vp.Size.Y / 1080f : 1f;
        float dpiScale = MathF.Max(0.5f, ImGuiHelpers.GlobalScale);
        return Math.Clamp(MathF.Max(dpiScale, heightScale), 0.85f, 2.50f);
    }

    public WheelOverlay(PluginInvoker invoker, IFontHandle iconFont)
    {
        _invoker = invoker;
        _iconFont = iconFont;
    }

    public void Open(WheelConfig config, bool isGpose, int forcedPageIndex = -1, bool fromGamepad = false)
    {
        config.EnsureDefaults();
        _invoker.RefreshCache(force: true);
        _isIsolatedSession = forcedPageIndex >= 0;
        _isGamepadSession = fromGamepad;
        _gamepadAtlasInOuter = false;
        _gamepadAtlasLockTimer = 0f;
        _gamepadExecTimer = 0f;

        if (forcedPageIndex >= 0 && forcedPageIndex < config.Pages.Count)
            _currentPageIndex = forcedPageIndex;
        else if (config.AutoSwitchGposePage && isGpose && config.GposePageIndex >= 0 && config.GposePageIndex < config.Pages.Count && !config.Pages[config.GposePageIndex].DisableInGpose)
            _currentPageIndex = config.GposePageIndex;
        else if (config.RememberLastPage && config.ActivePageIndex >= 0 && config.ActivePageIndex < config.Pages.Count && (!isGpose || !config.Pages[config.ActivePageIndex].DisableInGpose))
            _currentPageIndex = config.ActivePageIndex;
        else
            _currentPageIndex = 0;

        if (isGpose && forcedPageIndex < 0 && _currentPageIndex < config.Pages.Count && config.Pages[_currentPageIndex].DisableInGpose)
        {
            int fallback = config.Pages.FindIndex(p => !p.DisableInGpose);
            if (fallback >= 0)
                _currentPageIndex = fallback;
        }

        var vp = ImGui.GetMainViewport();
        var activePage = GetActivePage(config);
        bool isAtlas = activePage is { IsAnyAtlas: true };
        float resScale = GetResolutionScale(config);
        float pad = isAtlas
            ? (config.OuterRadius + AtlasOuterRingGap + AtlasOuterRingWidth + 20f) * resScale
            : (config.OuterRadius + 24f) * resScale;
        Vector2 rawCenter = (fromGamepad || config.SpawnOrigin == WheelSpawnOrigin.ScreenCenter)
            ? vp.Pos + vp.Size * 0.5f
            : ImGui.GetMousePos();

        float halfW = MathF.Min(pad, vp.Size.X * 0.5f);
        float halfH = MathF.Min(pad, vp.Size.Y * 0.5f);
        _center = new Vector2(
            Math.Clamp(rawCenter.X, vp.Pos.X + halfW, vp.Pos.X + MathF.Max(halfW, vp.Size.X - halfW)),
            Math.Clamp(rawCenter.Y, vp.Pos.Y + halfH, vp.Pos.Y + MathF.Max(halfH, vp.Size.Y - halfH)));

        _hoveredIndex = -1;
        _prevHoveredIndex = -1;
        _hoverSwitchTimer = 0f;
        _hoverSwitchCooldown = 0.20f;
        _atlasLockedRegionIdx = -1;
        _atlasFadingRegionIdx = -1;
        _atlasPendingRegionIdx = -1;
        _atlasPendingTimer = 0f;
        _atlasCollapseTimer = 0f;
        _atlasPointerInOuter = false;
        _atlasHoveredAethIdx = -1;
        _atlasPrevHoveredAethIdx = -1;
        _atlasOuterAnim = 0f;
        Array.Clear(_hoverAnims);
        Array.Clear(_atlasInnerHoverAnims);
        Array.Clear(_atlasOuterHoverAnims);
        _openAnim = config.AnimationSpeed <= 0.01f ? 1f : 0.08f;
        _isOpen = true;
    }

    public void Close(WheelConfig? config = null, bool playCancelSound = false)
    {
        if (_isOpen && playCancelSound && config != null)
            _invoker.GameBridge.PlayUiSound(GameBridge.SoundCancel, config.EnableUiSounds);

        _isOpen = false;
        _isIsolatedSession = false;
        _isGamepadSession = false;
        _gamepadAtlasInOuter = false;
        _gamepadAtlasLockTimer = 0f;
        _gamepadExecTimer = 0f;
        _hoveredIndex = -1;
        _prevHoveredIndex = -1;
        _hoverSwitchTimer = 0f;
        _atlasLockedRegionIdx = -1;
        _atlasFadingRegionIdx = -1;
        _atlasPendingRegionIdx = -1;
        _atlasPendingTimer = 0f;
        _atlasCollapseTimer = 0f;
        _atlasPointerInOuter = false;
        _atlasHoveredAethIdx = -1;
        _atlasPrevHoveredAethIdx = -1;
    }

    public void SwitchPage(WheelConfig config, int newPageIndex, bool playSound = false)
    {
        if (config.Pages.Count == 0)
            return;

        int wrapped = ((newPageIndex % config.Pages.Count) + config.Pages.Count) % config.Pages.Count;
        _currentPageIndex = wrapped;
        config.ActivePageIndex = wrapped;
        _hoveredIndex = -1;
        _prevHoveredIndex = -1;
        _hoverSwitchTimer = 0f;
        _hoverSwitchCooldown = 0.42f; // Prevent accidental immediate bounce-back
        _atlasLockedRegionIdx = -1;
        _atlasFadingRegionIdx = -1;
        _atlasPendingRegionIdx = -1;
        _atlasPendingTimer = 0f;
        _atlasCollapseTimer = 0f;
        _atlasPointerInOuter = false;
        _atlasHoveredAethIdx = -1;
        _atlasPrevHoveredAethIdx = -1;
        _atlasOuterAnim = 0f;
        Array.Clear(_hoverAnims);
        Array.Clear(_atlasInnerHoverAnims);
        Array.Clear(_atlasOuterHoverAnims);
        if (config.AnimationSpeed > 0.01f)
            _openAnim = MathF.Min(_openAnim, 0.58f);

        // Re-clamp center if switching into an Atlas ring near screen edge
        if (config.Pages[wrapped].IsAnyAtlas)
        {
            var vp = ImGui.GetMainViewport();
            float resScale = GetResolutionScale(config);
            float pad = (config.OuterRadius + AtlasOuterRingGap + AtlasOuterRingWidth + 20f) * resScale;
            float halfW = MathF.Min(pad, vp.Size.X * 0.5f);
            float halfH = MathF.Min(pad, vp.Size.Y * 0.5f);
            _center = new Vector2(
                Math.Clamp(_center.X, vp.Pos.X + halfW, vp.Pos.X + MathF.Max(halfW, vp.Size.X - halfW)),
                Math.Clamp(_center.Y, vp.Pos.Y + halfH, vp.Pos.Y + MathF.Max(halfH, vp.Size.Y - halfH)));
        }

        if (playSound)
            _invoker.GameBridge.PlayUiSound(GameBridge.SoundSwitchRing, config.EnableUiSounds);
    }

    /// <summary>
    /// Called when the user releases the hold-to-open hotkey.
    /// Executes the hovered slice (or Outer Ring Aetheryte in Atlas mode) and closes the wheel.
    /// </summary>
    public void ConfirmAndClose(WheelConfig config)
    {
        if (!_isOpen)
            return;

        var page = GetActivePage(config);

        if (page is { IsAnyAtlas: true })
        {
            int regIdx = _atlasLockedRegionIdx;
            int itemIdx = _atlasHoveredAethIdx;
            AetheryteSnapshot? chosenAeth = null;
            GearsetSnapshot? chosenGearset = null;
            AtlasFriendEntry? chosenDetailOwner = null;
            CachedFriendEstate? chosenDetailEstate = null;
            bool chosenDetailNeedsScan = false;

            if (regIdx >= 0 && regIdx < _atlasVisibleRegions.Count && !_atlasVisibleRegions[regIdx].IsMuted)
            {
                var reg = _atlasVisibleRegions[regIdx];
                if (reg.IsFriendEstateDetail && reg.FriendOwner != null)
                {
                    if (reg.FriendOwner.CachedEstates.Count > 0)
                    {
                        if (itemIdx >= 0 && itemIdx < reg.FriendOwner.CachedEstates.Count)
                        {
                            chosenDetailOwner = reg.FriendOwner;
                            chosenDetailEstate = reg.FriendOwner.CachedEstates[itemIdx];
                        }
                    }
                    else if (itemIdx == 0)
                    {
                        chosenDetailOwner = reg.FriendOwner;
                        chosenDetailNeedsScan = true;
                    }
                }
                else if (reg.IsGearsetRole)
                {
                    if (itemIdx >= 0 && itemIdx < reg.Gearsets.Count)
                        chosenGearset = reg.Gearsets[itemIdx];
                }
                else if (itemIdx >= 0 && itemIdx < reg.Aetherytes.Count)
                {
                    chosenAeth = reg.Aetherytes[itemIdx];
                }
            }

            Close();

            if (chosenDetailOwner != null && chosenDetailEstate != null)
            {
                _invoker.GameBridge.PlayUiSound(GameBridge.SoundConfirm, config.EnableUiSounds);
                _invoker.FriendBridge.ExecuteFriendEstate(chosenDetailOwner, chosenDetailEstate);
            }
            else if (chosenDetailOwner != null && chosenDetailNeedsScan)
            {
                _invoker.GameBridge.PlayUiSound(GameBridge.SoundConfirm, config.EnableUiSounds);
                _invoker.FriendBridge.OpenAndObserveFriend(chosenDetailOwner);
            }
            else if (chosenGearset.HasValue)
            {
                _invoker.GameBridge.PlayUiSound(GameBridge.SoundConfirm, config.EnableUiSounds);
                _invoker.GameBridge.ExecuteEquipGearset(chosenGearset.Value.Id, chosenGearset.Value.Name);
            }
            else if (chosenAeth.HasValue)
            {
                _invoker.GameBridge.PlayUiSound(GameBridge.SoundConfirm, config.EnableUiSounds);
                _invoker.GameBridge.ExecuteTeleport(chosenAeth.Value.AetheryteId, chosenAeth.Value.SubIndex, chosenAeth.Value.DisplayName);
            }
            else
            {
                _invoker.GameBridge.PlayUiSound(GameBridge.SoundCancel, config.EnableUiSounds);
            }
            return;
        }

        int selected = _hoveredIndex;
        _isOpen = false;
        _isIsolatedSession = false;
        _isGamepadSession = false;
        _gamepadAtlasInOuter = false;
        _gamepadAtlasLockTimer = 0f;
        _gamepadExecTimer = 0f;
        _hoveredIndex = -1;
        _prevHoveredIndex = -1;
        _hoverSwitchTimer = 0f;

        if (page != null && selected >= 0 && selected < page.Slots.Count)
        {
            var slot = page.Slots[selected];
            uint snd = slot.ActionType == WheelActionType.SwitchPage
                ? GameBridge.SoundSwitchRing
                : GameBridge.SoundConfirm;
            _invoker.GameBridge.PlayUiSound(snd, config.EnableUiSounds);
            _invoker.Execute(slot, config, idx => SwitchPage(config, idx, playSound: false));
        }
        else
        {
            _invoker.GameBridge.PlayUiSound(GameBridge.SoundCancel, config.EnableUiSounds);
        }
    }

    public void Draw(WheelConfig config, bool reducedMotion, bool isGpose, Action saveConfig, GamepadFrameInput gpInput = default)
    {
        if (!_isOpen && _openAnim <= 0.001f)
            return;

        float dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0.001f, 0.05f);
        if (_hoverSwitchCooldown > 0f)
            _hoverSwitchCooldown = MathF.Max(0f, _hoverSwitchCooldown - dt);

        if (_isOpen)
        {
            if (reducedMotion || config.AnimationSpeed <= 0.01f)
                _openAnim = 1f;
            else
                _openAnim = MathF.Min(1f, _openAnim + dt * config.AnimationSpeed);
        }
        else
        {
            if (reducedMotion || config.AnimationSpeed <= 0.01f)
                _openAnim = 0f;
            else
                _openAnim = MathF.Max(0f, _openAnim - dt * config.AnimationSpeed * 1.12f);

            if (_openAnim <= 0.001f)
                return;
        }

        var page = GetActivePage(config);
        if (page == null)
        {
            _isOpen = false;
            return;
        }

        if (page.IsAnyAtlas)
        {
            DrawTeleportAtlasOverlay(config, page, dt, reducedMotion, isGpose, saveConfig, gpInput);
            return;
        }

        if (page.Slots.Count == 0)
        {
            _isOpen = false;
            return;
        }

        var io = ImGui.GetIO();
        float resScale = GetResolutionScale(config);
        Vector2 pointer = _isGamepadSession
            ? (gpInput.AimVector != Vector2.Zero ? _center + gpInput.AimVector * ((config.OuterRadius + 18f) * resScale) : _center)
            : io.MousePos;
        float hoverSwitchProgress = 0f;

        if (_isOpen)
        {
            // Cancel on ESC or Gamepad B
            if (ImGui.IsKeyPressed(ImGuiKey.Escape) || (_isGamepadSession && gpInput.CancelPressed))
            {
                Close(config, playCancelSound: true);
                return;
            }

            // Gamepad D-Pad Left / Right cycles pages
            if (_isGamepadSession && config.Pages.Count > 1 && !_isIsolatedSession)
            {
                if (gpInput.PagePrevPressed)
                {
                    SwitchPageStep(config, -1, isGpose, playSound: true);
                    saveConfig();
                    return;
                }
                if (gpInput.PageNextPressed)
                {
                    SwitchPageStep(config, +1, isGpose, playSound: true);
                    saveConfig();
                    return;
                }
            }

            // Compute polar hovered slice (O(1), infinite flick distance outside deadzone!)
            _hoveredIndex = _isGamepadSession
                ? (gpInput.AimVector != Vector2.Zero
                    ? HitTestSlice(_center, _center + gpInput.AimVector * 120f, 10f, page.Slots.Count)
                    : -1)
                : HitTestSlice(_center, pointer, config.InnerRadius * resScale * 0.88f, page.Slots.Count);

            // Gamepad A confirms hovered slice immediately (in Toggle or Hold mode)
            if (_isGamepadSession && gpInput.ConfirmPressed && _hoveredIndex >= 0 && _hoveredIndex < page.Slots.Count)
            {
                var slot = page.Slots[_hoveredIndex];
                uint snd = slot.ActionType == WheelActionType.SwitchPage
                    ? GameBridge.SoundSwitchRing
                    : GameBridge.SoundConfirm;
                _invoker.GameBridge.PlayUiSound(snd, config.EnableUiSounds);

                bool shouldClose = _invoker.Execute(slot, config, idx =>
                {
                    SwitchPage(config, idx, playSound: false);
                    saveConfig();
                });

                if (shouldClose)
                    Close();
                return;
            }

            if (_hoveredIndex != _prevHoveredIndex)
            {
                _hoverSwitchTimer = 0f;
                _gamepadExecTimer = 0f;
                if (_hoveredIndex >= 0)
                    _invoker.GameBridge.PlayUiSound(GameBridge.SoundHoverTick, config.EnableUiSounds);
                _prevHoveredIndex = _hoveredIndex;
            }

            // Hover Auto-Switch for SwitchPage slots (smooth sub-ring navigation while holding hotkey!)
            if (config.HoverAutoSwitchEnabled &&
                _hoverSwitchCooldown <= 0f &&
                _hoveredIndex >= 0 &&
                _hoveredIndex < page.Slots.Count &&
                page.Slots[_hoveredIndex].ActionType == WheelActionType.SwitchPage)
            {
                int targetIdx = PluginInvoker.FindPageIndex(config, page.Slots[_hoveredIndex].Target);
                if (targetIdx >= 0 && targetIdx != _currentPageIndex)
                {
                    float delaySec = Math.Clamp(config.HoverAutoSwitchDelayMs, 120, 800) / 1000f;
                    _hoverSwitchTimer += dt;
                    hoverSwitchProgress = Math.Clamp(_hoverSwitchTimer / delaySec, 0f, 1f);
                    if (_hoverSwitchTimer >= delaySec)
                    {
                        SwitchPage(config, targetIdx, playSound: true);
                        saveConfig();
                        page = GetActivePage(config);
                        if (page == null || page.Slots.Count == 0)
                            return;
                        hoverSwitchProgress = 0f;
                    }
                }
            }
            else if (_isGamepadSession &&
                     config.GamepadHoverAutoExecute &&
                     _hoverSwitchCooldown <= 0f &&
                     _hoveredIndex >= 0 &&
                     _hoveredIndex < page.Slots.Count)
            {
                _hoverSwitchTimer = 0f;
                float delaySec = Math.Clamp(config.GamepadHoverExecuteDelayMs, 250, 1000) / 1000f;
                _gamepadExecTimer += dt;
                hoverSwitchProgress = Math.Clamp(_gamepadExecTimer / delaySec, 0f, 1f);
                if (_gamepadExecTimer >= delaySec)
                {
                    var slot = page.Slots[_hoveredIndex];
                    uint snd = slot.ActionType == WheelActionType.SwitchPage
                        ? GameBridge.SoundSwitchRing
                        : GameBridge.SoundConfirm;
                    _invoker.GameBridge.PlayUiSound(snd, config.EnableUiSounds);
                    _gamepadExecTimer = 0f;

                    bool shouldClose = _invoker.Execute(slot, config, idx =>
                    {
                        SwitchPage(config, idx, playSound: false);
                        saveConfig();
                    });

                    if (shouldClose)
                        Close();
                    return;
                }
            }
            else
            {
                _hoverSwitchTimer = 0f;
                _gamepadExecTimer = 0f;
            }

            // Capture mouse clicks & scroll wheel over the wheel area
            float capRadius = (config.OuterRadius + 28f) * resScale;
            ImGui.SetNextWindowPos(_center - new Vector2(capRadius, capRadius), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(capRadius * 2f, capRadius * 2f), ImGuiCond.Always);

            const ImGuiWindowFlags capFlags =
                ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.NoResize |
                ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoScrollbar |
                ImGuiWindowFlags.NoScrollWithMouse |
                ImGuiWindowFlags.NoCollapse |
                ImGuiWindowFlags.NoBackground |
                ImGuiWindowFlags.NoSavedSettings |
                ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoNav |
                ImGuiWindowFlags.NoDocking;

            if (ImGui.Begin("##QuickWheelOverlayCapture", capFlags))
            {
                // Scroll wheel to cycle pages (disabled when opened via dedicated hotkey; skips rings disabled in GPose)
                if (config.AllowScrollPageSwitch && !_isIsolatedSession && config.Pages.Count > 1)
                {
                    float wheelDelta = io.MouseWheel;
                    if (wheelDelta > 0.1f)
                    {
                        SwitchPageStep(config, -1, isGpose, playSound: true);
                        saveConfig();
                    }
                    else if (wheelDelta < -0.1f)
                    {
                        SwitchPageStep(config, +1, isGpose, playSound: true);
                        saveConfig();
                    }
                }

                // Right click cancels
                if (config.CloseOnRightClick && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    Close(config, playCancelSound: true);
                    ImGui.End();
                    return;
                }

                // Left click executes in Toggle mode (or confirms/switches early in Hold mode)
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    if (_hoveredIndex >= 0 && _hoveredIndex < page.Slots.Count)
                    {
                        var clickedSlot = page.Slots[_hoveredIndex];
                        bool shouldClose = _invoker.Execute(
                            clickedSlot,
                            config,
                            idx =>
                            {
                                SwitchPage(config, idx, playSound: true);
                                saveConfig();
                            });

                        if (shouldClose)
                        {
                            _invoker.GameBridge.PlayUiSound(GameBridge.SoundConfirm, config.EnableUiSounds);
                            Close();
                            ImGui.End();
                            return;
                        }
                    }
                    else if (config.ActivationMode == WheelActivationMode.Toggle)
                    {
                        Close(config, playCancelSound: true);
                        ImGui.End();
                        return;
                    }
                }
            }
            ImGui.End();
        }

        // Smooth per-slice hover micro-animation
        int slotCount = Math.Min(page.Slots.Count, _hoverAnims.Length);
        float hoverRate = reducedMotion ? 100f : 18f;
        for (int i = 0; i < slotCount; i++)
        {
            float target = (i == _hoveredIndex) ? 1f : 0f;
            _hoverAnims[i] = Math.Clamp(_hoverAnims[i] + (target - _hoverAnims[i]) * MathF.Min(1f, dt * hoverRate), 0f, 1f);
        }

        // Ease-out cubic open curve
        float inv = 1f - _openAnim;
        float ease = 1f - inv * inv * inv;

        var dl = ImGui.GetForegroundDrawList();
        DrawWheelVisual(
            dl,
            _center,
            config,
            page,
            _currentPageIndex,
            _hoveredIndex,
            _hoverAnims,
            ease,
            scaleFactor: 0.86f + 0.14f * ease,
            alphaFactor: ease,
            invoker: _invoker,
            iconFont: _iconFont,
            radiusOverride: config.OuterRadius * resScale,
            pointerPos: _isOpen ? pointer : null,
            hoverSwitchProgress: hoverSwitchProgress);
    }

    public static int HitTestSlice(Vector2 center, Vector2 pointer, float deadzoneRadius, int sliceCount)
    {
        if (sliceCount <= 0)
            return -1;

        Vector2 delta = pointer - center;
        float distSq = delta.X * delta.X + delta.Y * delta.Y;
        if (distSq < deadzoneRadius * deadzoneRadius)
            return -1;

        float step = MathF.Tau / sliceCount;
        // Shift angle so Slice 0 is centered at 12 o'clock (-PI/2)
        float angle = MathF.Atan2(delta.Y, delta.X) + MathF.PI * 0.5f + step * 0.5f;
        if (angle < 0f) angle += MathF.Tau;
        if (angle >= MathF.Tau) angle -= MathF.Tau;

        int idx = (int)(angle / step);
        return Math.Clamp(idx, 0, sliceCount - 1);
    }

    /// <summary>
    /// Shared pure-ImGui dark glass wheel renderer. Used for both the live foreground overlay
    /// and the interactive preview inside the Settings window.
    /// </summary>
    public static void DrawWheelVisual(
        ImDrawListPtr dl,
        Vector2 center,
        WheelConfig config,
        WheelPage page,
        int pageIndex,
        int hoveredIndex,
        ReadOnlySpan<float> hoverAnims,
        float ease,
        float scaleFactor,
        float alphaFactor,
        PluginInvoker? invoker,
        IFontHandle iconFont,
        float radiusOverride = -1f,
        Vector2? pointerPos = null,
        float hoverSwitchProgress = 0f)
    {
        int count = page.Slots.Count;
        if (count == 0 || alphaFactor <= 0.01f)
            return;

        float radiusRatio = radiusOverride > 0f ? radiusOverride / MathF.Max(1f, config.OuterRadius) : 1f;
        float rOuterBase = config.OuterRadius * radiusRatio * scaleFactor;
        float rInnerBase = config.InnerRadius * radiusRatio * scaleFactor;
        var pal = WheelTheme.ResolvePalette(config);
        float bgAlpha = config.BackgroundOpacity * alphaFactor;

        // 1. Soft Ambient Halo (3 lightweight concentric rings)
        float haloMul = pal.IsLight ? 0.45f : (pal.FillAlphaMul < 0.5f ? 0.35f : 1.0f);
        dl.AddCircleFilled(center, rOuterBase + 16f * radiusRatio, WheelTheme.ToU32(0.02f, 0.025f, 0.04f, 0.14f * haloMul * alphaFactor), 64);
        dl.AddCircleFilled(center, rOuterBase + 8f * radiusRatio,  WheelTheme.ToU32(0.02f, 0.025f, 0.04f, 0.24f * haloMul * alphaFactor), 64);
        dl.AddCircleFilled(center, rOuterBase + 2f * radiusRatio,  WheelTheme.ToU32(0.03f, 0.035f, 0.055f, 0.34f * haloMul * alphaFactor), 64);

        float step = MathF.Tau / count;
        float halfGapRad = MathF.Min(step * 0.22f, config.SliceGapDeg * (MathF.PI / 180f) * 0.5f);
        int arcSegments = Math.Clamp(72 / count, 8, 28);

        float effectiveIconScale = config.IconScale * radiusRatio;
        float fontAutoScale = radiusRatio > 1f
            ? (radiusRatio / MathF.Max(1f, ImGuiHelpers.GlobalScale))
            : MathF.Min(1f, radiusRatio * 1.05f);
        float effectiveLabelScale = config.LabelScale * fontAutoScale;
        Vector4 ringAccent = page.GetEffectiveAccent(config.AccentColor);

        // 2. Annular Dark-Glass Slices
        for (int i = 0; i < count; i++)
        {
            var slot = page.Slots[i];
            float h = i < hoverAnims.Length ? hoverAnims[i] : (i == hoveredIndex ? 1f : 0f);
            bool isHovered = i == hoveredIndex;

            float aMid = -MathF.PI * 0.5f + i * step;
            float a0 = aMid - step * 0.5f + halfGapRad;
            float a1 = aMid + step * 0.5f - halfGapRad;

            float popOut = 6.5f * radiusRatio * h;
            float rIn = rInnerBase + 1.5f * radiusRatio;
            float rOut = rOuterBase + popOut;

            Vector4 sliceAccent = slot.UseCustomColor ? slot.CustomColor : ringAccent;
            bool available = invoker == null || invoker.IsSlotAvailable(slot, config);

            // Theme-aware glass slice fill + accent wash on hover
            float wash = pal.HoverWash * h;
            float fillR = pal.IsLight ? (pal.SliceFill.X * (1f - wash) + sliceAccent.X * wash) : (pal.SliceFill.X + sliceAccent.X * wash);
            float fillG = pal.IsLight ? (pal.SliceFill.Y * (1f - wash) + sliceAccent.Y * wash) : (pal.SliceFill.Y + sliceAccent.Y * wash);
            float fillB = pal.IsLight ? (pal.SliceFill.Z * (1f - wash) + sliceAccent.Z * wash) : (pal.SliceFill.Z + sliceAccent.Z * wash);
            float fillA = Math.Clamp(bgAlpha * pal.FillAlphaMul + (pal.FillAlphaMul < 0.5f ? 0.24f : 0.08f) * h * alphaFactor, 0f, 0.96f);

            DrawAnnularWedgeFilled(dl, center, rIn, rOut, a0, a1, arcSegments,
                WheelTheme.ToU32(fillR, fillG, fillB, fillA));

            // Subtle frosted top specular sheen along outer 22% band
            float sheenAlpha = (pal.IsLight ? (0.14f + 0.10f * h) : (0.045f + 0.09f * h)) * alphaFactor;
            DrawAnnularWedgeFilled(dl, center, rOut - (rOut - rIn) * 0.22f, rOut, a0, a1, arcSegments,
                WheelTheme.ToU32(
                    pal.IsLight ? 1f : (0.78f + sliceAccent.X * 0.22f * h),
                    pal.IsLight ? 1f : (0.85f + sliceAccent.Y * 0.15f * h),
                    pal.IsLight ? 1f : (1.00f * (1f - 0.12f * h) + sliceAccent.Z * 0.12f * h),
                    sheenAlpha));

            // Hairline border around wedge
            uint borderCol = isHovered
                ? WheelTheme.ToU32(sliceAccent.X * 0.55f + (pal.IsLight ? 0.0f : 0.45f), sliceAccent.Y * 0.55f + (pal.IsLight ? 0.0f : 0.45f), sliceAccent.Z * 0.55f + (pal.IsLight ? 0.0f : 0.45f), 0.78f * alphaFactor)
                : WheelTheme.ToU32(pal.Border, alphaFactor);
            DrawAnnularWedgeOutline(dl, center, rIn, rOut, a0, a1, arcSegments, borderCol, isHovered ? MathF.Max(1.4f, pal.BorderThickness + 0.35f) : pal.BorderThickness);

            // Crisp luminous accent arc along outer rim when hovered
            if (h > 0.03f)
            {
                DrawArcStroke(dl, center, rOut - 1.0f, a0 + 0.015f, a1 - 0.015f, arcSegments,
                    WheelTheme.ToU32(sliceAccent, 0.95f * h * alphaFactor), 2.8f * radiusRatio);
            }

            // Hover Auto-Switch progress arc along outer edge for SwitchPage slots
            if (isHovered && hoverSwitchProgress > 0.02f)
            {
                float progSpan = (a1 - a0) * hoverSwitchProgress;
                float pa0 = aMid - progSpan * 0.5f;
                float pa1 = aMid + progSpan * 0.5f;
                DrawArcStroke(dl, center, rOut + 3.5f * radiusRatio, pa0, pa1, Math.Max(6, arcSegments),
                    WheelTheme.ToU32(WheelTheme.SwitchDot, 0.96f * alphaFactor), 3.0f * radiusRatio);
            }

            // 3. Slice Icon + Label + Status Dot
            float rContent = rIn + (rOut - rIn) * 0.52f;
            Vector2 pos = center + new Vector2(MathF.Cos(aMid), MathF.Sin(aMid)) * rContent;

            float availMul = available ? 1.0f : 0.48f;
            uint fgCol = isHovered
                ? WheelTheme.ToU32(pal.HoverText, alphaFactor)
                : WheelTheme.ToU32(pal.Text, availMul * alphaFactor);
            uint iconCol = isHovered
                ? (pal.IsLight
                    ? WheelTheme.ToU32(sliceAccent, alphaFactor)
                    : WheelTheme.ToU32(sliceAccent.X * 0.35f + 0.65f, sliceAccent.Y * 0.35f + 0.65f, sliceAccent.Z * 0.35f + 0.65f, alphaFactor))
                : WheelTheme.ToU32(pal.Text, 0.92f * availMul * alphaFactor);

            bool drawIcon = config.ShowIcons && radiusRatio >= 0.55f;
            bool drawLabel = config.ShowLabels && radiusRatio >= 0.62f;

            if (drawIcon && drawLabel)
            {
                float iconOffsetY = -9.5f * MathF.Max(radiusRatio, effectiveIconScale * 0.85f);
                float labelOffsetY = 12.5f * MathF.Max(radiusRatio, effectiveIconScale * 0.78f);
                DrawSliceIcon(dl, invoker, iconFont, slot, pos + new Vector2(0f, iconOffsetY), iconCol, sliceAccent, h, alphaFactor, availMul, effectiveIconScale);
                DrawCenteredTruncatedText(dl, slot.Label, pos + new Vector2(0f, labelOffsetY), fgCol,
                    maxWidth: ComputeMaxLabelWidth(rContent, step, count), textScale: effectiveLabelScale);
            }
            else if (drawIcon)
            {
                DrawSliceIcon(dl, invoker, iconFont, slot, pos, iconCol, sliceAccent, h, alphaFactor, availMul, effectiveIconScale);
            }
            else if (drawLabel)
            {
                DrawCenteredTruncatedText(dl, slot.Label, pos, fgCol,
                    maxWidth: ComputeMaxLabelWidth(rContent, step, count), textScale: effectiveLabelScale);
            }

            // Tiny status dot near the inner edge
            if (config.ShowStatusDot && radiusRatio >= 0.60f)
            {
                Vector2 dotPos = center + new Vector2(MathF.Cos(aMid), MathF.Sin(aMid)) * (rIn + 8.5f * radiusRatio);
                Vector4 dotBase = slot.ActionType switch
                {
                    WheelActionType.SwitchPage  => WheelTheme.SwitchDot,
                    WheelActionType.MultiAction => sliceAccent,
                    WheelActionType.GameCommand  => new Vector4(0.68f, 0.58f, 1.00f, 1.00f),
                    WheelActionType.Teleport     => available ? new Vector4(0.28f, 0.90f, 1.00f, 1.00f) : WheelTheme.OfflineDot,
                    WheelActionType.FriendEstate => available ? new Vector4(0.98f, 0.56f, 0.72f, 1.00f) : WheelTheme.OfflineDot,
                    _ => available ? WheelTheme.OnlineDot : WheelTheme.OfflineDot,
                };
                dl.AddCircleFilled(dotPos, 2.3f * radiusRatio, WheelTheme.ToU32(dotBase, (0.70f + 0.30f * h) * alphaFactor), 12);
            }
        }

        // 4. Center Hub
        float rHub = MathF.Max(16f, rInnerBase - 4f * radiusRatio);
        dl.AddCircleFilled(center, rHub, WheelTheme.ToU32(pal.HubFill, Math.Clamp(bgAlpha * pal.HubAlphaMul + 0.06f, 0f, 0.96f)), 48);
        dl.AddCircle(center, rHub, WheelTheme.ToU32(pal.Border, 1.15f * alphaFactor), 48, MathF.Max(1.1f, pal.BorderThickness));

        // 5. Subtle Flick Guide (translucent directional guide line + tip dot when flicking cursor)
        if (config.ShowFlickGuide && pointerPos.HasValue && hoveredIndex >= 0 && hoveredIndex < count)
        {
            Vector2 delta = pointerPos.Value - center;
            float dist = delta.Length();
            if (dist > rHub + 4f)
            {
                Vector2 dir = delta / dist;
                var hovSlot = page.Slots[hoveredIndex];
                Vector4 hovAccent = hovSlot.UseCustomColor ? hovSlot.CustomColor : config.AccentColor;

                Vector2 lineStart = center + dir * (rHub + 2f);
                float guideLen = MathF.Min(dist, rOuterBase + 38f * radiusRatio);
                Vector2 lineEnd = center + dir * guideLen;

                dl.AddLine(lineStart, lineEnd, WheelTheme.ToU32(hovAccent, 0.34f * alphaFactor), 1.4f);
                dl.AddCircleFilled(lineEnd, 3.2f * radiusRatio, WheelTheme.ToU32(hovAccent, 0.82f * alphaFactor), 12);
            }
        }

        // Directional accent arc on the center hub rim pointing to hovered slice
        if (hoveredIndex >= 0 && hoveredIndex < count)
        {
            var hovSlot = page.Slots[hoveredIndex];
            Vector4 hovAccent = hovSlot.UseCustomColor ? hovSlot.CustomColor : config.AccentColor;
            float aMid = -MathF.PI * 0.5f + hoveredIndex * step;
            float indicatorHalf = MathF.Min(step * 0.40f, 0.45f);
            DrawArcStroke(dl, center, rHub, aMid - indicatorHalf, aMid + indicatorHalf, 16,
                WheelTheme.ToU32(hovAccent, 0.95f * alphaFactor), 2.4f * radiusRatio);
        }

        // 6. Center Hub Info Text & Page Indicator Dots
        if (config.ShowCenterInfo && radiusRatio >= 0.60f)
        {
            float hubTextScale = Math.Clamp(effectiveLabelScale, 0.78f, 1.12f);
            if (hoveredIndex >= 0 && hoveredIndex < count)
            {
                var hovSlot = page.Slots[hoveredIndex];
                uint titleCol = WheelTheme.ToU32(pal.HoverText, alphaFactor);
                uint subCol = WheelTheme.ToU32(pal.SubText, alphaFactor);

                DrawCenteredTruncatedText(dl, hovSlot.Label, center + new Vector2(0f, -6f * radiusRatio), titleCol, rHub * 1.75f, hubTextScale);

                string sub = invoker != null
                    ? invoker.GetSlotCenterSubtitle(hovSlot)
                    : hovSlot.ActionType.ToString();
                uint effectiveSubCol = hovSlot.ActionType == WheelActionType.Teleport
                    ? (sub.Contains("Free", StringComparison.OrdinalIgnoreCase)
                        ? WheelTheme.ToU32(WheelTheme.OnlineDot, alphaFactor)
                        : WheelTheme.ToU32(pal.GilColor, alphaFactor))
                    : subCol;
                DrawCenteredTruncatedText(dl, sub, center + new Vector2(0f, 9.5f * radiusRatio), effectiveSubCol, rHub * 1.65f, hubTextScale * 0.88f);
            }
            else
            {
                uint titleCol = WheelTheme.ToU32(pal.Text, alphaFactor);
                uint subCol = WheelTheme.ToU32(pal.SubText, 0.90f * alphaFactor);

                float pageYOffset = config.Pages.Count > 1 ? -9f : -4f;
                DrawCenteredTruncatedText(dl, page.Name, center + new Vector2(0f, pageYOffset * radiusRatio), titleCol, rHub * 1.70f, hubTextScale);
                DrawCenteredTruncatedText(dl, "Cancel", center + new Vector2(0f, (pageYOffset + 14.5f) * radiusRatio), subCol, rHub * 1.50f, hubTextScale * 0.88f);

                if (config.Pages.Count > 1)
                {
                    int dots = Math.Min(config.Pages.Count, 8);
                    float spacing = 7.5f * radiusRatio;
                    float startX = center.X - (dots - 1) * spacing * 0.5f;
                    float dotY = center.Y + rHub * 0.56f;
                    for (int d = 0; d < dots; d++)
                    {
                        bool active = d == pageIndex;
                        uint dc = active
                            ? WheelTheme.ToU32(ringAccent, alphaFactor)
                            : WheelTheme.ToU32(0.66f, 0.72f, 0.84f, 0.35f * alphaFactor);
                        dl.AddCircleFilled(new Vector2(startX + d * spacing, dotY), active ? 2.5f : 1.8f, dc, 10);
                    }
                }
            }
        }
    }

    private static void DrawSliceIcon(
        ImDrawListPtr dl,
        PluginInvoker? invoker,
        IFontHandle iconFont,
        WheelSlot slot,
        Vector2 pos,
        uint iconCol,
        Vector4 accent,
        float hoverT,
        float alpha,
        float availMul,
        float iconScale)
    {
        // Priority 1: Native FFXIV Game Icon (hi-res cached texture)
        if (slot.GameIconId > 0 && invoker != null && invoker.TryGetGameIconWrap(slot.GameIconId, out var wrap) && wrap != null)
        {
            float half = Math.Clamp(12.5f * iconScale * (1f + 0.08f * hoverT), 7f, 28f);
            Vector2 pMin = pos - new Vector2(half, half);
            Vector2 pMax = pos + new Vector2(half, half);
            float brightness = 0.88f + 0.12f * hoverT;
            uint tint = WheelTheme.ToU32(brightness, brightness, brightness, alpha * (0.60f + 0.40f * availMul));

            dl.AddImageRounded(wrap.Handle, pMin, pMax, Vector2.Zero, Vector2.One, tint, rounding: 5f);
            if (hoverT > 0.05f)
                dl.AddRect(pMin, pMax, WheelTheme.ToU32(accent, 0.72f * hoverT * alpha), 5f, ImDrawFlags.None, 1.2f);
            return;
        }

        // Priority 2: FontAwesome Icon
        if (slot.IconCode > 0)
        {
            string glyph = WheelTheme.CodepointToUtf8(slot.IconCode);
            using (iconFont.Push())
            {
                var font = ImGui.GetFont();
                float baseSize = ImGui.GetFontSize();
                float scaledSize = Math.Clamp(baseSize * iconScale * (1f + 0.06f * hoverT), 10f, 44f);
                float ratio = scaledSize / MathF.Max(1f, baseSize);
                Vector2 sz = ImGui.CalcTextSize(glyph) * ratio;
                dl.AddText(font, scaledSize, pos - sz * 0.5f, iconCol, glyph);
            }
        }
        else
        {
            // Priority 3: Minimalist Monogram Badge
            string mono = WheelTheme.BuildMonogram(slot.Label);
            var font = ImGui.GetFont();
            float baseSize = ImGui.GetFontSize();
            float scaledSize = Math.Clamp(baseSize * iconScale * 0.90f, 9f, 34f);
            float ratio = scaledSize / MathF.Max(1f, baseSize);
            Vector2 sz = ImGui.CalcTextSize(mono) * ratio;
            float badgeR = MathF.Max(sz.X, sz.Y) * 0.62f + 2f;
            dl.AddCircleFilled(pos, badgeR, WheelTheme.ToU32(accent, (0.14f + 0.18f * hoverT) * alpha), 20);
            dl.AddCircle(pos, badgeR, WheelTheme.ToU32(accent, (0.35f + 0.40f * hoverT) * alpha), 20, 1.0f);
            dl.AddText(font, scaledSize, pos - sz * 0.5f, iconCol, mono);
        }
    }

    private static float ComputeMaxLabelWidth(float rContent, float stepRad, int count)
    {
        float chord = 2f * rContent * MathF.Sin(MathF.Min(stepRad * 0.44f, 0.72f));
        return Math.Clamp(chord, 52f, count <= 4 ? 122f : 96f);
    }

    private static void DrawCenteredTruncatedText(
        ImDrawListPtr dl,
        string text,
        Vector2 centerPos,
        uint color,
        float maxWidth,
        float textScale = 1.0f)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var font = ImGui.GetFont();
        float baseSize = ImGui.GetFontSize();
        float scaledSize = Math.Clamp(baseSize * textScale, 9f, 34f);
        float ratio = scaledSize / MathF.Max(1f, baseSize);

        Vector2 sz = ImGui.CalcTextSize(text) * ratio;
        if (sz.X <= maxWidth)
        {
            dl.AddText(font, scaledSize, centerPos - sz * 0.5f, color, text);
            return;
        }

        ReadOnlySpan<char> span = text.AsSpan();
        int len = span.Length - 1;
        while (len > 1)
        {
            string candidate = string.Concat(span[..len], "…");
            Vector2 csz = ImGui.CalcTextSize(candidate) * ratio;
            if (csz.X <= maxWidth)
            {
                dl.AddText(font, scaledSize, centerPos - csz * 0.5f, color, candidate);
                return;
            }
            len--;
        }

        string fallback = text[..1] + "…";
        Vector2 fsz = ImGui.CalcTextSize(fallback) * ratio;
        dl.AddText(font, scaledSize, centerPos - fsz * 0.5f, color, fallback);
    }

    private static void DrawAnnularWedgeFilled(
        ImDrawListPtr dl,
        Vector2 center,
        float rInner,
        float rOuter,
        float a0,
        float a1,
        int segments,
        uint col)
    {
        float thickness = rOuter - rInner;
        if (segments < 1 || a1 <= a0 || thickness <= 0.1f)
            return;

        // Single contiguous arc stroke eliminates internal anti-aliasing seams between quads
        float rMid = (rInner + rOuter) * 0.5f;
        dl.PathClear();
        dl.PathArcTo(center, rMid, a0, a1, Math.Max(segments, 12));
        dl.PathStroke(col, ImDrawFlags.None, thickness);
    }

    private static void DrawAnnularWedgeOutline(
        ImDrawListPtr dl,
        Vector2 center,
        float rInner,
        float rOuter,
        float a0,
        float a1,
        int segments,
        uint col,
        float thickness)
    {
        if (segments < 1 || a1 <= a0)
            return;

        dl.PathClear();
        float da = (a1 - a0) / segments;
        for (int i = 0; i <= segments; i++)
        {
            float a = a0 + i * da;
            dl.PathLineTo(center + new Vector2(MathF.Cos(a) * rOuter, MathF.Sin(a) * rOuter));
        }
        for (int i = segments; i >= 0; i--)
        {
            float a = a0 + i * da;
            dl.PathLineTo(center + new Vector2(MathF.Cos(a) * rInner, MathF.Sin(a) * rInner));
        }
        dl.PathStroke(col, ImDrawFlags.Closed, thickness);
    }

    private static void DrawArcStroke(
        ImDrawListPtr dl,
        Vector2 center,
        float radius,
        float a0,
        float a1,
        int segments,
        uint col,
        float thickness)
    {
        if (segments < 1 || a1 <= a0)
            return;

        dl.PathClear();
        float da = (a1 - a0) / segments;
        for (int i = 0; i <= segments; i++)
        {
            float a = a0 + i * da;
            dl.PathLineTo(center + new Vector2(MathF.Cos(a) * radius, MathF.Sin(a) * radius));
        }
        dl.PathStroke(col, ImDrawFlags.None, thickness);
    }

    private void SwitchPageStep(WheelConfig config, int delta, bool isGpose, bool playSound)
    {
        int count = config.Pages.Count;
        if (count <= 1)
            return;

        int next = _currentPageIndex;
        for (int tries = 0; tries < count; tries++)
        {
            next = ((next + delta) % count + count) % count;
            if (!isGpose || !config.Pages[next].DisableInGpose)
            {
                SwitchPage(config, next, playSound);
                return;
            }
        }
    }

    private void DrawTeleportAtlasOverlay(
        WheelConfig config,
        WheelPage page,
        float dt,
        bool reducedMotion,
        bool isGpose,
        Action saveConfig,
        GamepadFrameInput gpInput)
    {
        int totalSubPages;
        if (page.IsFriendAtlas)
        {
            totalSubPages = BuildFriendAtlasVisiblePage(config.AtlasFriends, ref _atlasSubPage, _atlasVisibleRegions, _invoker.GameBridge);
        }
        else if (page.IsGearsetAtlas)
        {
            var roleGroups = _invoker.GameBridge.GetGearsetRoleGroups();
            totalSubPages = BuildGearsetAtlasVisiblePage(roleGroups, ref _atlasSubPage, _atlasVisibleRegions);
        }
        else
        {
            var allRegions = _invoker.GameBridge.GetTeleportRegions(page.AtlasNewestFirst);
            totalSubPages = BuildAtlasVisiblePage(allRegions, ref _atlasSubPage, _atlasVisibleRegions);
        }

        var io = ImGui.GetIO();
        float resScale = GetResolutionScale(config);
        Vector2 mouse = _isGamepadSession
            ? (gpInput.AimVector != Vector2.Zero
                ? _center + gpInput.AimVector * ((_gamepadAtlasInOuter ? (config.OuterRadius + AtlasOuterRingGap + AtlasOuterRingWidth * 0.55f) : (config.OuterRadius * 0.78f)) * resScale)
                : _center)
            : io.MousePos;

        float rInner = config.InnerRadius * resScale;
        float rMid = config.OuterRadius * resScale;
        float rOuterIn = rMid + AtlasOuterRingGap * resScale;
        float rOuterOut = rOuterIn + AtlasOuterRingWidth * resScale;
        float pendingSwitchProgress = 0f;
        float outerConfirmProgress = 0f;
        int hoveredMutedRegion = -1;

        if (_isOpen)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                Close(config, playCancelSound: true);
                return;
            }

            if (_isGamepadSession)
            {
                // B backs out of Outer Ring first, or closes wheel if already in Inner Ring
                if (gpInput.CancelPressed)
                {
                    if (_gamepadAtlasInOuter)
                    {
                        _gamepadAtlasInOuter = false;
                        _atlasHoveredAethIdx = -1;
                        _atlasPrevHoveredAethIdx = -1;
                        _gamepadAtlasLockTimer = 0f;
                        _invoker.GameBridge.PlayUiSound(GameBridge.SoundCancel, config.EnableUiSounds);
                    }
                    else
                    {
                        Close(config, playCancelSound: true);
                        return;
                    }
                }

                // D-Pad Left/Right cycles Atlas sub-pages (or rings when not isolated)
                if (gpInput.PagePrevPressed || gpInput.PageNextPressed)
                {
                    int dir = gpInput.PageNextPressed ? +1 : -1;
                    if (totalSubPages > 1)
                    {
                        _atlasSubPage = (_atlasSubPage + dir + totalSubPages) % totalSubPages;
                        ResetAtlasRegionSelection();
                        _gamepadAtlasInOuter = false;
                        _gamepadAtlasLockTimer = 0f;
                        _invoker.GameBridge.PlayUiSound(GameBridge.SoundSwitchRing, config.EnableUiSounds);
                    }
                    else if (!_isIsolatedSession && config.Pages.Count > 1)
                    {
                        SwitchPageStep(config, dir, isGpose, playSound: true);
                        saveConfig();
                        return;
                    }
                }

                if (!_gamepadAtlasInOuter)
                {
                    _atlasHoveredAethIdx = -1;
                    _atlasPrevHoveredAethIdx = -1;

                    if (gpInput.AimVector != Vector2.Zero && _atlasVisibleRegions.Count > 0)
                    {
                        int regHit = HitTestSlice(_center, _center + gpInput.AimVector * 120f, 10f, _atlasVisibleRegions.Count);
                        if (regHit >= 0 && _atlasVisibleRegions[regHit].IsMuted)
                        {
                            hoveredMutedRegion = regHit;
                            _gamepadAtlasLockTimer = 0f;
                        }
                        else if (regHit >= 0)
                        {
                            if (regHit != _atlasLockedRegionIdx)
                            {
                                SelectAtlasRegion(regHit, config, reducedMotion);
                                _gamepadAtlasLockTimer = 0f;
                            }

                            // Press A OR hold stick on region for 0.36s to enter Outer Ring
                            _gamepadAtlasLockTimer += dt;
                            pendingSwitchProgress = Math.Clamp(_gamepadAtlasLockTimer / 0.36f, 0f, 1f);
                            if (gpInput.ConfirmPressed || _gamepadAtlasLockTimer >= 0.36f)
                            {
                                _gamepadAtlasInOuter = true;
                                _gamepadAtlasLockTimer = 0f;
                                pendingSwitchProgress = 0f;
                                _invoker.GameBridge.PlayUiSound(GameBridge.SoundConfirm, config.EnableUiSounds);
                            }
                        }
                    }
                    else
                    {
                        _gamepadAtlasLockTimer = 0f;
                    }
                }
                else
                {
                    if (_atlasLockedRegionIdx >= 0 && _atlasLockedRegionIdx < _atlasVisibleRegions.Count)
                    {
                        var lockedReg = _atlasVisibleRegions[_atlasLockedRegionIdx];
                        _atlasHoveredAethIdx = gpInput.AimVector != Vector2.Zero
                            ? HitTestSlice(_center, _center + gpInput.AimVector * 120f, 10f, lockedReg.ItemCount)
                            : -1;

                        if (_atlasHoveredAethIdx != _atlasPrevHoveredAethIdx)
                        {
                            _gamepadExecTimer = 0f;
                            if (_atlasHoveredAethIdx >= 0)
                                _invoker.GameBridge.PlayUiSound(GameBridge.SoundHoverTick, config.EnableUiSounds);
                            _atlasPrevHoveredAethIdx = _atlasHoveredAethIdx;
                        }

                        if (gpInput.ConfirmPressed && _atlasHoveredAethIdx >= 0)
                        {
                            ConfirmAndClose(config);
                            return;
                        }

                        if (config.GamepadHoverAutoExecute && _atlasHoveredAethIdx >= 0)
                        {
                            float delaySec = Math.Clamp(config.GamepadHoverExecuteDelayMs, 250, 1000) / 1000f;
                            _gamepadExecTimer += dt;
                            outerConfirmProgress = Math.Clamp(_gamepadExecTimer / delaySec, 0f, 1f);
                            if (_gamepadExecTimer >= delaySec)
                            {
                                _gamepadExecTimer = 0f;
                                ConfirmAndClose(config);
                                return;
                            }
                        }
                        else
                        {
                            _gamepadExecTimer = 0f;
                        }
                    }
                    else
                    {
                        _gamepadAtlasInOuter = false;
                    }
                }
            }
            else
            {
            // 4-Zone Concentric Hit Test with Smart Region Lock + Hysteresis + Anti-Swipe Dwell + Auto-Hide Collapse
            Vector2 delta = mouse - _center;
            float dist = delta.Length();
            float innerSwitchThreshold = _atlasPointerInOuter ? MathF.Max(rInner + 16f * resScale, rMid - 14f * resScale) : (rMid + 4f * resScale);
            float outerMaxRadius = rOuterOut + 28f * resScale;
            int hoveredInnerRegion = -1;

            if (dist < rInner * 0.88f)
            {
                // Zone 1: Center deadzone -> cancel selection & auto-hide Outer Ring after short dwell
                _atlasPointerInOuter = false;
                _atlasHoveredAethIdx = -1;
                _atlasPrevHoveredAethIdx = -1;
                _atlasPendingRegionIdx = -1;
                _atlasPendingTimer = 0f;

                if (_atlasLockedRegionIdx >= 0)
                {
                    _atlasCollapseTimer += dt;
                    if (_atlasCollapseTimer >= 0.16f)
                    {
                        _atlasLockedRegionIdx = -1;
                        _atlasCollapseTimer = 0f;
                    }
                }
            }
            else if (dist < innerSwitchThreshold)
            {
                // Zone 2: Inner Region Ring
                _atlasPointerInOuter = false;
                _atlasHoveredAethIdx = -1;
                _atlasPrevHoveredAethIdx = -1;
                _atlasCollapseTimer = 0f;

                int regHit = HitTestSlice(_center, mouse, rInner * 0.88f, _atlasVisibleRegions.Count);
                hoveredInnerRegion = regHit;

                if (regHit >= 0 && _atlasVisibleRegions[regHit].IsMuted)
                {
                    hoveredMutedRegion = regHit;
                    _atlasPendingRegionIdx = -1;
                    _atlasPendingTimer = 0f;
                    if (_atlasLockedRegionIdx >= 0)
                    {
                        _atlasCollapseTimer += dt;
                        if (_atlasCollapseTimer >= 0.16f)
                        {
                            _atlasLockedRegionIdx = -1;
                            _atlasCollapseTimer = 0f;
                        }
                    }
                }
                else if (regHit >= 0)
                {
                    if (_atlasLockedRegionIdx < 0 || config.AtlasRegionSwitchDelayMs <= 0)
                    {
                        // First region selection (or guard disabled) -> Instant 0ms open
                        if (regHit != _atlasLockedRegionIdx)
                            SelectAtlasRegion(regHit, config, reducedMotion);
                        _atlasPendingRegionIdx = -1;
                        _atlasPendingTimer = 0f;
                    }
                    else if (regHit == _atlasLockedRegionIdx)
                    {
                        _atlasPendingRegionIdx = -1;
                        _atlasPendingTimer = 0f;
                    }
                    else
                    {
                        // Outer ring is already open: require short dwell so fast cross-ring swipes never flip regions
                        if (regHit != _atlasPendingRegionIdx)
                        {
                            _atlasPendingRegionIdx = regHit;
                            _atlasPendingTimer = 0f;
                        }

                        float delaySec = Math.Clamp(config.AtlasRegionSwitchDelayMs, 0, 450) / 1000f;
                        _atlasPendingTimer += dt;
                        pendingSwitchProgress = delaySec > 0.001f ? Math.Clamp(_atlasPendingTimer / delaySec, 0f, 1f) : 1f;

                        if (_atlasPendingTimer >= delaySec)
                        {
                            SelectAtlasRegion(regHit, config, reducedMotion);
                            _atlasPendingRegionIdx = -1;
                            _atlasPendingTimer = 0f;
                            pendingSwitchProgress = 0f;
                        }
                    }
                }
            }
            else if (dist <= outerMaxRadius)
            {
                // Zone 3: Outer Aetheryte/Estate Ring (Region stays LOCKED + swipe guard clears immediately)
                _atlasPointerInOuter = true;
                _atlasPendingRegionIdx = -1;
                _atlasPendingTimer = 0f;
                _atlasCollapseTimer = 0f;

                if (_atlasLockedRegionIdx < 0 && _atlasVisibleRegions.Count > 0)
                {
                    int initReg = HitTestSlice(_center, mouse, rInner * 0.88f, _atlasVisibleRegions.Count);
                    if (initReg >= 0 && !_atlasVisibleRegions[initReg].IsMuted)
                        SelectAtlasRegion(initReg, config, reducedMotion);
                }

                if (_atlasLockedRegionIdx >= 0 && _atlasLockedRegionIdx < _atlasVisibleRegions.Count)
                {
                    var lockedReg = _atlasVisibleRegions[_atlasLockedRegionIdx];
                    _atlasHoveredAethIdx = HitTestSlice(_center, mouse, innerSwitchThreshold, lockedReg.ItemCount);
                    if (_atlasHoveredAethIdx != _atlasPrevHoveredAethIdx)
                    {
                        if (_atlasHoveredAethIdx >= 0)
                            _invoker.GameBridge.PlayUiSound(GameBridge.SoundHoverTick, config.EnableUiSounds);
                        _atlasPrevHoveredAethIdx = _atlasHoveredAethIdx;
                    }
                }
            }
            else
            {
                // Zone 4: Outside Outer Ring -> clear selection & auto-hide Outer Ring after short dwell
                _atlasPointerInOuter = false;
                _atlasHoveredAethIdx = -1;
                _atlasPrevHoveredAethIdx = -1;
                _atlasPendingRegionIdx = -1;
                _atlasPendingTimer = 0f;

                if (_atlasLockedRegionIdx >= 0)
                {
                    _atlasCollapseTimer += dt;
                    if (_atlasCollapseTimer >= 0.16f)
                    {
                        _atlasLockedRegionIdx = -1;
                        _atlasCollapseTimer = 0f;
                    }
                }
            }

            // Capture mouse clicks & scroll wheel over the full 2-ring bounding area
            float capRadius = rOuterOut + 24f * resScale;
            ImGui.SetNextWindowPos(_center - new Vector2(capRadius, capRadius), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(capRadius * 2f, capRadius * 2f), ImGuiCond.Always);

            const ImGuiWindowFlags capFlags =
                ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.NoResize |
                ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoScrollbar |
                ImGuiWindowFlags.NoScrollWithMouse |
                ImGuiWindowFlags.NoCollapse |
                ImGuiWindowFlags.NoBackground |
                ImGuiWindowFlags.NoSavedSettings |
                ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoNav |
                ImGuiWindowFlags.NoDocking;

            if (ImGui.Begin("##QuickWheelAtlasCapture", capFlags))
            {
                // Scroll cycles Atlas sub-pages; when opened via dedicated hotkey, stays strictly isolated inside this ring
                if (config.AllowScrollPageSwitch)
                {
                    float wheelDelta = io.MouseWheel;
                    if (wheelDelta > 0.1f)
                    {
                        if (totalSubPages > 1 && _atlasSubPage > 0)
                        {
                            _atlasSubPage--;
                            ResetAtlasRegionSelection();
                            _invoker.GameBridge.PlayUiSound(GameBridge.SoundSwitchRing, config.EnableUiSounds);
                        }
                        else if (!_isIsolatedSession && config.Pages.Count > 1)
                        {
                            SwitchPageStep(config, -1, isGpose, playSound: true);
                            saveConfig();
                            ImGui.End();
                            return;
                        }
                        else if (totalSubPages > 1)
                        {
                            _atlasSubPage = totalSubPages - 1;
                            ResetAtlasRegionSelection();
                            _invoker.GameBridge.PlayUiSound(GameBridge.SoundSwitchRing, config.EnableUiSounds);
                        }
                    }
                    else if (wheelDelta < -0.1f)
                    {
                        if (totalSubPages > 1 && _atlasSubPage < totalSubPages - 1)
                        {
                            _atlasSubPage++;
                            ResetAtlasRegionSelection();
                            _invoker.GameBridge.PlayUiSound(GameBridge.SoundSwitchRing, config.EnableUiSounds);
                        }
                        else if (!_isIsolatedSession && config.Pages.Count > 1)
                        {
                            SwitchPageStep(config, +1, isGpose, playSound: true);
                            saveConfig();
                            ImGui.End();
                            return;
                        }
                        else if (totalSubPages > 1)
                        {
                            _atlasSubPage = 0;
                            ResetAtlasRegionSelection();
                            _invoker.GameBridge.PlayUiSound(GameBridge.SoundSwitchRing, config.EnableUiSounds);
                        }
                    }
                }

                if (config.CloseOnRightClick && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    Close(config, playCancelSound: true);
                    ImGui.End();
                    return;
                }

                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    if (_atlasLockedRegionIdx >= 0 && _atlasLockedRegionIdx < _atlasVisibleRegions.Count &&
                        _atlasHoveredAethIdx >= 0 && _atlasHoveredAethIdx < _atlasVisibleRegions[_atlasLockedRegionIdx].ItemCount)
                    {
                        var lockedReg = _atlasVisibleRegions[_atlasLockedRegionIdx];
                        _invoker.GameBridge.PlayUiSound(GameBridge.SoundConfirm, config.EnableUiSounds);
                        if (lockedReg.IsFriendEstateDetail && lockedReg.FriendOwner != null)
                        {
                            var owner = lockedReg.FriendOwner;
                            if (owner.CachedEstates.Count > 0 && _atlasHoveredAethIdx < owner.CachedEstates.Count)
                            {
                                var est = owner.CachedEstates[_atlasHoveredAethIdx];
                                Close();
                                _invoker.FriendBridge.ExecuteFriendEstate(owner, est);
                            }
                            else
                            {
                                Close();
                                _invoker.FriendBridge.OpenAndObserveFriend(owner);
                            }
                        }
                        else if (lockedReg.IsGearsetRole)
                        {
                            var gs = lockedReg.Gearsets[_atlasHoveredAethIdx];
                            Close();
                            _invoker.GameBridge.ExecuteEquipGearset(gs.Id, gs.Name);
                        }
                        else
                        {
                            var chosen = lockedReg.Aetherytes[_atlasHoveredAethIdx];
                            Close();
                            _invoker.GameBridge.ExecuteTeleport(chosen.AetheryteId, chosen.SubIndex, chosen.DisplayName);
                        }
                        ImGui.End();
                        return;
                    }
                    else if (hoveredInnerRegion >= 0 && hoveredInnerRegion != _atlasLockedRegionIdx && !_atlasVisibleRegions[hoveredInnerRegion].IsMuted)
                    {
                        // Instant region switch on left-click without waiting for dwell guard
                        SelectAtlasRegion(hoveredInnerRegion, config, reducedMotion);
                        _atlasPendingRegionIdx = -1;
                        _atlasPendingTimer = 0f;
                        pendingSwitchProgress = 0f;
                    }
                    else if (dist < rInner * 0.88f && config.ActivationMode == WheelActivationMode.Toggle)
                    {
                        Close(config, playCancelSound: true);
                        ImGui.End();
                        return;
                    }
                }
            }
            ImGui.End();
            }
        }

        // Smooth animations for inner regions & blooming outer ring
        float hoverRate = reducedMotion ? 100f : 18f;
        for (int i = 0; i < Math.Min(_atlasVisibleRegions.Count, _atlasInnerHoverAnims.Length); i++)
        {
            float target = i == _atlasLockedRegionIdx ? 1f : 0f;
            _atlasInnerHoverAnims[i] = Math.Clamp(_atlasInnerHoverAnims[i] + (target - _atlasInnerHoverAnims[i]) * MathF.Min(1f, dt * hoverRate), 0f, 1f);
        }

        if (_atlasLockedRegionIdx >= 0 && _atlasLockedRegionIdx < _atlasVisibleRegions.Count)
        {
            _atlasFadingRegionIdx = _atlasLockedRegionIdx;
            if (reducedMotion || config.AnimationSpeed <= 0.01f)
                _atlasOuterAnim = 1f;
            else
                _atlasOuterAnim = MathF.Min(1f, _atlasOuterAnim + dt * MathF.Max(9.5f, config.AnimationSpeed * 1.15f));

            int aCount = Math.Min(_atlasVisibleRegions[_atlasLockedRegionIdx].ItemCount, _atlasOuterHoverAnims.Length);
            for (int i = 0; i < aCount; i++)
            {
                float target = i == _atlasHoveredAethIdx ? 1f : 0f;
                _atlasOuterHoverAnims[i] = Math.Clamp(_atlasOuterHoverAnims[i] + (target - _atlasOuterHoverAnims[i]) * MathF.Min(1f, dt * hoverRate), 0f, 1f);
            }
        }
        else
        {
            if (reducedMotion || config.AnimationSpeed <= 0.01f)
                _atlasOuterAnim = 0f;
            else
                _atlasOuterAnim = MathF.Max(0f, _atlasOuterAnim - dt * MathF.Max(9.0f, config.AnimationSpeed * 1.10f));

            if (_atlasOuterAnim <= 0.01f)
                _atlasFadingRegionIdx = -1;
        }

        float inv = 1f - _openAnim;
        float ease = 1f - inv * inv * inv;

        float oInv = 1f - _atlasOuterAnim;
        float outerEase = 1f - oInv * oInv * oInv;

        var dl = ImGui.GetForegroundDrawList();
        DrawTeleportAtlasVisual(
            dl,
            _center,
            config,
            page.Name,
            _atlasVisibleRegions,
            _atlasSubPage,
            totalSubPages,
            _atlasLockedRegionIdx,
            _atlasHoveredAethIdx,
            _atlasInnerHoverAnims,
            _atlasOuterHoverAnims,
            ease,
            outerEase,
            _invoker,
            iconFont: _iconFont,
            radiusOverride: (config.OuterRadius + AtlasOuterRingGap + AtlasOuterRingWidth) * resScale,
            pointerPos: _isOpen ? mouse : null,
            pendingRegionIdx: _atlasPendingRegionIdx,
            pendingSwitchProgress: pendingSwitchProgress,
            hoveredMutedIdx: hoveredMutedRegion,
            accentOverride: page.UseCustomAccent ? page.CustomAccentColor : null,
            outerRegionIdxOverride: _atlasLockedRegionIdx >= 0 ? _atlasLockedRegionIdx : _atlasFadingRegionIdx,
            outerConfirmProgress: outerConfirmProgress,
            colorByExpansion: page.IsTeleportAtlas && page.AtlasColorByExpansion && !page.UseCustomAccent);
    }

    private void SelectAtlasRegion(int regIdx, WheelConfig config, bool reducedMotion)
    {
        _atlasLockedRegionIdx = regIdx;
        _atlasHoveredAethIdx = -1;
        _atlasPrevHoveredAethIdx = -1;
        _atlasOuterAnim = reducedMotion ? 1f : 0.14f;
        Array.Clear(_atlasOuterHoverAnims);
        _invoker.GameBridge.PlayUiSound(GameBridge.SoundHoverTick, config.EnableUiSounds);
    }

    private void ResetAtlasRegionSelection()
    {
        _atlasLockedRegionIdx = -1;
        _atlasFadingRegionIdx = -1;
        _atlasPendingRegionIdx = -1;
        _atlasPendingTimer = 0f;
        _atlasCollapseTimer = 0f;
        _atlasPointerInOuter = false;
        _atlasHoveredAethIdx = -1;
        _atlasPrevHoveredAethIdx = -1;
        _atlasOuterAnim = 0f;
        Array.Clear(_atlasInnerHoverAnims);
        Array.Clear(_atlasOuterHoverAnims);
    }

    /// <summary>
    /// Builds Inner Ring slices for Dedicated Friend Atlas (1 slice per Friend; Outer Ring shows that friend's estates).
    /// </summary>
    public static int BuildFriendAtlasVisiblePage(
        IReadOnlyList<AtlasFriendEntry>? atlasFriends,
        ref int subPage,
        List<TeleportRegionGroup> output,
        GameBridge? gameBridge = null)
    {
        output.Clear();
        if (atlasFriends == null || atlasFriends.Count == 0)
        {
            subPage = 0;
            return 1;
        }

        const int perPage = 10;
        int totalPages = Math.Max(1, (atlasFriends.Count + perPage - 1) / perPage);
        subPage = Math.Clamp(subPage, 0, totalPages - 1);

        int start = subPage * perPage;
        int end = Math.Min(atlasFriends.Count, start + perPage);
        for (int i = start; i < end; i++)
        {
            var fr = atlasFriends[i];
            string display = string.IsNullOrWhiteSpace(fr.Label) ? fr.Name : fr.Label;
            string mutedReason = string.Empty;
            bool isMuted = gameBridge != null && !gameBridge.IsFriendAvailableOnCurrentWorld(fr, out mutedReason);
            output.Add(new TeleportRegionGroup
            {
                Name = display,
                IconId = fr.GameIconId,
                FontAwesomeIcon = fr.GameIconId == 0 ? (fr.IconCode != 0 ? fr.IconCode : 0xF007) : 0,
                IsFriendEstateDetail = true,
                IsMuted = isMuted,
                MutedReason = mutedReason,
                FriendOwner = fr,
            });
        }

        return totalPages;
    }

    /// <summary>
    /// Builds Inner Ring slices for Job / Gearset Atlas (1 slice per Role; Outer Ring shows saved Gearsets).
    /// </summary>
    public static int BuildGearsetAtlasVisiblePage(
        IReadOnlyList<TeleportRegionGroup> roleGroups,
        ref int subPage,
        List<TeleportRegionGroup> output)
    {
        output.Clear();
        if (roleGroups.Count == 0)
        {
            subPage = 0;
            return 1;
        }

        const int perPage = 10;
        int totalPages = Math.Max(1, (roleGroups.Count + perPage - 1) / perPage);
        subPage = Math.Clamp(subPage, 0, totalPages - 1);

        int start = subPage * perPage;
        int end = Math.Min(roleGroups.Count, start + perPage);
        for (int i = start; i < end; i++)
            output.Add(roleGroups[i]);

        return totalPages;
    }

    /// <summary>
    /// Paginates regions to max 10 slices per Atlas page (pinning Home & Favs at top).
    /// </summary>
    public static int BuildAtlasVisiblePage(
        IReadOnlyList<TeleportRegionGroup> allRegions,
        ref int subPage,
        List<TeleportRegionGroup> output)
    {
        output.Clear();

        if (allRegions.Count == 0)
        {
            subPage = 0;
            return 1;
        }

        TeleportRegionGroup? pinnedHome = allRegions[0].IsHomeAndFavs ? allRegions[0] : null;
        int startOffset = pinnedHome != null ? 1 : 0;
        int pinnedCount = pinnedHome != null ? 1 : 0;
        int regularCount = allRegions.Count - startOffset;
        int perPage = Math.Max(1, 10 - pinnedCount);

        int totalPages = Math.Max(1, (regularCount + perPage - 1) / perPage);
        subPage = Math.Clamp(subPage, 0, totalPages - 1);

        if (pinnedHome != null)
            output.Add(pinnedHome);

        int sliceStart = startOffset + subPage * perPage;
        int sliceEnd = Math.Min(allRegions.Count, sliceStart + perPage);
        for (int i = sliceStart; i < sliceEnd; i++)
            output.Add(allRegions[i]);

        return totalPages;
    }

    public static void DrawTeleportAtlasVisual(
        ImDrawListPtr dl,
        Vector2 center,
        WheelConfig config,
        string ringName,
        IReadOnlyList<TeleportRegionGroup> regions,
        int subPage,
        int totalSubPages,
        int lockedRegionIdx,
        int hoveredAethIdx,
        ReadOnlySpan<float> innerHoverAnims,
        ReadOnlySpan<float> outerHoverAnims,
        float ease,
        float outerEase,
        PluginInvoker invoker,
        IFontHandle? iconFont = null,
        float radiusOverride = -1f,
        Vector2? pointerPos = null,
        int pendingRegionIdx = -1,
        float pendingSwitchProgress = 0f,
        int hoveredMutedIdx = -1,
        Vector4? accentOverride = null,
        int outerRegionIdxOverride = -2,
        float outerConfirmProgress = 0f,
        bool colorByExpansion = false)
    {
        if (ease <= 0.01f)
            return;

        float totalNominalOuter = config.OuterRadius + AtlasOuterRingGap + AtlasOuterRingWidth;
        float radiusRatio = radiusOverride > 0f ? radiusOverride / MathF.Max(1f, totalNominalOuter) : 1f;
        float scaleFactor = 0.86f + 0.14f * ease;

        float rInner = config.InnerRadius * radiusRatio * scaleFactor;
        float rMid = config.OuterRadius * radiusRatio * scaleFactor;
        float rOuterIn = (config.OuterRadius + AtlasOuterRingGap) * radiusRatio * scaleFactor;
        float rOuterOutFull = (config.OuterRadius + AtlasOuterRingGap + AtlasOuterRingWidth) * radiusRatio * scaleFactor;
        var pal = WheelTheme.ResolvePalette(config);
        float bgAlpha = config.BackgroundOpacity * ease;

        Vector4 aetherAccent = accentOverride ?? new Vector4(0.32f, 0.88f, 1.00f, 1.00f);
        Vector4 friendAccent = accentOverride ?? new Vector4(0.98f, 0.56f, 0.72f, 1.00f);
        Vector4 gearsetAccent = accentOverride ?? new Vector4(0.45f, 0.92f, 0.68f, 1.00f);
        Vector4 primaryAccent = accentOverride ?? config.AccentColor;

        // 1. Ambient Halo
        int outerRegIdx = outerRegionIdxOverride >= -1 ? outerRegionIdxOverride : lockedRegionIdx;
        float haloR = (outerRegIdx >= 0 && outerEase > 0.05f)
            ? rMid + (rOuterOutFull - rMid) * outerEase
            : rMid;
        float haloMul = pal.IsLight ? 0.45f : (pal.FillAlphaMul < 0.5f ? 0.35f : 1.0f);
        dl.AddCircleFilled(center, haloR + 14f * radiusRatio, WheelTheme.ToU32(0.018f, 0.024f, 0.042f, 0.16f * haloMul * ease), 72);
        dl.AddCircleFilled(center, haloR + 5f * radiusRatio,  WheelTheme.ToU32(0.022f, 0.030f, 0.050f, 0.28f * haloMul * ease), 72);

        int regCount = regions.Count;
        float fontAutoScale = radiusRatio > 1f
            ? (radiusRatio / MathF.Max(1f, ImGuiHelpers.GlobalScale))
            : MathF.Min(1f, radiusRatio * 1.15f);
        float effectiveLabelScale = config.LabelScale * fontAutoScale;
        float effectiveIconScale = config.IconScale * radiusRatio;

        // 2. Outer Ring (Dynamic Aetherytes / Friends / Gearsets — blooms & fades smoothly!)
        if (outerRegIdx >= 0 && outerRegIdx < regCount && !regions[outerRegIdx].IsMuted && outerEase > 0.02f)
        {
            var activeReg = regions[outerRegIdx];
            int aCount = activeReg.ItemCount;
            Vector4 outerAccent = activeReg.IsFriendEstateDetail
                ? friendAccent
                : (activeReg.IsGearsetRole
                    ? gearsetAccent
                    : (activeReg.IsHomeAndFavs
                        ? primaryAccent
                        : (colorByExpansion
                            ? WheelTheme.GetExpansionAccent(activeReg.ExVersionId, pal.IsLight, aetherAccent)
                            : aetherAccent)));
            if (aCount > 0)
            {
                float rOIn = rOuterIn;
                float rOOut = rOuterIn + (rOuterOutFull - rOuterIn) * (0.28f + 0.72f * outerEase);
                float oAlpha = ease * outerEase;
                float oStep = MathF.Tau / aCount;
                float oHalfGap = MathF.Min(oStep * 0.18f, MathF.Max(1.0f, config.SliceGapDeg * 0.85f) * (MathF.PI / 180f) * 0.5f);
                int oSegs = Math.Clamp(84 / aCount, 6, 24);

                for (int i = 0; i < aCount; i++)
                {
                    float h = i < outerHoverAnims.Length ? outerHoverAnims[i] : (i == hoveredAethIdx ? 1f : 0f);
                    bool isHov = i == hoveredAethIdx;

                    float aMid = -MathF.PI * 0.5f + i * oStep;
                    float a0 = aMid - oStep * 0.5f + oHalfGap;
                    float a1 = aMid + oStep * 0.5f - oHalfGap;

                    float rSliceOut = rOOut + 6f * radiusRatio * h;

                    float wash = pal.HoverWash * h;
                    float fillR = pal.IsLight ? (pal.SliceFill.X * (1f - wash) + outerAccent.X * wash) : (pal.SliceFill.X * 0.92f + outerAccent.X * wash);
                    float fillG = pal.IsLight ? (pal.SliceFill.Y * (1f - wash) + outerAccent.Y * wash) : (pal.SliceFill.Y * 0.92f + outerAccent.Y * wash);
                    float fillB = pal.IsLight ? (pal.SliceFill.Z * (1f - wash) + outerAccent.Z * wash) : (pal.SliceFill.Z * 0.96f + outerAccent.Z * wash);
                    float fillA = Math.Clamp((config.BackgroundOpacity * pal.FillAlphaMul + (pal.FillAlphaMul < 0.5f ? 0.24f : 0.06f) * h) * oAlpha, 0f, 0.96f);

                    DrawAnnularWedgeFilled(dl, center, rOIn, rSliceOut, a0, a1, oSegs,
                        WheelTheme.ToU32(fillR, fillG, fillB, fillA));

                    // Frosted specular rim
                    DrawAnnularWedgeFilled(dl, center, rSliceOut - (rSliceOut - rOIn) * 0.20f, rSliceOut, a0, a1, oSegs,
                        WheelTheme.ToU32(pal.IsLight ? 1f : (0.70f + 0.30f * h), pal.IsLight ? 1f : 0.90f, 1.00f, (0.045f + 0.09f * h) * oAlpha));

                    uint borderCol = isHov
                        ? WheelTheme.ToU32(outerAccent, 0.88f * oAlpha)
                        : WheelTheme.ToU32(pal.Border, 1.1f * oAlpha);
                    DrawAnnularWedgeOutline(dl, center, rOIn, rSliceOut, a0, a1, oSegs, borderCol, isHov ? MathF.Max(1.5f, pal.BorderThickness + 0.35f) : pal.BorderThickness);

                    if (h > 0.03f)
                    {
                        DrawArcStroke(dl, center, rSliceOut - 1f, a0 + 0.012f, a1 - 0.012f, oSegs,
                            WheelTheme.ToU32(outerAccent, 0.96f * h * oAlpha), 2.8f * radiusRatio);
                    }

                    // Hover Auto-Execute progress arc on hovered Outer Ring destination
                    if (isHov && outerConfirmProgress > 0.02f)
                    {
                        float pSpan = (a1 - a0) * outerConfirmProgress;
                        DrawArcStroke(dl, center, rSliceOut + 3.5f * radiusRatio, aMid - pSpan * 0.5f, aMid + pSpan * 0.5f, Math.Max(6, oSegs),
                            WheelTheme.ToU32(primaryAccent, 0.96f * oAlpha), 3.0f * radiusRatio);
                    }

                    float rContent = rOIn + (rSliceOut - rOIn) * 0.50f;
                    Vector2 pos = center + new Vector2(MathF.Cos(aMid), MathF.Sin(aMid)) * rContent;
                    uint fgCol = isHov
                        ? WheelTheme.ToU32(pal.HoverText, oAlpha)
                        : WheelTheme.ToU32(pal.Text, oAlpha);

                    float maxW = ComputeMaxLabelWidth(rContent, oStep, aCount);
                    if (radiusRatio >= 0.55f)
                    {
                        if (activeReg.IsFriendEstateDetail && activeReg.FriendOwner != null)
                        {
                            var estates = activeReg.FriendOwner.CachedEstates;
                            if (estates.Count > 0 && i < estates.Count)
                            {
                                var est = estates[i];
                                bool drawEstIcon = config.ShowIcons && iconFont != null && radiusRatio >= 0.60f;
                                if (drawEstIcon && iconFont != null)
                                {
                                    int estGlyphCode = est.EstateType.Contains("Apartment", StringComparison.OrdinalIgnoreCase)
                                        ? 0xF1AD // Building
                                        : 0xF015; // Home
                                    string estGlyph = WheelTheme.CodepointToUtf8(estGlyphCode);
                                    using (iconFont.Push())
                                    {
                                        var font = ImGui.GetFont();
                                        float baseSize = ImGui.GetFontSize();
                                        float scaledSize = Math.Clamp(baseSize * effectiveIconScale * 0.78f, 9f, 22f);
                                        float ratio = scaledSize / MathF.Max(1f, baseSize);
                                        Vector2 sz = ImGui.CalcTextSize(estGlyph) * ratio;
                                        uint estIconCol = isHov
                                            ? WheelTheme.ToU32(1f, 1f, 1f, oAlpha)
                                            : WheelTheme.ToU32(friendAccent, 0.92f * oAlpha);
                                        dl.AddText(font, scaledSize, pos + new Vector2(0f, -15.5f * radiusRatio) - sz * 0.5f, estIconCol, estGlyph);
                                    }
                                    DrawCenteredTruncatedText(dl, est.ShortLabel, pos + new Vector2(0f, -1.0f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.92f);
                                    uint costCol = est.GilCost == 0
                                        ? WheelTheme.ToU32(WheelTheme.OnlineDot, 0.92f * oAlpha)
                                        : WheelTheme.ToU32(pal.GilColor, (0.88f + 0.12f * h) * oAlpha);
                                    DrawCenteredTruncatedText(dl, est.CostText, pos + new Vector2(0f, 12.5f * radiusRatio), costCol, maxW * 0.88f, effectiveLabelScale * 0.80f);
                                }
                                else
                                {
                                    DrawCenteredTruncatedText(dl, est.ShortLabel, pos + new Vector2(0f, -4.5f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.94f);
                                    uint costCol = est.GilCost == 0
                                        ? WheelTheme.ToU32(WheelTheme.OnlineDot, 0.92f * oAlpha)
                                        : WheelTheme.ToU32(pal.GilColor, (0.88f + 0.12f * h) * oAlpha);
                                    DrawCenteredTruncatedText(dl, est.CostText, pos + new Vector2(0f, 9.5f * radiusRatio), costCol, maxW * 0.88f, effectiveLabelScale * 0.80f);
                                }
                            }
                            else
                            {
                                DrawCenteredTruncatedText(dl, "Open & Scan", pos + new Vector2(0f, -4.5f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.94f);
                                DrawCenteredTruncatedText(dl, "First time", pos + new Vector2(0f, 9.5f * radiusRatio),
                                    WheelTheme.ToU32(friendAccent, 0.86f * oAlpha), maxW * 0.88f, effectiveLabelScale * 0.80f);
                            }
                        }
                        else if (activeReg.IsGearsetRole && i < activeReg.Gearsets.Count)
                        {
                            var gs = activeReg.Gearsets[i];
                            Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? jobWrap = null;
                            bool hasJobIcon = config.ShowIcons && radiusRatio >= 0.55f && gs.JobIconId > 0 &&
                                              invoker.TryGetGameIconWrap(gs.JobIconId, out jobWrap) && jobWrap != null;
                            if (hasJobIcon && jobWrap != null)
                            {
                                float half = Math.Clamp(10.5f * effectiveIconScale, 6f, 20f);
                                Vector2 iPos = pos + new Vector2(0f, -15.5f * radiusRatio);
                                dl.AddImageRounded(jobWrap.Handle, iPos - new Vector2(half, half), iPos + new Vector2(half, half),
                                    Vector2.Zero, Vector2.One, WheelTheme.ToU32(1f, 1f, 1f, (0.90f + 0.10f * h) * oAlpha), 4f);
                                DrawCenteredTruncatedText(dl, gs.Name, pos + new Vector2(0f, 0.5f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.90f);
                                string ilvlText = gs.IsCurrent ? $"★ i{gs.ItemLevel}" : $"i{gs.ItemLevel}";
                                uint subCol = gs.IsCurrent
                                    ? WheelTheme.ToU32(WheelTheme.OnlineDot, oAlpha)
                                    : WheelTheme.ToU32(gearsetAccent, (0.85f + 0.15f * h) * oAlpha);
                                DrawCenteredTruncatedText(dl, ilvlText, pos + new Vector2(0f, 13.5f * radiusRatio), subCol, maxW * 0.88f, effectiveLabelScale * 0.78f);
                            }
                            else
                            {
                                DrawCenteredTruncatedText(dl, gs.Name, pos + new Vector2(0f, -4.5f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.92f);
                                string ilvlText = $"{gs.JobAbbrev} · i{gs.ItemLevel}";
                                uint subCol = gs.IsCurrent
                                    ? WheelTheme.ToU32(WheelTheme.OnlineDot, oAlpha)
                                    : WheelTheme.ToU32(gearsetAccent, (0.85f + 0.15f * h) * oAlpha);
                                DrawCenteredTruncatedText(dl, ilvlText, pos + new Vector2(0f, 9.5f * radiusRatio), subCol, maxW * 0.88f, effectiveLabelScale * 0.80f);
                            }
                        }
                        else
                        {
                            var aeth = activeReg.Aetherytes[i];
                            string shortName = ShortenOuterAetheryteName(aeth);
                            uint costCol = aeth.GilCost == 0
                                ? WheelTheme.ToU32(WheelTheme.OnlineDot, 0.92f * oAlpha)
                                : WheelTheme.ToU32(pal.GilColor, (0.88f + 0.12f * h) * oAlpha);

                            bool drawAethIcon = config.ShowIcons && iconFont != null && radiusRatio >= 0.60f;
                            if (drawAethIcon && iconFont != null)
                            {
                                int glyphCode = aeth.HouseKind switch
                                {
                                    AetheryteHouseKind.Apartment => 0xF1AD, // Building
                                    AetheryteHouseKind.PrivateHouse or AetheryteHouseKind.FcHouse or AetheryteHouseKind.SharedHouse => 0xF015, // Home
                                    _ => aeth.IsMainCity ? 0xF1AD : 0xF3A5, // City Building vs Field Crystal (Gem)
                                };
                                string aGlyph = WheelTheme.CodepointToUtf8(glyphCode);
                                using (iconFont.Push())
                                {
                                    var font = ImGui.GetFont();
                                    float baseSize = ImGui.GetFontSize();
                                    float scaledSize = Math.Clamp(baseSize * effectiveIconScale * 0.76f, 9f, 22f);
                                    float ratio = scaledSize / MathF.Max(1f, baseSize);
                                    Vector2 sz = ImGui.CalcTextSize(aGlyph) * ratio;
                                    uint aIconCol = isHov
                                        ? WheelTheme.ToU32(pal.HoverText, oAlpha)
                                        : WheelTheme.ToU32(outerAccent, 0.94f * oAlpha);
                                    dl.AddText(font, scaledSize, pos + new Vector2(0f, -15.5f * radiusRatio) - sz * 0.5f, aIconCol, aGlyph);
                                }
                                DrawCenteredTruncatedText(dl, shortName, pos + new Vector2(0f, -1.0f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.91f);
                                DrawCenteredTruncatedText(dl, aeth.CostText, pos + new Vector2(0f, 12.5f * radiusRatio), costCol, maxW * 0.88f, effectiveLabelScale * 0.79f);
                            }
                            else
                            {
                                DrawCenteredTruncatedText(dl, shortName, pos + new Vector2(0f, -4.5f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.94f);
                                DrawCenteredTruncatedText(dl, aeth.CostText, pos + new Vector2(0f, 9.5f * radiusRatio), costCol, maxW * 0.88f, effectiveLabelScale * 0.80f);
                            }
                        }
                    }
                }
            }
        }

        // 3. Inner Ring (FFXIV Regions)
        if (regCount > 0)
        {
            float rStep = MathF.Tau / regCount;
            float rHalfGap = MathF.Min(rStep * 0.22f, config.SliceGapDeg * (MathF.PI / 180f) * 0.5f);
            int rSegs = Math.Clamp(72 / regCount, 8, 28);

            for (int i = 0; i < regCount; i++)
            {
                var reg = regions[i];
                bool isMuted = reg.IsMuted;
                float h = isMuted ? 0f : (i < innerHoverAnims.Length ? innerHoverAnims[i] : (i == lockedRegionIdx ? 1f : 0f));
                bool isLocked = !isMuted && i == lockedRegionIdx;

                float aMid = -MathF.PI * 0.5f + i * rStep;
                float a0 = aMid - rStep * 0.5f + rHalfGap;
                float a1 = aMid + rStep * 0.5f - rHalfGap;

                Vector4 mutedCol = new(0.46f, 0.50f, 0.58f, 1.00f);
                bool useExpTint = !isMuted && colorByExpansion && !reg.IsFriendEstateDetail && !reg.IsGearsetRole;
                Vector4 regAccent = isMuted
                    ? mutedCol
                    : (reg.IsHomeAndFavs
                        ? primaryAccent
                        : (reg.IsFriendEstateDetail
                            ? friendAccent
                            : (reg.IsGearsetRole
                                ? gearsetAccent
                                : (colorByExpansion
                                    ? WheelTheme.GetExpansionAccent(reg.ExVersionId, pal.IsLight, aetherAccent)
                                    : aetherAccent))));
                float rIn = rInner + 1.5f * radiusRatio;
                float rOut = rMid + (isLocked && hoveredAethIdx < 0 ? 3.5f * radiusRatio * h : 0f);

                float baseTint = useExpTint ? (pal.IsLight ? 0.08f : 0.10f) : 0f;
                float wash = baseTint + pal.HoverWash * h;
                float fillR = isMuted ? pal.SliceFill.X * 0.85f : (pal.IsLight ? (pal.SliceFill.X * (1f - wash) + regAccent.X * wash) : (pal.SliceFill.X + regAccent.X * wash));
                float fillG = isMuted ? pal.SliceFill.Y * 0.85f : (pal.IsLight ? (pal.SliceFill.Y * (1f - wash) + regAccent.Y * wash) : (pal.SliceFill.Y + regAccent.Y * wash));
                float fillB = isMuted ? pal.SliceFill.Z * 0.85f : (pal.IsLight ? (pal.SliceFill.Z * (1f - wash) + regAccent.Z * wash) : (pal.SliceFill.Z + regAccent.Z * wash));
                float fillA = isMuted
                    ? Math.Clamp(bgAlpha * pal.FillAlphaMul * 0.72f, 0f, 0.85f)
                    : Math.Clamp(bgAlpha * pal.FillAlphaMul + (pal.FillAlphaMul < 0.5f ? 0.24f : 0.08f) * h * ease, 0f, 0.96f);

                DrawAnnularWedgeFilled(dl, center, rIn, rOut, a0, a1, rSegs,
                    WheelTheme.ToU32(fillR, fillG, fillB, fillA));

                uint borderCol = isMuted
                    ? WheelTheme.ToU32(0.50f, 0.54f, 0.62f, (i == hoveredMutedIdx ? 0.24f : 0.09f) * ease)
                    : (isLocked
                        ? WheelTheme.ToU32(regAccent, 0.92f * ease)
                        : (useExpTint
                            ? WheelTheme.ToU32(regAccent, 0.44f * ease)
                            : WheelTheme.ToU32(pal.Border, ease)));
                DrawAnnularWedgeOutline(dl, center, rIn, rOut, a0, a1, rSegs, borderCol, isLocked ? MathF.Max(1.5f, pal.BorderThickness + 0.35f) : pal.BorderThickness);

                if (h > 0.03f)
                {
                    DrawArcStroke(dl, center, rOut - 1f, a0 + 0.015f, a1 - 0.015f, rSegs,
                        WheelTheme.ToU32(regAccent, 0.95f * h * ease), 2.5f * radiusRatio);
                }
                else if (useExpTint)
                {
                    DrawArcStroke(dl, center, rOut - 1f, a0 + 0.018f, a1 - 0.018f, rSegs,
                        WheelTheme.ToU32(regAccent, 0.46f * ease), 1.6f * radiusRatio);
                }

                // Subtle dwell progress arc when intentionally holding over another region to switch
                if (i == pendingRegionIdx && pendingSwitchProgress > 0.05f)
                {
                    float pSpan = (a1 - a0) * pendingSwitchProgress;
                    DrawArcStroke(dl, center, rOut - 1f, aMid - pSpan * 0.5f, aMid + pSpan * 0.5f, Math.Max(6, rSegs),
                        WheelTheme.ToU32(primaryAccent, 0.92f * ease), 2.6f * radiusRatio);
                }

                float rContent = rIn + (rOut - rIn) * 0.52f;
                Vector2 pos = center + new Vector2(MathF.Cos(aMid), MathF.Sin(aMid)) * rContent;
                uint fgCol = isMuted
                    ? WheelTheme.ToU32(0.55f, 0.59f, 0.66f, 0.44f * ease)
                    : (isLocked
                        ? WheelTheme.ToU32(pal.HoverText, ease)
                        : WheelTheme.ToU32(pal.Text, ease));

                Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? wrap = null;
                bool hasGameIcon = config.ShowIcons && radiusRatio >= 0.50f && reg.IconId > 0 &&
                                   invoker.TryGetGameIconWrap(reg.IconId, out wrap) && wrap != null;
                bool hasFaIcon = !hasGameIcon && config.ShowIcons && radiusRatio >= 0.50f &&
                                 reg.FontAwesomeIcon > 0 && iconFont != null;

                float maxW = ComputeMaxLabelWidth(rContent, rStep, regCount);
                if (hasGameIcon && wrap != null)
                {
                    float half = Math.Clamp(11.5f * effectiveIconScale, 6f, 22f);
                    Vector2 iPos = pos + new Vector2(0f, -9f * radiusRatio);
                    uint imgTint = isMuted
                        ? WheelTheme.ToU32(0.55f, 0.55f, 0.58f, 0.36f * ease)
                        : WheelTheme.ToU32(1f, 1f, 1f, (0.85f + 0.15f * h) * ease);
                    dl.AddImageRounded(wrap.Handle, iPos - new Vector2(half, half), iPos + new Vector2(half, half),
                        Vector2.Zero, Vector2.One, imgTint, 4.5f);
                    DrawCenteredTruncatedText(dl, reg.Name, pos + new Vector2(0f, 11f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.92f);
                }
                else if (hasFaIcon && iconFont != null)
                {
                    string glyph = WheelTheme.CodepointToUtf8(reg.FontAwesomeIcon);
                    Vector2 iPos = pos + new Vector2(0f, -9f * radiusRatio);
                    using (iconFont.Push())
                    {
                        var font = ImGui.GetFont();
                        float baseSize = ImGui.GetFontSize();
                        float scaledSize = Math.Clamp(baseSize * effectiveIconScale * (1f + 0.06f * h), 10f, 34f);
                        float ratio = scaledSize / MathF.Max(1f, baseSize);
                        Vector2 sz = ImGui.CalcTextSize(glyph) * ratio;
                        uint faCol = isMuted
                            ? WheelTheme.ToU32(0.52f, 0.56f, 0.64f, 0.38f * ease)
                            : (isLocked
                                ? WheelTheme.ToU32(1f, 1f, 1f, ease)
                                : WheelTheme.ToU32(regAccent, (0.86f + 0.14f * h) * ease));
                        dl.AddText(font, scaledSize, iPos - sz * 0.5f, faCol, glyph);
                    }
                    DrawCenteredTruncatedText(dl, reg.Name, pos + new Vector2(0f, 11f * radiusRatio), fgCol, maxW, effectiveLabelScale * 0.92f);
                }
                else if (radiusRatio >= 0.50f)
                {
                    DrawCenteredTruncatedText(dl, reg.Name, pos, fgCol, maxW, effectiveLabelScale * 0.94f);
                }
            }
        }

        // 4. Center Hub
        float rHub = MathF.Max(16f, rInner - 4f * radiusRatio);
        dl.AddCircleFilled(center, rHub, WheelTheme.ToU32(pal.HubFill, Math.Clamp(bgAlpha * pal.HubAlphaMul + 0.07f, 0f, 0.96f)), 48);
        dl.AddCircle(center, rHub, WheelTheme.ToU32(pal.Border, 1.25f * ease), 48, MathF.Max(1.1f, pal.BorderThickness));

        // 5. Subtle Flick Guide (matches active region / expansion / friend / gearset accent)
        if (config.ShowFlickGuide && pointerPos.HasValue && lockedRegionIdx >= 0 && lockedRegionIdx < regCount)
        {
            Vector2 delta = pointerPos.Value - center;
            float dist = delta.Length();
            if (dist > rHub + 4f)
            {
                var guideReg = regions[lockedRegionIdx];
                Vector4 guideAccent = guideReg.IsFriendEstateDetail
                    ? friendAccent
                    : (guideReg.IsGearsetRole
                        ? gearsetAccent
                        : (guideReg.IsHomeAndFavs
                            ? primaryAccent
                            : (colorByExpansion
                                ? WheelTheme.GetExpansionAccent(guideReg.ExVersionId, pal.IsLight, aetherAccent)
                                : aetherAccent)));

                Vector2 dir = delta / dist;
                Vector2 lineStart = center + dir * (rHub + 2f);
                float maxGuide = hoveredAethIdx >= 0 ? rOuterOutFull + 24f * radiusRatio : rMid + 14f * radiusRatio;
                Vector2 lineEnd = center + dir * MathF.Min(dist, maxGuide);
                dl.AddLine(lineStart, lineEnd, WheelTheme.ToU32(guideAccent, 0.36f * ease), 1.4f);
                dl.AddCircleFilled(lineEnd, 3.0f * radiusRatio, WheelTheme.ToU32(guideAccent, 0.86f * ease), 12);
            }
        }

        // 6. Center Hub Info
        if (config.ShowCenterInfo && radiusRatio >= 0.52f)
        {
            float hubScale = Math.Clamp(effectiveLabelScale, 0.74f, 1.08f);
            uint titleCol = WheelTheme.ToU32(pal.HoverText, ease);
            uint subCol = WheelTheme.ToU32(pal.SubText, ease);

            if (lockedRegionIdx >= 0 && lockedRegionIdx < regCount &&
                hoveredAethIdx >= 0 && hoveredAethIdx < regions[lockedRegionIdx].ItemCount)
            {
                var lockedReg = regions[lockedRegionIdx];
                if (lockedReg.IsFriendEstateDetail && lockedReg.FriendOwner != null)
                {
                    var estates = lockedReg.FriendOwner.CachedEstates;
                    if (estates.Count > 0 && hoveredAethIdx < estates.Count)
                    {
                        var est = estates[hoveredAethIdx];
                        DrawCenteredTruncatedText(dl, est.ShortLabel, center + new Vector2(0f, -7f * radiusRatio), titleCol, rHub * 1.78f, hubScale);
                        DrawCenteredTruncatedText(dl, est.CostText, center + new Vector2(0f, 9f * radiusRatio),
                            est.GilCost == 0 ? WheelTheme.ToU32(WheelTheme.OnlineDot, ease) : WheelTheme.ToU32(pal.GilColor, ease), rHub * 1.65f, hubScale * 0.88f);
                    }
                    else
                    {
                        DrawCenteredTruncatedText(dl, lockedReg.Name, center + new Vector2(0f, -7f * radiusRatio), titleCol, rHub * 1.78f, hubScale);
                        DrawCenteredTruncatedText(dl, "Open & Cache", center + new Vector2(0f, 9f * radiusRatio),
                            WheelTheme.ToU32(friendAccent, ease), rHub * 1.65f, hubScale * 0.86f);
                    }
                }
                else if (lockedReg.IsGearsetRole && hoveredAethIdx < lockedReg.Gearsets.Count)
                {
                    var gs = lockedReg.Gearsets[hoveredAethIdx];
                    DrawCenteredTruncatedText(dl, gs.Name, center + new Vector2(0f, -7f * radiusRatio), titleCol, rHub * 1.78f, hubScale);
                    string gsSub = gs.IsCurrent ? $"{gs.JobAbbrev} · Equipped" : $"{gs.JobAbbrev} · iLvl {gs.ItemLevel}";
                    DrawCenteredTruncatedText(dl, gsSub, center + new Vector2(0f, 9f * radiusRatio),
                        gs.IsCurrent ? WheelTheme.ToU32(WheelTheme.OnlineDot, ease) : WheelTheme.ToU32(gearsetAccent, ease), rHub * 1.68f, hubScale * 0.86f);
                }
                else
                {
                    var aeth = lockedReg.Aetherytes[hoveredAethIdx];
                    DrawCenteredTruncatedText(dl, ShortenOuterAetheryteName(aeth), center + new Vector2(0f, -7f * radiusRatio), titleCol, rHub * 1.78f, hubScale);
                    DrawCenteredTruncatedText(dl, aeth.CostText, center + new Vector2(0f, 9f * radiusRatio),
                        aeth.GilCost == 0 ? WheelTheme.ToU32(WheelTheme.OnlineDot, ease) : WheelTheme.ToU32(WheelTheme.GilYellow, ease), rHub * 1.65f, hubScale * 0.88f);
                }
            }
            else if (lockedRegionIdx >= 0 && lockedRegionIdx < regCount && !regions[lockedRegionIdx].IsMuted)
            {
                var reg = regions[lockedRegionIdx];
                DrawCenteredTruncatedText(dl, reg.Name, center + new Vector2(0f, -7f * radiusRatio), titleCol, rHub * 1.75f, hubScale);
                string countText = reg.IsFriendEstateDetail
                    ? (reg.FriendOwner != null && reg.FriendOwner.CachedEstates.Count > 0 ? $"{reg.FriendOwner.CachedEstates.Count} estates →" : "Open & Scan →")
                    : (reg.IsGearsetRole ? $"{reg.ItemCount} sets →" : $"{reg.ItemCount} spots →");
                DrawCenteredTruncatedText(dl, countText, center + new Vector2(0f, 9f * radiusRatio), subCol, rHub * 1.65f, hubScale * 0.86f);
            }
            else if (hoveredMutedIdx >= 0 && hoveredMutedIdx < regCount)
            {
                var mutedReg = regions[hoveredMutedIdx];
                uint mutedTitle = WheelTheme.ToU32(0.72f, 0.76f, 0.84f, 0.82f * ease);
                uint mutedSub = WheelTheme.ToU32(0.56f, 0.60f, 0.68f, 0.78f * ease);
                DrawCenteredTruncatedText(dl, mutedReg.Name, center + new Vector2(0f, -7f * radiusRatio), mutedTitle, rHub * 1.75f, hubScale);
                string reason = string.IsNullOrWhiteSpace(mutedReg.MutedReason) ? "Other World" : mutedReg.MutedReason;
                DrawCenteredTruncatedText(dl, reason, center + new Vector2(0f, 9f * radiusRatio), mutedSub, rHub * 1.70f, hubScale * 0.82f);
            }
            else
            {
                DrawCenteredTruncatedText(dl, ringName, center + new Vector2(0f, -9f * radiusRatio), titleCol, rHub * 1.70f, hubScale);
                string hint = totalSubPages > 1 ? $"Page {subPage + 1}/{totalSubPages}" : "Pick Region";
                DrawCenteredTruncatedText(dl, hint, center + new Vector2(0f, 6.5f * radiusRatio), subCol, rHub * 1.55f, hubScale * 0.85f);

                if (totalSubPages > 1)
                {
                    float spacing = 7.5f * radiusRatio;
                    float startX = center.X - (totalSubPages - 1) * spacing * 0.5f;
                    float dotY = center.Y + rHub * 0.58f;
                    for (int d = 0; d < totalSubPages; d++)
                    {
                        bool active = d == subPage;
                        uint dc = active
                            ? WheelTheme.ToU32(aetherAccent, ease)
                            : WheelTheme.ToU32(0.66f, 0.72f, 0.84f, 0.35f * ease);
                        dl.AddCircleFilled(new Vector2(startX + d * spacing, dotY), active ? 2.5f : 1.8f, dc, 10);
                    }
                }
            }
        }
    }

    private static string ShortenOuterAetheryteName(AetheryteSnapshot a) => a.HouseKind switch
    {
        AetheryteHouseKind.PrivateHouse => "My House",
        AetheryteHouseKind.FcHouse      => "FC House",
        AetheryteHouseKind.Apartment    => "Apartment",
        AetheryteHouseKind.SharedHouse  => "Shared House",
        _ when a.DisplayName.StartsWith("Limsa Lominsa", StringComparison.OrdinalIgnoreCase)   => "Limsa",
        _ when a.DisplayName.StartsWith("New Gridania", StringComparison.OrdinalIgnoreCase)    => "Gridania",
        _ when a.DisplayName.StartsWith("Ul'dah", StringComparison.OrdinalIgnoreCase)          => "Ul'dah",
        _ when a.DisplayName.StartsWith("The Gold Saucer", StringComparison.OrdinalIgnoreCase) => "Gold Saucer",
        _ => a.DisplayName,
    };

    private WheelPage? GetActivePage(WheelConfig config)
    {
        if (config.Pages.Count == 0)
            return null;

        if (_currentPageIndex < 0 || _currentPageIndex >= config.Pages.Count)
            _currentPageIndex = 0;

        return config.Pages[_currentPageIndex];
    }
}
