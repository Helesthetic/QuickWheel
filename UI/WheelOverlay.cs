using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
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
    private Vector2 _center;
    private int _currentPageIndex;
    private int _hoveredIndex = -1;
    private int _prevHoveredIndex = -1;
    private float _openAnim;
    private float _hoverSwitchTimer;
    private float _hoverSwitchCooldown;
    private readonly float[] _hoverAnims = new float[16];

    public bool IsOpen => _isOpen;
    public int CurrentPageIndex => _currentPageIndex;

    public WheelOverlay(PluginInvoker invoker, IFontHandle iconFont)
    {
        _invoker = invoker;
        _iconFont = iconFont;
    }

    public void Open(WheelConfig config, bool isGpose, int forcedPageIndex = -1)
    {
        config.EnsureDefaults();
        _invoker.RefreshCache(force: true);

        if (forcedPageIndex >= 0 && forcedPageIndex < config.Pages.Count)
            _currentPageIndex = forcedPageIndex;
        else if (config.AutoSwitchGposePage && isGpose && config.GposePageIndex >= 0 && config.GposePageIndex < config.Pages.Count)
            _currentPageIndex = config.GposePageIndex;
        else if (config.RememberLastPage && config.ActivePageIndex >= 0 && config.ActivePageIndex < config.Pages.Count)
            _currentPageIndex = config.ActivePageIndex;
        else
            _currentPageIndex = 0;

        var vp = ImGui.GetMainViewport();
        float pad = config.OuterRadius + 24f;
        Vector2 rawCenter = config.SpawnOrigin == WheelSpawnOrigin.AtCursor
            ? ImGui.GetMousePos()
            : vp.Pos + vp.Size * 0.5f;

        _center = new Vector2(
            Math.Clamp(rawCenter.X, vp.Pos.X + pad, vp.Pos.X + MathF.Max(pad, vp.Size.X - pad)),
            Math.Clamp(rawCenter.Y, vp.Pos.Y + pad, vp.Pos.Y + MathF.Max(pad, vp.Size.Y - pad)));

        _hoveredIndex = -1;
        _prevHoveredIndex = -1;
        _hoverSwitchTimer = 0f;
        _hoverSwitchCooldown = 0.20f;
        Array.Clear(_hoverAnims);
        _openAnim = config.AnimationSpeed <= 0.01f ? 1f : 0.08f;
        _isOpen = true;
    }

    public void Close(WheelConfig? config = null, bool playCancelSound = false)
    {
        if (_isOpen && playCancelSound && config != null)
            _invoker.GameBridge.PlayUiSound(GameBridge.SoundCancel, config.EnableUiSounds);

        _isOpen = false;
        _hoveredIndex = -1;
        _prevHoveredIndex = -1;
        _hoverSwitchTimer = 0f;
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
        Array.Clear(_hoverAnims);
        if (config.AnimationSpeed > 0.01f)
            _openAnim = MathF.Min(_openAnim, 0.58f);

        if (playSound)
            _invoker.GameBridge.PlayUiSound(GameBridge.SoundSwitchRing, config.EnableUiSounds);
    }

    /// <summary>
    /// Called when the user releases the hold-to-open hotkey.
    /// Executes the hovered slice (if any) and closes the wheel.
    /// </summary>
    public void ConfirmAndClose(WheelConfig config)
    {
        if (!_isOpen)
            return;

        var page = GetActivePage(config);
        int selected = _hoveredIndex;
        _isOpen = false;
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

    public void Draw(WheelConfig config, bool reducedMotion, Action saveConfig)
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
                _openAnim = MathF.Max(0f, _openAnim - dt * config.AnimationSpeed * 1.35f);

            if (_openAnim <= 0.001f)
                return;
        }

        var page = GetActivePage(config);
        if (page == null || page.Slots.Count == 0)
        {
            _isOpen = false;
            return;
        }

        var io = ImGui.GetIO();
        Vector2 mouse = io.MousePos;
        float hoverSwitchProgress = 0f;

        if (_isOpen)
        {
            // Cancel on ESC
            if (ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                Close(config, playCancelSound: true);
                return;
            }

            // Compute polar hovered slice (O(1), infinite flick distance outside deadzone!)
            _hoveredIndex = HitTestSlice(_center, mouse, config.InnerRadius * 0.88f, page.Slots.Count);

            if (_hoveredIndex != _prevHoveredIndex)
            {
                _hoverSwitchTimer = 0f;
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
            else
            {
                _hoverSwitchTimer = 0f;
            }

            // Capture mouse clicks & scroll wheel over the wheel area
            float capRadius = config.OuterRadius + 28f;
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
                // Scroll wheel to cycle pages
                if (config.AllowScrollPageSwitch && config.Pages.Count > 1)
                {
                    float wheelDelta = io.MouseWheel;
                    if (wheelDelta > 0.1f)
                    {
                        SwitchPage(config, _currentPageIndex - 1, playSound: true);
                        saveConfig();
                    }
                    else if (wheelDelta < -0.1f)
                    {
                        SwitchPage(config, _currentPageIndex + 1, playSound: true);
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
            radiusOverride: -1f,
            pointerPos: _isOpen ? mouse : null,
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
        float bgAlpha = config.BackgroundOpacity * alphaFactor;

        // 1. Soft Ambient Dark Halo (3 lightweight concentric rings)
        dl.AddCircleFilled(center, rOuterBase + 16f * radiusRatio, WheelTheme.ToU32(0.02f, 0.025f, 0.04f, 0.14f * alphaFactor), 64);
        dl.AddCircleFilled(center, rOuterBase + 8f * radiusRatio,  WheelTheme.ToU32(0.02f, 0.025f, 0.04f, 0.24f * alphaFactor), 64);
        dl.AddCircleFilled(center, rOuterBase + 2f * radiusRatio,  WheelTheme.ToU32(0.03f, 0.035f, 0.055f, 0.34f * alphaFactor), 64);

        float step = MathF.Tau / count;
        float halfGapRad = MathF.Min(step * 0.22f, config.SliceGapDeg * (MathF.PI / 180f) * 0.5f);
        int arcSegments = Math.Clamp(72 / count, 8, 28);

        float effectiveIconScale = config.IconScale * radiusRatio;
        float effectiveLabelScale = config.LabelScale * MathF.Min(1f, radiusRatio * 1.05f);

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

            Vector4 sliceAccent = slot.UseCustomColor ? slot.CustomColor : config.AccentColor;
            bool available = invoker == null || invoker.IsSlotAvailable(slot, config);

            // Base obsidian dark glass + subtle accent wash on hover
            float fillR = 0.068f + sliceAccent.X * 0.24f * h;
            float fillG = 0.078f + sliceAccent.Y * 0.24f * h;
            float fillB = 0.106f + sliceAccent.Z * 0.24f * h;
            float fillA = Math.Clamp(bgAlpha + 0.08f * h, 0f, 0.96f);

            DrawAnnularWedgeFilled(dl, center, rIn, rOut, a0, a1, arcSegments,
                WheelTheme.ToU32(fillR, fillG, fillB, fillA));

            // Subtle frosted top specular sheen along outer 22% band
            float sheenAlpha = (0.045f + 0.09f * h) * alphaFactor;
            DrawAnnularWedgeFilled(dl, center, rOut - (rOut - rIn) * 0.22f, rOut, a0, a1, arcSegments,
                WheelTheme.ToU32(
                    0.78f + sliceAccent.X * 0.22f * h,
                    0.85f + sliceAccent.Y * 0.15f * h,
                    1.00f * (1f - 0.12f * h) + sliceAccent.Z * 0.12f * h,
                    sheenAlpha));

            // Hairline border around wedge
            uint borderCol = isHovered
                ? WheelTheme.ToU32(sliceAccent.X * 0.55f + 0.45f, sliceAccent.Y * 0.55f + 0.45f, sliceAccent.Z * 0.55f + 0.45f, 0.72f * alphaFactor)
                : WheelTheme.ToU32(0.75f, 0.84f, 1.00f, 0.13f * alphaFactor);
            DrawAnnularWedgeOutline(dl, center, rIn, rOut, a0, a1, arcSegments, borderCol, isHovered ? 1.4f : 1.0f);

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
                ? WheelTheme.ToU32(1f, 1f, 1f, 1f * alphaFactor)
                : WheelTheme.ToU32(0.90f, 0.93f, 0.98f, 0.90f * availMul * alphaFactor);
            uint iconCol = isHovered
                ? WheelTheme.ToU32(sliceAccent.X * 0.35f + 0.65f, sliceAccent.Y * 0.35f + 0.65f, sliceAccent.Z * 0.35f + 0.65f, alphaFactor)
                : WheelTheme.ToU32(0.84f, 0.88f, 0.96f, 0.86f * availMul * alphaFactor);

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
                    WheelActionType.GameCommand => new Vector4(0.68f, 0.58f, 1.00f, 1.00f),
                    WheelActionType.Teleport    => available ? new Vector4(0.28f, 0.90f, 1.00f, 1.00f) : WheelTheme.OfflineDot,
                    _ => available ? WheelTheme.OnlineDot : WheelTheme.OfflineDot,
                };
                dl.AddCircleFilled(dotPos, 2.3f * radiusRatio, WheelTheme.ToU32(dotBase, (0.70f + 0.30f * h) * alphaFactor), 12);
            }
        }

        // 4. Minimalist Dark Glass Center Hub
        float rHub = MathF.Max(16f, rInnerBase - 4f * radiusRatio);
        dl.AddCircleFilled(center, rHub, WheelTheme.ToU32(0.055f, 0.064f, 0.088f, Math.Clamp(bgAlpha + 0.06f, 0f, 0.96f)), 48);
        dl.AddCircle(center, rHub, WheelTheme.ToU32(0.76f, 0.85f, 1.00f, 0.16f * alphaFactor), 48, 1.1f);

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
                uint titleCol = WheelTheme.ToU32(0.97f, 0.98f, 1.00f, alphaFactor);
                uint subCol = WheelTheme.ToU32(0.64f, 0.70f, 0.80f, 0.88f * alphaFactor);

                DrawCenteredTruncatedText(dl, hovSlot.Label, center + new Vector2(0f, -6f * radiusRatio), titleCol, rHub * 1.75f, hubTextScale);

                string sub = invoker != null
                    ? invoker.GetSlotCenterSubtitle(hovSlot)
                    : hovSlot.ActionType.ToString();
                DrawCenteredTruncatedText(dl, sub, center + new Vector2(0f, 9.5f * radiusRatio), subCol, rHub * 1.65f, hubTextScale * 0.88f);
            }
            else
            {
                uint titleCol = WheelTheme.ToU32(0.90f, 0.93f, 0.98f, 0.92f * alphaFactor);
                uint subCol = WheelTheme.ToU32(0.58f, 0.64f, 0.75f, 0.78f * alphaFactor);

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
                            ? WheelTheme.ToU32(config.AccentColor, alphaFactor)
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
        if (segments < 1 || a1 <= a0)
            return;

        float da = (a1 - a0) / segments;
        float prevCos = MathF.Cos(a0);
        float prevSin = MathF.Sin(a0);

        for (int i = 1; i <= segments; i++)
        {
            float a = a0 + i * da;
            float c = MathF.Cos(a);
            float s = MathF.Sin(a);

            Vector2 pIn0  = center + new Vector2(prevCos * rInner, prevSin * rInner);
            Vector2 pOut0 = center + new Vector2(prevCos * rOuter, prevSin * rOuter);
            Vector2 pOut1 = center + new Vector2(c * rOuter, s * rOuter);
            Vector2 pIn1  = center + new Vector2(c * rInner, s * rInner);

            dl.AddQuadFilled(pIn0, pOut0, pOut1, pIn1, col);

            prevCos = c;
            prevSin = s;
        }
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

    private WheelPage? GetActivePage(WheelConfig config)
    {
        if (config.Pages.Count == 0)
            return null;

        if (_currentPageIndex < 0 || _currentPageIndex >= config.Pages.Count)
            _currentPageIndex = 0;

        return config.Pages[_currentPageIndex];
    }
}
