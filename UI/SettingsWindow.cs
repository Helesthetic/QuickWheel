using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using QuickWheel.Core;

namespace QuickWheel.UI;

public sealed class SettingsWindow
{
    private readonly WheelConfig _config;
    private readonly PluginInvoker _invoker;
    private readonly HotkeyController _hotkeys;
    private readonly GamepadController _gamepad;
    private readonly IFontHandle _iconFont;
    private readonly Action _saveConfig;
    private readonly Action _openWheelNow;

    private int _editPageIndex;
    private int _editSlotIndex;
    private int _comboPickerStepIdx = -1;
    private string _pluginSearch = string.Empty;
    private string _commandSearch = string.Empty;
    private string _aetheryteSearch = string.Empty;
    private string _friendSearch = string.Empty;
    private string _newPageName = string.Empty;
    private string _importBuffer = string.Empty;
    private string _importExportStatus = string.Empty;
    private bool _importExportError;
    private readonly float[] _previewHoverAnims = new float[16];
    private readonly List<TeleportRegionGroup> _previewAtlasRegions = [];
    private int _previewAtlasSubPage;
    private int _previewAtlasRegionIdx;
    private int _friendIconEditIdx = -1;
    private CollectibleKind _collectiblePickerKind = CollectibleKind.Emote;
    private string _collectibleSearch = string.Empty;
    private bool _collectibleUnlockedOnly = true;
    private float _windowAlpha;

    private static readonly (int Code, string Name)[] FriendIconPresets =
    [
        (0xF007, "User"),
        (0xF004, "Heart"),
        (0xF015, "Home"),
        (0xF005, "Star"),
        (0xF521, "Crown"),
        (0xF0C0, "Users"),
        (0xF1AD, "Apartment"),
        (0xF1B0, "Paw"),
        (0xF030, "Camera"),
        (0xF001, "Music"),
        (0xF06B, "Gift"),
        (0xF3A5, "Gem"),
        (0xF0F4, "Coffee"),
        (0xF0D0, "Magic"),
        (0xF14E, "Compass"),
        (0xF02E, "Bookmark"),
    ];

    public bool IsOpen { get; set; }

    private static readonly (int Code, string Name)[] CuratedIcons =
    [
        (0,      "Auto Monogram"),
        (0xF12E, "Puzzle / Plugin"),
        (0xF0EB, "Lightbulb"),
        (0xF030, "Camera"),
        (0xF1B2, "Cube / 3D"),
        (0xF53F, "Palette"),
        (0xF553, "Outfit / T-Shirt"),
        (0xF008, "Film / GPose"),
        (0xF183, "Pose / Character"),
        (0xF013, "Gear / Config"),
        (0xF1DE, "Sliders"),
        (0xF0D0, "Magic Wand"),
        (0xF0E7, "Bolt / Combo"),
        (0xF005, "Star"),
        (0xF004, "Heart"),
        (0xF015, "Home"),
        (0xF14E, "Compass"),
        (0xF0AD, "Wrench"),
        (0xF5FD, "Layers"),
        (0xF120, "Terminal"),
        (0xF06E, "Eye"),
        (0xF521, "Crown"),
        (0xF3A5, "Gem"),
        (0xF02E, "Bookmark"),
        (0xF021, "Sync / Refresh"),
        (0xF04B, "Play"),
        (0xF03E, "Image"),
        (0xF11B, "Gamepad"),
        (0xF07C, "Folder"),
        (0xF007, "User"),
        (0xF0C0, "Users"),
        (0xF1E6, "Plug"),
    ];

    // Verified standard FFXIV UI / Action / MainCommand game icons
    private static readonly (uint IconId, string Name)[] CuratedGameIcons =
    [
        (66142u, "Group Pose (Camera)"),
        (66131u, "Idling Camera"),
        (66126u, "Gear Sets"),
        (60027u, "Glamour Prism"),
        (66151u, "Fashion Accessories"),
        (66135u, "Emotes"),
        (66136u, "Minion Guide"),
        (66137u, "Mount Guide"),
        (66101u, "Character"),
        (66105u, "Party"),
        (66111u, "Map"),
        (66130u, "User Macros"),
        (66133u, "System Config"),
        (66134u, "Character Config"),
        (111u,   "Teleport"),
        (112u,   "Return"),
        (104u,   "Sprint"),
        (66140u, "Portraits"),
        (66143u, "Adventurer Plate"),
        (66115u, "Orchestrion"),
    ];

    private static readonly (string Label, string Cmd, uint GameIcon, int FaIcon)[] GameCommandPresets =
    [
        ("GPose",       "/gpose",       66142u, 0xF030),
        ("Visor",       "/visor",       66101u, 0xF06E),
        ("Change Pose", "/cpose",       66135u, 0xF183),
        ("Sit",         "/sit",         66135u, 0xF007),
        ("Idle Cam",    "/icam",        66131u, 0xF008),
        ("Countdown",   "/countdown 5", 66130u, 0xF04B),
    ];

    public SettingsWindow(
        WheelConfig config,
        PluginInvoker invoker,
        HotkeyController hotkeys,
        GamepadController gamepad,
        IFontHandle iconFont,
        Action saveConfig,
        Action openWheelNow)
    {
        _config = config;
        _invoker = invoker;
        _hotkeys = hotkeys;
        _gamepad = gamepad;
        _iconFont = iconFont;
        _saveConfig = saveConfig;
        _openWheelNow = openWheelNow;
    }

    public void Draw(nint gameHwnd)
    {
        float dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0.001f, 0.05f);
        bool instant = _config.AnimationSpeed <= 0.01f;

        if (!IsOpen)
        {
            if (_hotkeys.IsRecording)
                _hotkeys.CancelRecording();

            if (instant)
                _windowAlpha = 0f;
            else
                _windowAlpha = MathF.Max(0f, _windowAlpha - dt * MathF.Max(9.5f, _config.AnimationSpeed * 1.15f));

            if (_windowAlpha <= 0.005f)
                return;
        }
        else
        {
            if (instant)
                _windowAlpha = 1f;
            else
                _windowAlpha = MathF.Min(1f, _windowAlpha + dt * MathF.Max(8.5f, _config.AnimationSpeed));

            if (_hotkeys.PollRecording(_config, gameHwnd))
                _saveConfig();
        }

        _config.EnsureDefaults();
        ClampSelection();

        float inv = 1f - _windowAlpha;
        float easedAlpha = 1f - inv * inv * inv;

        using var theme = WheelTheme.Push(_config.AccentColor);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(easedAlpha, 0.01f, 1f));

        ImGui.SetNextWindowSize(new Vector2(800f, 580f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(680f, 470f), new Vector2(1340f, 960f));

        ImGuiWindowFlags winFlags = IsOpen ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoInputs;
        bool open = IsOpen;
        if (ImGui.Begin("QuickWheel  ·  Radial Plugin Launcher###QuickWheelSettings", ref open, winFlags))
        {
            DrawHeaderBar();
            ImGui.Spacing();

            if (ImGui.BeginTabBar("##QuickWheelTabs"))
            {
                if (ImGui.BeginTabItem("Rings & Slots"))
                {
                    ImGui.Spacing();
                    DrawRingsAndSlotsTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Hotkey & Behavior"))
                {
                    ImGui.Spacing();
                    DrawHotkeyAndBehaviorTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Controller"))
                {
                    ImGui.Spacing();
                    DrawControllerTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Appearance"))
                {
                    ImGui.Spacing();
                    DrawAppearanceTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Import / Export"))
                {
                    ImGui.Spacing();
                    DrawImportExportTab();
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();

        if (IsOpen)
            IsOpen = open;
    }

    private void DrawHeaderBar()
    {
        bool enabled = _config.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            _config.Enabled = enabled;
            _saveConfig();
        }

        ImGui.SameLine(0f, 16f);
        ImGui.TextColored(WheelTheme.MutedText, $"Global: {HotkeyController.FormatHotkey(_config)}  ·  /wheel");

        float testBtnW = 112f;
        float rightX = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - testBtnW;
        if (rightX > ImGui.GetCursorPosX() + 12f)
            ImGui.SameLine(rightX);
        else
            ImGui.SameLine();

        if (ImGui.Button("Test Wheel", new Vector2(testBtnW, 0f)))
            _openWheelNow();
    }

    private void DrawRingsAndSlotsTab()
    {
        var page = _config.Pages[_editPageIndex];

        // Page Selector Bar
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Ring:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(165f);
        if (ImGui.BeginCombo("##RingSelector", page.Name))
        {
            for (int i = 0; i < _config.Pages.Count; i++)
            {
                bool sel = i == _editPageIndex;
                string hkTag = _config.Pages[i].HotkeyKeyCode > 0
                    ? $"  [{HotkeyController.FormatPageHotkey(_config.Pages[i])}]"
                    : string.Empty;
                string countTag = _config.Pages[i].IsFriendAtlas
                    ? "Friends"
                    : (_config.Pages[i].IsGearsetAtlas
                        ? "Gearsets"
                        : (_config.Pages[i].IsTeleportAtlas
                            ? "Atlas"
                            : _config.Pages[i].Slots.Count.ToString()));
                if (ImGui.Selectable($"{_config.Pages[i].Name} ({countTag}){hkTag}##ring_{i}", sel))
                {
                    _editPageIndex = i;
                    _editSlotIndex = 0;
                    _previewAtlasSubPage = 0;
                    _previewAtlasRegionIdx = 0;
                }
                if (sel) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Button("+ Ring"))
        {
            _newPageName = $"Ring {_config.Pages.Count + 1}";
            ImGui.OpenPopup("##NewRingPopup");
        }

        ImGui.SameLine();
        if (ImGui.Button("Rename"))
        {
            _newPageName = page.Name;
            ImGui.OpenPopup("##RenameRingPopup");
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(_config.Pages.Count <= 1);
        if (ImGui.Button("Delete"))
        {
            _config.Pages.RemoveAt(_editPageIndex);
            _config.EnsureDefaults();
            ClampSelection();
            _saveConfig();
            ImGui.EndDisabled();
            return;
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Auto-Fill Plugins"))
        {
            AutoFillCurrentPageFromInstalledPlugins(page);
            _saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Auto-populate this ring with up to 8 currently loaded Dalamud plugins that have a UI.");

        ImGui.SameLine();
        if (ImGui.Button("+ Teleport Atlas"))
        {
            CreateTeleportAtlasRing();
            _saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Create a 2-ring Teleport Atlas (Inner Ring = Unlocked Regions, Outer Ring = Aetherytes).");

        ImGui.SameLine();
        if (ImGui.Button("+ Friend Atlas"))
        {
            CreateFriendAtlasRing();
            _saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Create a 2-ring Friend Estate Atlas (Inner Ring = Friends, Outer Ring = Apartments / Private Estates + auto-teleport).");

        ImGui.SameLine();
        if (ImGui.Button("+ Gearset Atlas"))
        {
            CreateGearsetAtlasRing();
            _saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Create a 2-ring Job / Gearset Atlas (Inner Ring = Roles, Outer Ring = Your saved Gearsets with native Job Icons).");

        ImGui.SameLine();
        if (ImGui.Button("+ Quick TP Ring"))
        {
            CreateTeleportRingFromFavorites();
            _saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Create a single-ring Teleport menu from this character's Houses, Apartments, and Favorite Aetherytes.");

        // Per-Ring Dedicated Hotkey Strip
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(WheelTheme.MutedText, "Ring Hotkey:");
        ImGui.SameLine();
        bool recThisRing = _hotkeys.IsRecording && _hotkeys.RecordingPageIndex == _editPageIndex;
        ImGui.TextColored(page.HotkeyKeyCode > 0 ? _config.AccentColor : WheelTheme.MutedText,
            HotkeyController.FormatPageHotkey(page));
        ImGui.SameLine(0f, 10f);
        if (recThisRing)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(_config.AccentColor.X, _config.AccentColor.Y, _config.AccentColor.Z, 0.42f));
            if (ImGui.SmallButton("Press key / Mouse 3-5... (ESC cancel)"))
                _hotkeys.CancelRecording();
            ImGui.PopStyleColor();
        }
        else
        {
            if (ImGui.SmallButton("Bind Ring Key"))
                _hotkeys.StartRecordingForPage(_editPageIndex);
            if (page.HotkeyKeyCode > 0)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Clear##clearRingHk"))
                {
                    page.HotkeyKeyCode = 0;
                    page.HotkeyCtrl = false;
                    page.HotkeyAlt = false;
                    page.HotkeyShift = false;
                    _saveConfig();
                }
            }

            ImGui.SameLine(0f, 16f);
            bool ringDisableGpose = page.DisableInGpose;
            if (ImGui.Checkbox("Disable in GPose##ringDisGp", ref ringDisableGpose))
            {
                page.DisableInGpose = ringDisableGpose;
                _saveConfig();
            }

            ImGui.SameLine(0f, 14f);
            bool useRingColor = page.UseCustomAccent;
            if (ImGui.Checkbox("Ring Color##ringAccentEn", ref useRingColor))
            {
                page.UseCustomAccent = useRingColor;
                if (useRingColor && page.CustomAccentColor.W <= 0.01f)
                    page.CustomAccentColor = _config.AccentColor;
                _saveConfig();
            }
            if (page.UseCustomAccent)
            {
                ImGui.SameLine(0f, 6f);
                Vector4 ringCol = page.CustomAccentColor;
                if (ImGui.ColorEdit4("##ringAccentPick", ref ringCol, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
                {
                    ringCol.W = 1f;
                    page.CustomAccentColor = ringCol;
                    _saveConfig();
                }
            }
        }

        DrawRingNamePopups(page);

        ImGui.Separator();
        ImGui.Spacing();

        float availH = MathF.Max(260f, ImGui.GetContentRegionAvail().Y);

        if (page.IsFriendAtlas)
        {
            DrawFriendAtlasEditor(page, availH);
            return;
        }

        if (page.IsGearsetAtlas)
        {
            DrawGearsetAtlasEditor(page, availH);
            return;
        }

        if (page.IsTeleportAtlas)
        {
            DrawTeleportAtlasEditor(page, availH);
            return;
        }

        // Left Pane: Interactive Preview + Slot List
        ImGui.BeginChild("##WheelLeftPane", new Vector2(286f, availH), true);
        {
            DrawInteractivePreview(page);
            ImGui.Separator();
            ImGui.Spacing();
            DrawSlotList(page);
        }
        ImGui.EndChild();

        ImGui.SameLine();

        // Right Pane: Selected Slot Inspector
        ImGui.BeginChild("##WheelRightPane", new Vector2(0f, availH), true);
        {
            if (page.Slots.Count == 0)
            {
                ImGui.TextColored(WheelTheme.MutedText, "This ring has no slots yet. Click '+ Add' on the left to add one.");
            }
            else
            {
                ClampSelection();
                DrawSlotInspector(page, page.Slots[_editSlotIndex]);
            }
        }
        ImGui.EndChild();
    }

    private void DrawFriendAtlasEditor(WheelPage page, float availH)
    {
        int totalSubPages = WheelOverlay.BuildFriendAtlasVisiblePage(_config.AtlasFriends, ref _previewAtlasSubPage, _previewAtlasRegions, _invoker.GameBridge);

        if (_previewAtlasRegions.Count == 0)
            _previewAtlasRegionIdx = -1;
        else
            _previewAtlasRegionIdx = Math.Clamp(_previewAtlasRegionIdx, 0, _previewAtlasRegions.Count - 1);

        // Left Pane: Live 2-Ring Interactive Preview
        ImGui.BeginChild("##FriendAtlasPreviewPane", new Vector2(310f, availH), true);
        {
            float previewH = 260f;
            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 boxSize = new(ImGui.GetContentRegionAvail().X, previewH);
            Vector2 center = origin + boxSize * 0.5f;

            ImGui.InvisibleButton("##FriendAtlasPreviewCanvas", boxSize);
            bool hovered = ImGui.IsItemHovered();

            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + boxSize, WheelTheme.ToU32(0.045f, 0.052f, 0.072f, 0.72f), 6f);
            dl.AddRect(origin, origin + boxSize, WheelTheme.ToU32(0.98f, 0.56f, 0.72f, 0.18f), 6f);

            float previewOuter = MathF.Min(boxSize.X, boxSize.Y) * 0.45f;
            if (hovered && _previewAtlasRegions.Count > 0)
            {
                float totalNominal = _config.OuterRadius + WheelOverlay.AtlasOuterRingGap + WheelOverlay.AtlasOuterRingWidth;
                float ratio = previewOuter / MathF.Max(1f, totalNominal);
                float midR = _config.OuterRadius * ratio;
                float deadR = _config.InnerRadius * ratio * 0.88f;
                float dist = (ImGui.GetMousePos() - center).Length();
                if (dist >= deadR && dist <= midR + 6f)
                {
                    int hit = WheelOverlay.HitTestSlice(center, ImGui.GetMousePos(), deadR, _previewAtlasRegions.Count);
                    if (hit >= 0)
                        _previewAtlasRegionIdx = hit;
                }
            }

            if (_previewAtlasRegions.Count > 0)
            {
                WheelOverlay.DrawTeleportAtlasVisual(
                    dl,
                    center,
                    _config,
                    page.Name,
                    _previewAtlasRegions,
                    _previewAtlasSubPage,
                    totalSubPages,
                    _previewAtlasRegionIdx,
                    hoveredAethIdx: -1,
                    innerHoverAnims: ReadOnlySpan<float>.Empty,
                    outerHoverAnims: ReadOnlySpan<float>.Empty,
                    ease: 1f,
                    outerEase: 1f,
                    invoker: _invoker,
                    iconFont: _iconFont,
                    radiusOverride: previewOuter,
                    accentOverride: page.UseCustomAccent ? page.CustomAccentColor : null,
                    colorByExpansion: page.AtlasColorByExpansion && !page.UseCustomAccent);
            }
            else
            {
                string msg = "Add friends to preview";
                Vector2 sz = ImGui.CalcTextSize(msg);
                dl.AddText(center - sz * 0.5f, WheelTheme.ToU32(WheelTheme.MutedText), msg);
            }

            dl.AddText(origin + new Vector2(8f, 6f), WheelTheme.ToU32(0.98f, 0.68f, 0.80f, 0.78f), "Hover friend to preview estates");

            ImGui.Spacing();
            if (totalSubPages > 1)
            {
                if (ImGui.Button("< Prev"))
                    _previewAtlasSubPage = (_previewAtlasSubPage - 1 + totalSubPages) % totalSubPages;
                ImGui.SameLine();
                ImGui.TextColored(WheelTheme.MutedText, $"Page {_previewAtlasSubPage + 1} / {totalSubPages}");
                ImGui.SameLine();
                if (ImGui.Button("Next >"))
                    _previewAtlasSubPage = (_previewAtlasSubPage + 1) % totalSubPages;
            }
        }
        ImGui.EndChild();

        ImGui.SameLine();

        // Right Pane: Friend List + Scan Estates
        ImGui.BeginChild("##FriendAtlasInfoPane", new Vector2(0f, availH), true);
        {
            ImGui.TextColored(new Vector4(0.98f, 0.56f, 0.72f, 1.00f), "Dedicated Friend Estate Atlas (2-Ring)");
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.BulletText("Inner Ring: Select a friend.");
            ImGui.BulletText("Outer Ring: Shows their Apartments / Private Estate and Gil cost.");
            ImGui.BulletText("Select in Outer Ring -> automatically selects the row & starts casting Teleport.");
            ImGui.Spacing();

            ImGui.BeginDisabled(_config.AtlasFriends.Count >= 20);
            if (ImGui.Button("+ Add Friend..."))
            {
                _friendSearch = string.Empty;
                _invoker.GameBridge.GetFriends(requestIfEmpty: true);
                ImGui.OpenPopup("##AtlasFriendPickerPopup");
            }
            ImGui.EndDisabled();

            ImGui.SameLine();
            ImGui.BeginDisabled(_config.AtlasFriends.Count == 0 || _invoker.FriendBridge.IsBusy);
            if (ImGui.Button("Scan All Estates"))
                _invoker.FriendBridge.ScanAllFriends(_config.AtlasFriends, f => _invoker.GameBridge.IsFriendAvailableOnCurrentWorld(f, out _));
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically scan each friend's Apartments / Private Estate list so they appear instantly in the Outer Ring.");

            if (!string.IsNullOrEmpty(_invoker.FriendBridge.StatusMessage))
            {
                ImGui.Spacing();
                ImGui.TextColored(_config.AccentColor, _invoker.FriendBridge.StatusMessage);
            }

            DrawAtlasFriendPickerPopup();

            ImGui.Spacing();
            int switchGuard = _config.AtlasRegionSwitchDelayMs;
            ImGui.SetNextItemWidth(200f);
            if (ImGui.SliderInt("Anti-Swipe Guard##frGuard", ref switchGuard, 0, 450, "%d ms"))
            {
                _config.AtlasRegionSwitchDelayMs = switchGuard;
                _saveConfig();
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            bool openFriendIconPopup = false;
            ImGui.BeginChild("##FriendAtlasEntries", new Vector2(0f, 0f), false);
            if (_config.AtlasFriends.Count == 0)
            {
                ImGui.TextColored(WheelTheme.MutedText, "No friends added yet. Click '+ Add Friend...', then click 'Scan All Estates'.");
            }
            else
            {
                int removeIdx = -1;
                for (int i = 0; i < _config.AtlasFriends.Count; i++)
                {
                    var fr = _config.AtlasFriends[i];
                    ImGui.PushID(i);

                    // Per-friend icon picker button
                    if (fr.GameIconId > 0 && _invoker.TryGetGameIconWrap(fr.GameIconId, out var frIconWrap) && frIconWrap != null)
                    {
                        if (ImGui.ImageButton(frIconWrap.Handle, new Vector2(18f, 18f)))
                        {
                            _friendIconEditIdx = i;
                            openFriendIconPopup = true;
                        }
                    }
                    else
                    {
                        int faCode = fr.IconCode != 0 ? fr.IconCode : 0xF007;
                        bool clickedIcon;
                        using (_iconFont.Push())
                            clickedIcon = ImGui.Button($"{WheelTheme.CodepointToUtf8(faCode)}##frIconBtn", new Vector2(26f, 0f));
                        if (clickedIcon)
                        {
                            _friendIconEditIdx = i;
                            openFriendIconPopup = true;
                        }
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Change icon for this friend");

                    ImGui.SameLine(0f, 6f);
                    string lbl = fr.Label;
                    ImGui.SetNextItemWidth(125f);
                    if (ImGui.InputText("##frAtlasLbl", ref lbl, 32))
                    {
                        fr.Label = lbl;
                        _saveConfig();
                    }
                    ImGui.SameLine();
                    string worldBadge = string.IsNullOrWhiteSpace(fr.HomeWorldName) ? string.Empty : $" ({fr.HomeWorldName})";
                    ImGui.TextColored(WheelTheme.MutedText, $"{fr.Name}{worldBadge}");

                    float rightX = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - 86f;
                    if (rightX > ImGui.GetCursorPosX() + 6f)
                        ImGui.SameLine(rightX);
                    else
                        ImGui.SameLine();

                    ImGui.BeginDisabled(_invoker.FriendBridge.IsBusy);
                    if (ImGui.SmallButton("Scan"))
                        _invoker.FriendBridge.ScanSingleFriend(fr);
                    ImGui.EndDisabled();

                    ImGui.SameLine();
                    if (ImGui.SmallButton("X"))
                        removeIdx = i;

                    if (fr.CachedEstates.Count > 0)
                    {
                        foreach (var est in fr.CachedEstates)
                        {
                            ImGui.TextColored(WheelTheme.OnlineDot, $"   • {est.ShortLabel}");
                            ImGui.SameLine();
                            ImGui.TextColored(WheelTheme.GilYellow, $"({est.CostText})");
                            if (!string.IsNullOrWhiteSpace(est.Address))
                            {
                                ImGui.SameLine();
                                ImGui.TextColored(WheelTheme.MutedText, $"— {est.Address}");
                            }
                        }
                    }
                    else
                    {
                        ImGui.TextColored(WheelTheme.MutedText, "   (Not scanned yet — click 'Scan' or open once from the wheel)");
                    }

                    ImGui.Spacing();
                    ImGui.PopID();
                }

                if (removeIdx >= 0 && removeIdx < _config.AtlasFriends.Count)
                {
                    _config.AtlasFriends.RemoveAt(removeIdx);
                    _saveConfig();
                }
            }
            ImGui.EndChild();

            if (openFriendIconPopup)
                ImGui.OpenPopup("##FriendIconPickerPopup");
            DrawFriendIconPickerPopup();
        }
        ImGui.EndChild();
    }

    private void DrawFriendIconPickerPopup()
    {
        if (!ImGui.BeginPopup("##FriendIconPickerPopup"))
            return;

        if (_friendIconEditIdx < 0 || _friendIconEditIdx >= _config.AtlasFriends.Count)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        var fr = _config.AtlasFriends[_friendIconEditIdx];
        ImGui.TextColored(new Vector4(0.98f, 0.56f, 0.72f, 1.00f), $"Icon for {(string.IsNullOrWhiteSpace(fr.Label) ? fr.Name : fr.Label)}");
        ImGui.Separator();
        ImGui.Spacing();

        const int cols = 4;
        for (int idx = 0; idx < FriendIconPresets.Length; idx++)
        {
            var (code, name) = FriendIconPresets[idx];
            if (idx % cols != 0)
                ImGui.SameLine(0f, 6f);

            bool selected = fr.GameIconId == 0 && fr.IconCode == code;
            if (selected)
                ImGui.PushStyleColor(ImGuiCol.Button, WheelTheme.ToU32(0.98f, 0.56f, 0.72f, 0.35f));

            bool clicked;
            using (_iconFont.Push())
                clicked = ImGui.Button($"{WheelTheme.CodepointToUtf8(code)}##frFa_{idx}", new Vector2(36f, 28f));

            if (selected)
                ImGui.PopStyleColor();

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(name);

            if (clicked)
            {
                fr.IconCode = code;
                fr.GameIconId = 0;
                _saveConfig();
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(WheelTheme.MutedText, "Or FFXIV Game Icon ID (0 = use FontAwesome):");
        int gid = (int)fr.GameIconId;
        ImGui.SetNextItemWidth(110f);
        if (ImGui.InputInt("##frGameIconId", ref gid))
        {
            fr.GameIconId = (uint)Math.Clamp(gid, 0, 250000);
            _saveConfig();
        }
        if (fr.GameIconId > 0 && _invoker.TryGetGameIconWrap(fr.GameIconId, out var previewWrap) && previewWrap != null)
        {
            ImGui.SameLine();
            ImGui.Image(previewWrap.Handle, new Vector2(22f, 22f));
        }
        if (fr.GameIconId > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset"))
            {
                fr.GameIconId = 0;
                if (fr.IconCode == 0) fr.IconCode = 0xF007;
                _saveConfig();
            }
        }

        ImGui.EndPopup();
    }

    private void CreateFriendAtlasRing()
    {
        string name = _config.Pages.Any(p => string.Equals(p.Name, "Friend Atlas", StringComparison.OrdinalIgnoreCase))
            ? $"Friend Atlas {_config.Pages.Count + 1}"
            : "Friend Atlas";

        _config.Pages.Add(new WheelPage
        {
            Name = name,
            IsFriendAtlas = true,
            DisableInGpose = true,
        });

        _editPageIndex = _config.Pages.Count - 1;
        _editSlotIndex = 0;
        _previewAtlasSubPage = 0;
        _previewAtlasRegionIdx = 0;
    }

    private void DrawTeleportAtlasEditor(WheelPage page, float availH)
    {
        var allRegions = _invoker.GameBridge.GetTeleportRegions(page.AtlasNewestFirst);
        int totalSubPages = WheelOverlay.BuildAtlasVisiblePage(allRegions, ref _previewAtlasSubPage, _previewAtlasRegions);

        if (_previewAtlasRegions.Count == 0)
            _previewAtlasRegionIdx = -1;
        else
            _previewAtlasRegionIdx = Math.Clamp(_previewAtlasRegionIdx, 0, _previewAtlasRegions.Count - 1);

        // Left Pane: Live 2-Ring Interactive Preview
        ImGui.BeginChild("##AtlasPreviewPane", new Vector2(310f, availH), true);
        {
            float previewH = 260f;
            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 boxSize = new(ImGui.GetContentRegionAvail().X, previewH);
            Vector2 center = origin + boxSize * 0.5f;

            ImGui.InvisibleButton("##AtlasPreviewCanvas", boxSize);
            bool hovered = ImGui.IsItemHovered();

            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + boxSize, WheelTheme.ToU32(0.045f, 0.052f, 0.072f, 0.72f), 6f);
            dl.AddRect(origin, origin + boxSize, WheelTheme.ToU32(0.60f, 0.85f, 1.00f, 0.14f), 6f);

            float previewOuter = MathF.Min(boxSize.X, boxSize.Y) * 0.45f;
            if (hovered && _previewAtlasRegions.Count > 0)
            {
                float totalNominal = _config.OuterRadius + WheelOverlay.AtlasOuterRingGap + WheelOverlay.AtlasOuterRingWidth;
                float ratio = previewOuter / MathF.Max(1f, totalNominal);
                float midR = _config.OuterRadius * ratio;
                float deadR = _config.InnerRadius * ratio * 0.88f;
                float dist = (ImGui.GetMousePos() - center).Length();
                if (dist >= deadR && dist <= midR + 6f)
                {
                    int hit = WheelOverlay.HitTestSlice(center, ImGui.GetMousePos(), deadR, _previewAtlasRegions.Count);
                    if (hit >= 0)
                        _previewAtlasRegionIdx = hit;
                }
            }

            if (_previewAtlasRegions.Count > 0)
            {
                WheelOverlay.DrawTeleportAtlasVisual(
                    dl,
                    center,
                    _config,
                    page.Name,
                    _previewAtlasRegions,
                    _previewAtlasSubPage,
                    totalSubPages,
                    _previewAtlasRegionIdx,
                    hoveredAethIdx: -1,
                    innerHoverAnims: ReadOnlySpan<float>.Empty,
                    outerHoverAnims: ReadOnlySpan<float>.Empty,
                    ease: 1f,
                    outerEase: 1f,
                    invoker: _invoker,
                    iconFont: _iconFont,
                    radiusOverride: previewOuter,
                    accentOverride: page.UseCustomAccent ? page.CustomAccentColor : null,
                    colorByExpansion: page.AtlasColorByExpansion && !page.UseCustomAccent);
            }
            else
            {
                string msg = "Login to preview regions";
                Vector2 sz = ImGui.CalcTextSize(msg);
                dl.AddText(center - sz * 0.5f, WheelTheme.ToU32(WheelTheme.MutedText), msg);
            }

            dl.AddText(origin + new Vector2(8f, 6f), WheelTheme.ToU32(0.65f, 0.80f, 0.96f, 0.72f), "Hover inner ring to preview");

            ImGui.Spacing();
            if (totalSubPages > 1)
            {
                if (ImGui.Button("< Prev Page"))
                    _previewAtlasSubPage = (_previewAtlasSubPage - 1 + totalSubPages) % totalSubPages;
                ImGui.SameLine();
                ImGui.TextColored(WheelTheme.MutedText, $"Page {_previewAtlasSubPage + 1} / {totalSubPages}");
                ImGui.SameLine();
                if (ImGui.Button("Next Page >"))
                    _previewAtlasSubPage = (_previewAtlasSubPage + 1) % totalSubPages;
            }
        }
        ImGui.EndChild();

        ImGui.SameLine();

        // Right Pane: Atlas Controls & Detected Regions List
        ImGui.BeginChild("##AtlasInfoPane", new Vector2(0f, availH), true);
        {
            ImGui.TextColored(_config.AccentColor, "Concentric 2-Ring Teleport Atlas");
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextWrapped("This ring is populated automatically from your character's unlocked Regions & Aetherytes:");
            ImGui.BulletText("Inner Ring: Choose an unlocked Region (Home & Favs, La Noscea, Black Shroud, Thanalan, etc.)");
            ImGui.BulletText("Outer Ring: Dynamically expands with all unlocked Aetherytes in that region.");
            ImGui.BulletText("Mouse Scroll: Cycle region pages when more than 10 regions are unlocked.");
            ImGui.Spacing();

            bool newestFirst = page.AtlasNewestFirst;
            if (ImGui.Checkbox("Show newest unlocked expansion regions on Page 1", ref newestFirst))
            {
                page.AtlasNewestFirst = newestFirst;
                _previewAtlasSubPage = 0;
                _saveConfig();
            }

            bool colorByExp = page.AtlasColorByExpansion;
            if (ImGui.Checkbox("Color regions by FFXIV expansion logo", ref colorByExp))
            {
                page.AtlasColorByExpansion = colorByExp;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Tints each region and its Outer Ring using its FFXIV expansion logo color (ARR Cyan, HW Blue, SB Red, ShB Violet, EW Silver, DT Amber). Disabled automatically if a custom Ring Color is enabled.");

            int switchGuard = _config.AtlasRegionSwitchDelayMs;
            ImGui.SetNextItemWidth(220f);
            if (ImGui.SliderInt("Region Switch Guard (Anti-Swipe)", ref switchGuard, 0, 450, "%d ms"))
            {
                _config.AtlasRegionSwitchDelayMs = switchGuard;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Dwell time required to switch regions while the Outer Ring is already open, preventing fast cross-ring swipes from accidentally switching regions. (0 ms = instant, Left-Click = switch immediately)");

            ImGui.Spacing();
            if (ImGui.Button("Refresh Aetheryte List"))
                _invoker.GameBridge.RefreshAetherytes(force: true);

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.TextColored(WheelTheme.MutedText, $"Detected Regions ({allRegions.Count}):");

            ImGui.BeginChild("##AtlasRegionList", new Vector2(0f, 0f), false);
            for (int i = 0; i < allRegions.Count; i++)
            {
                var r = allRegions[i];
                string prefix = r.IsHomeAndFavs ? "[★]" : " · ";
                if (ImGui.TreeNode($"{prefix} {r.Name} ({r.Aetherytes.Count})##reg_tree_{i}"))
                {
                    foreach (var a in r.Aetherytes)
                        ImGui.TextColored(WheelTheme.MutedText, $"  - {a.DisplayName}  ({a.CostText})");
                    ImGui.TreePop();
                }
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();
    }

    private void DrawAtlasFriendPickerPopup()
    {
        ImGui.SetNextWindowSize(new Vector2(460f, 380f), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup("##AtlasFriendPickerPopup"))
            return;

        ImGui.TextColored(new Vector4(0.98f, 0.56f, 0.72f, 1.00f), "Add Friend to Teleport Atlas (Outer Ring)");
        ImGui.SameLine(ImGui.GetContentRegionAvail().X - 66f);
        if (ImGui.SmallButton("Refresh"))
            _invoker.GameBridge.GetFriends(requestIfEmpty: true);

        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##atlasFrSearch", "Search friend name or FC tag...", ref _friendSearch, 64);
        ImGui.Separator();

        ImGui.BeginChild("##atlasFrList", new Vector2(0f, -32f), false);
        var friends = _invoker.GameBridge.GetFriends(requestIfEmpty: false);
        if (friends.Count == 0)
        {
            ImGui.TextWrapped("Friend List is not loaded yet. Open the in-game Friend List (press 'O') once, then click 'Refresh'.");
        }
        else
        {
            foreach (var f in friends)
            {
                if (!string.IsNullOrWhiteSpace(_friendSearch) &&
                    !f.Name.Contains(_friendSearch, StringComparison.OrdinalIgnoreCase) &&
                    !f.FcTag.Contains(_friendSearch, StringComparison.OrdinalIgnoreCase))
                    continue;

                bool alreadyAdded = _config.AtlasFriends.Any(x => x.ContentId == f.ContentId);
                string fcPart = string.IsNullOrWhiteSpace(f.FcTag) ? string.Empty : $" «{f.FcTag}»";
                string srvTag = f.IsOtherServer ? " [Cross-World]" : string.Empty;
                string addedTag = alreadyAdded ? " [Added]" : string.Empty;
                string row = $"{f.Name}{fcPart}{srvTag}{addedTag}";

                if (alreadyAdded || f.IsOtherServer)
                    ImGui.PushStyleColor(ImGuiCol.Text, WheelTheme.MutedText);

                ImGui.BeginDisabled(alreadyAdded || _config.AtlasFriends.Count >= 20);
                if (ImGui.Selectable($"{row}##atlas_pick_fr_{f.ContentId}"))
                {
                    int sp = f.Name.IndexOf(' ');
                    _config.AtlasFriends.Add(new AtlasFriendEntry
                    {
                        ContentId = f.ContentId,
                        Name = f.Name,
                        Label = sp > 0 ? f.Name[..sp] : f.Name,
                        HomeWorldId = f.HomeWorldId,
                        HomeWorldName = f.HomeWorldName,
                    });
                    _saveConfig();
                }
                ImGui.EndDisabled();

                if (alreadyAdded || f.IsOtherServer)
                    ImGui.PopStyleColor();
            }
        }
        ImGui.EndChild();

        if (ImGui.Button("Done", new Vector2(-1f, 0f)))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    private void CreateGearsetAtlasRing()
    {
        string name = _config.Pages.Any(p => string.Equals(p.Name, "Gearset Atlas", StringComparison.OrdinalIgnoreCase))
            ? $"Gearset Atlas {_config.Pages.Count + 1}"
            : "Gearset Atlas";

        _config.Pages.Add(new WheelPage
        {
            Name = name,
            IsGearsetAtlas = true,
            DisableInGpose = true,
        });

        _editPageIndex = _config.Pages.Count - 1;
        _editSlotIndex = 0;
        _previewAtlasSubPage = 0;
        _previewAtlasRegionIdx = 0;
    }

    private void DrawGearsetAtlasEditor(WheelPage page, float availH)
    {
        var roleGroups = _invoker.GameBridge.GetGearsetRoleGroups();
        int totalSubPages = WheelOverlay.BuildGearsetAtlasVisiblePage(roleGroups, ref _previewAtlasSubPage, _previewAtlasRegions);

        if (_previewAtlasRegions.Count == 0)
            _previewAtlasRegionIdx = -1;
        else
            _previewAtlasRegionIdx = Math.Clamp(_previewAtlasRegionIdx, 0, _previewAtlasRegions.Count - 1);

        // Left Pane: Live 2-Ring Interactive Preview
        ImGui.BeginChild("##GearsetAtlasPreviewPane", new Vector2(310f, availH), true);
        {
            float previewH = 260f;
            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 boxSize = new(ImGui.GetContentRegionAvail().X, previewH);
            Vector2 center = origin + boxSize * 0.5f;

            ImGui.InvisibleButton("##GearsetAtlasPreviewCanvas", boxSize);
            bool hovered = ImGui.IsItemHovered();

            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + boxSize, WheelTheme.ToU32(0.045f, 0.052f, 0.072f, 0.72f), 6f);
            dl.AddRect(origin, origin + boxSize, WheelTheme.ToU32(0.45f, 0.92f, 0.68f, 0.18f), 6f);

            float previewOuter = MathF.Min(boxSize.X, boxSize.Y) * 0.45f;
            if (hovered && _previewAtlasRegions.Count > 0)
            {
                float totalNominal = _config.OuterRadius + WheelOverlay.AtlasOuterRingGap + WheelOverlay.AtlasOuterRingWidth;
                float ratio = previewOuter / MathF.Max(1f, totalNominal);
                float midR = _config.OuterRadius * ratio;
                float deadR = _config.InnerRadius * ratio * 0.88f;
                float dist = (ImGui.GetMousePos() - center).Length();
                if (dist >= deadR && dist <= midR + 6f)
                {
                    int hit = WheelOverlay.HitTestSlice(center, ImGui.GetMousePos(), deadR, _previewAtlasRegions.Count);
                    if (hit >= 0)
                        _previewAtlasRegionIdx = hit;
                }
            }

            if (_previewAtlasRegions.Count > 0)
            {
                WheelOverlay.DrawTeleportAtlasVisual(
                    dl,
                    center,
                    _config,
                    page.Name,
                    _previewAtlasRegions,
                    _previewAtlasSubPage,
                    totalSubPages,
                    _previewAtlasRegionIdx,
                    hoveredAethIdx: -1,
                    innerHoverAnims: ReadOnlySpan<float>.Empty,
                    outerHoverAnims: ReadOnlySpan<float>.Empty,
                    ease: 1f,
                    outerEase: 1f,
                    invoker: _invoker,
                    iconFont: _iconFont,
                    radiusOverride: previewOuter,
                    accentOverride: page.UseCustomAccent ? page.CustomAccentColor : null,
                    colorByExpansion: page.AtlasColorByExpansion && !page.UseCustomAccent);
            }
            else
            {
                string msg = "Login to preview gearsets";
                Vector2 sz = ImGui.CalcTextSize(msg);
                dl.AddText(center - sz * 0.5f, WheelTheme.ToU32(WheelTheme.MutedText), msg);
            }

            dl.AddText(origin + new Vector2(8f, 6f), WheelTheme.ToU32(0.55f, 0.95f, 0.75f, 0.78f), "Hover role to preview gearsets");
        }
        ImGui.EndChild();

        ImGui.SameLine();

        // Right Pane: Info & Detected Gearsets by Role
        ImGui.BeginChild("##GearsetAtlasInfoPane", new Vector2(0f, availH), true);
        {
            ImGui.TextColored(new Vector4(0.45f, 0.92f, 0.68f, 1.00f), "Concentric 2-Ring Job / Gearset Atlas");
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextWrapped("Automatically synced with your character's saved FFXIV Gearsets:");
            ImGui.BulletText("Inner Ring: Select a Role (Tank, Healer, Melee, Phys Ranged, Caster, Crafter, Gatherer).");
            ImGui.BulletText("Outer Ring: Shows your saved Gearsets with native FFXIV Job Icons and Item Level.");
            ImGui.BulletText("Release or Click in Outer Ring -> equips the gearset immediately (blocked in combat/GPose).");
            ImGui.Spacing();

            int switchGuard = _config.AtlasRegionSwitchDelayMs;
            ImGui.SetNextItemWidth(200f);
            if (ImGui.SliderInt("Anti-Swipe Guard##gsGuard", ref switchGuard, 0, 450, "%d ms"))
            {
                _config.AtlasRegionSwitchDelayMs = switchGuard;
                _saveConfig();
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            int totalSets = roleGroups.Sum(r => r.Gearsets.Count);
            ImGui.TextColored(WheelTheme.MutedText, $"Detected Gearsets ({totalSets} across {roleGroups.Count} roles):");

            ImGui.BeginChild("##GearsetRoleList", new Vector2(0f, 0f), false);
            for (int i = 0; i < roleGroups.Count; i++)
            {
                var r = roleGroups[i];
                if (ImGui.TreeNode($"{r.Name} ({r.Gearsets.Count})##gs_role_{i}"))
                {
                    foreach (var gs in r.Gearsets)
                    {
                        if (_invoker.TryGetGameIconWrap(gs.JobIconId, out var jw) && jw != null)
                        {
                            ImGui.Image(jw.Handle, new Vector2(16f, 16f));
                            ImGui.SameLine(0f, 6f);
                        }
                        string curTag = gs.IsCurrent ? "  [Equipped]" : string.Empty;
                        ImGui.TextColored(gs.IsCurrent ? WheelTheme.OnlineDot : WheelTheme.MutedText,
                            $"{gs.Name}  ({gs.JobAbbrev} · iLvl {gs.ItemLevel}){curTag}");
                    }
                    ImGui.TreePop();
                }
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();
    }

    private void CreateTeleportAtlasRing()
    {
        _invoker.GameBridge.RefreshAetherytes(force: true);
        string name = _config.Pages.Any(p => string.Equals(p.Name, "Teleport Atlas", StringComparison.OrdinalIgnoreCase))
            ? $"Teleport Atlas {_config.Pages.Count + 1}"
            : "Teleport Atlas";

        _config.Pages.Add(new WheelPage
        {
            Name = name,
            IsTeleportAtlas = true,
            AtlasNewestFirst = true,
            DisableInGpose = true,
        });

        _editPageIndex = _config.Pages.Count - 1;
        _editSlotIndex = 0;
        _previewAtlasSubPage = 0;
        _previewAtlasRegionIdx = 0;
    }

    private void DrawInteractivePreview(WheelPage page)
    {
        float previewHeight = 204f;
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 boxSize = new(ImGui.GetContentRegionAvail().X, previewHeight);
        Vector2 center = origin + boxSize * 0.5f;

        ImGui.InvisibleButton("##WheelPreviewCanvas", boxSize);
        bool hoveredCanvas = ImGui.IsItemHovered();

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, origin + boxSize, WheelTheme.ToU32(0.045f, 0.052f, 0.072f, 0.72f), 6f);
        dl.AddRect(origin, origin + boxSize, WheelTheme.ToU32(0.75f, 0.85f, 1.00f, 0.10f), 6f);

        float previewOuter = MathF.Min(boxSize.X, boxSize.Y) * 0.41f;
        float previewDeadzone = previewOuter * (_config.InnerRadius / MathF.Max(1f, _config.OuterRadius)) * 0.88f;

        int highlightIdx = _editSlotIndex;
        if (hoveredCanvas && page.Slots.Count > 0)
        {
            int hit = WheelOverlay.HitTestSlice(center, ImGui.GetMousePos(), previewDeadzone, page.Slots.Count);
            if (hit >= 0)
            {
                highlightIdx = hit;
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    _editSlotIndex = hit;
            }
        }

        for (int i = 0; i < Math.Min(page.Slots.Count, _previewHoverAnims.Length); i++)
            _previewHoverAnims[i] = i == highlightIdx ? 1f : 0f;

        if (page.Slots.Count > 0)
        {
            WheelOverlay.DrawWheelVisual(
                dl,
                center,
                _config,
                page,
                _editPageIndex,
                highlightIdx,
                _previewHoverAnims,
                ease: 1f,
                scaleFactor: 1f,
                alphaFactor: 1f,
                invoker: _invoker,
                iconFont: _iconFont,
                radiusOverride: previewOuter);
        }
        else
        {
            string empty = "Empty Ring";
            Vector2 sz = ImGui.CalcTextSize(empty);
            dl.AddText(center - sz * 0.5f, WheelTheme.ToU32(WheelTheme.MutedText), empty);
        }

        dl.AddText(origin + new Vector2(8f, 6f), WheelTheme.ToU32(0.65f, 0.72f, 0.84f, 0.65f), "Click slice to edit");
    }

    private void DrawSlotList(WheelPage page)
    {
        bool canAdd = page.Slots.Count < 12;
        float w = ImGui.GetContentRegionAvail().X;
        float btnW = (w - 12f) / 3f;

        ImGui.BeginDisabled(!canAdd);
        if (ImGui.Button("+ Add", new Vector2(btnW, 0f)))
        {
            page.Slots.Add(new WheelSlot
            {
                Label = $"Slot {page.Slots.Count + 1}",
                ActionType = WheelActionType.PluginMainUi,
                IconCode = 0xF12E,
            });
            _editSlotIndex = page.Slots.Count - 1;
            _saveConfig();
        }
        ImGui.SameLine(0f, 6f);
        if (ImGui.Button("Copy", new Vector2(btnW, 0f)) && page.Slots.Count > 0)
        {
            var clone = page.Slots[_editSlotIndex].Clone();
            clone.Label += " (2)";
            page.Slots.Insert(_editSlotIndex + 1, clone);
            _editSlotIndex++;
            _saveConfig();
        }
        ImGui.EndDisabled();

        ImGui.SameLine(0f, 6f);
        ImGui.BeginDisabled(page.Slots.Count <= 1);
        if (ImGui.Button("Remove", new Vector2(-1f, 0f)))
        {
            page.Slots.RemoveAt(_editSlotIndex);
            ClampSelection();
            _saveConfig();
        }
        ImGui.EndDisabled();

        ImGui.Spacing();

        for (int i = 0; i < page.Slots.Count; i++)
        {
            var slot = page.Slots[i];
            bool selected = i == _editSlotIndex;
            bool avail = _invoker.IsSlotAvailable(slot, _config);

            string statusPrefix = slot.ActionType switch
            {
                WheelActionType.SwitchPage  => "[Ring]",
                WheelActionType.GameCommand => "[Game]",
                WheelActionType.MultiAction  => $"[Combo×{slot.ComboSteps.Count}]",
                WheelActionType.Teleport     => avail ? "[TP]" : "[OFF]",
                WheelActionType.FriendEstate => avail ? "[Friend]" : "[OFF]",
                _ => avail ? "[ON]" : "[OFF]",
            };

            if (ImGui.Selectable($"{i + 1}. {slot.Label}  {statusPrefix}##slot_item_{i}", selected))
                _editSlotIndex = i;
        }
    }

    private void DrawSlotInspector(WheelPage page, WheelSlot slot)
    {
        ImGui.TextColored(_config.AccentColor, $"Slot {_editSlotIndex + 1} of {page.Slots.Count}");

        float rightControlsW = 166f;
        float rightX = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - rightControlsW;
        if (rightX > ImGui.GetCursorPosX() + 10f)
            ImGui.SameLine(rightX);
        else
            ImGui.SameLine();

        ImGui.BeginDisabled(_editSlotIndex <= 0);
        if (ImGui.SmallButton("Up"))
        {
            (page.Slots[_editSlotIndex - 1], page.Slots[_editSlotIndex]) = (page.Slots[_editSlotIndex], page.Slots[_editSlotIndex - 1]);
            _editSlotIndex--;
            _saveConfig();
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.BeginDisabled(_editSlotIndex >= page.Slots.Count - 1);
        if (ImGui.SmallButton("Down"))
        {
            (page.Slots[_editSlotIndex + 1], page.Slots[_editSlotIndex]) = (page.Slots[_editSlotIndex], page.Slots[_editSlotIndex + 1]);
            _editSlotIndex++;
            _saveConfig();
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.SmallButton("Run Now"))
            _invoker.Execute(slot, _config, idx => _editPageIndex = idx);

        ImGui.Separator();
        ImGui.Spacing();

        // Label
        string label = slot.Label;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputText("Label##slotLabel", ref label, 48))
        {
            slot.Label = label;
            _saveConfig();
        }

        // Action Type
        int actionType = (int)slot.ActionType;
        string[] actionNames =
        [
            "Open Dalamud Plugin (Main UI)",
            "Open Dalamud Plugin (Config UI)",
            "Run Dalamud Slash Command",
            "Switch Wheel Ring / Page",
            "Run Native FFXIV Command (/gpose, /visor, ...)",
            "Multi-Action / Studio Combo (Multiple Steps)",
            "Auto Teleport (Aetheryte / Estate)",
            "Friend Estate Teleport (from Friend List)",
        ];
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.Combo("Action##slotAction", ref actionType, actionNames, actionNames.Length))
        {
            slot.ActionType = (WheelActionType)actionType;
            if (slot.ActionType == WheelActionType.MultiAction && slot.ComboSteps.Count == 0)
                slot.ComboSteps.Add(new WheelComboStep { ActionType = WheelActionType.PluginMainUi });
            else if (slot.ActionType == WheelActionType.Teleport && slot.GameIconId == 0)
                slot.GameIconId = 111u;
            else if (slot.ActionType == WheelActionType.FriendEstate && slot.IconCode == 0xF12E)
                slot.IconCode = 0xF015; // Home
            _saveConfig();
        }

        ImGui.Spacing();

        // Target / Action-Specific Editor
        if (slot.ActionType is WheelActionType.PluginMainUi or WheelActionType.PluginConfigUi)
        {
            string target = slot.Target;
            float pickBtnW = 148f;
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - pickBtnW - 8f);
            if (ImGui.InputText("##pluginTarget", ref target, 128))
            {
                slot.Target = target;
                _saveConfig();
            }

            ImGui.SameLine();
            if (ImGui.Button("Pick Plugin...", new Vector2(pickBtnW, 0f)))
            {
                _pluginSearch = string.Empty;
                _comboPickerStepIdx = -1;
                _invoker.RefreshCache(force: true);
                ImGui.OpenPopup("##InstalledPluginPicker");
            }

            DrawPluginStatusLine(slot);

            string fallback = slot.FallbackCommand;
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - pickBtnW - 8f);
            if (ImGui.InputTextWithHint("##fallbackCmd", "Optional fallback command (e.g. /brio)", ref fallback, 128))
            {
                slot.FallbackCommand = fallback;
                _saveConfig();
            }
            ImGui.SameLine();
            if (ImGui.Button("Pick Command...", new Vector2(pickBtnW, 0f)))
            {
                _commandSearch = string.Empty;
                _comboPickerStepIdx = -1;
                _invoker.RefreshCommands();
                ImGui.OpenPopup("##FallbackCommandPicker");
            }
        }
        else if (slot.ActionType == WheelActionType.SlashCommand)
        {
            string target = slot.Target;
            float pickBtnW = 148f;
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - pickBtnW - 8f);
            if (ImGui.InputTextWithHint("##cmdTarget", "/command [args]", ref target, 128))
            {
                slot.Target = target;
                _saveConfig();
            }

            ImGui.SameLine();
            if (ImGui.Button("Pick Command...", new Vector2(pickBtnW, 0f)))
            {
                _commandSearch = string.Empty;
                _comboPickerStepIdx = -1;
                _invoker.RefreshCommands();
                ImGui.OpenPopup("##MainCommandPicker");
            }

            bool cmdOk = _invoker.IsSlotAvailable(slot, _config);
            ImGui.TextColored(cmdOk ? WheelTheme.OnlineDot : WheelTheme.MutedText,
                cmdOk ? "Command is registered and ready to execute." : "Command is not currently registered in Dalamud.");
        }
        else if (slot.ActionType == WheelActionType.SwitchPage)
        {
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.BeginCombo("Target Ring##switchRing", string.IsNullOrWhiteSpace(slot.Target) ? "(Select Ring)" : slot.Target))
            {
                for (int i = 0; i < _config.Pages.Count; i++)
                {
                    string pName = _config.Pages[i].Name;
                    bool sel = string.Equals(slot.Target, pName, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"{pName}##target_ring_{i}", sel))
                    {
                        slot.Target = pName;
                        _saveConfig();
                    }
                }
                ImGui.EndCombo();
            }
            ImGui.TextColored(WheelTheme.MutedText, "Tip: Hover for ~0.3s in Hold-to-Open mode to auto-switch rings!");
        }
        else if (slot.ActionType == WheelActionType.GameCommand)
        {
            string target = slot.Target;
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.InputTextWithHint("##gameCmdTarget", "/gpose, /visor, /cpose, /sit, /hud, ...", ref target, 180))
            {
                slot.Target = target;
                _saveConfig();
            }

            ImGui.TextColored(WheelTheme.MutedText, "Visual FFXIV Pickers (Auto-fills Label, Command & Game Icon):");
            if (ImGui.SmallButton("Emote..."))
            {
                _collectiblePickerKind = CollectibleKind.Emote;
                _collectibleSearch = string.Empty;
                ImGui.OpenPopup("##CollectibleVisualPicker");
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Mount..."))
            {
                _collectiblePickerKind = CollectibleKind.Mount;
                _collectibleSearch = string.Empty;
                ImGui.OpenPopup("##CollectibleVisualPicker");
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Minion..."))
            {
                _collectiblePickerKind = CollectibleKind.Minion;
                _collectibleSearch = string.Empty;
                ImGui.OpenPopup("##CollectibleVisualPicker");
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Fashion..."))
            {
                _collectiblePickerKind = CollectibleKind.Fashion;
                _collectibleSearch = string.Empty;
                ImGui.OpenPopup("##CollectibleVisualPicker");
            }

            DrawCollectiblePickerPopup(slot);

            ImGui.Spacing();
            ImGui.TextColored(WheelTheme.MutedText, "Quick FFXIV Presets:");
            for (int i = 0; i < GameCommandPresets.Length; i++)
            {
                var preset = GameCommandPresets[i];
                if (i > 0 && i % 3 != 0)
                    ImGui.SameLine();
                if (ImGui.SmallButton($"{preset.Label} ({preset.Cmd})##gp_cmd_{i}"))
                {
                    slot.Label = preset.Label;
                    slot.Target = preset.Cmd;
                    slot.GameIconId = preset.GameIcon;
                    slot.IconCode = preset.FaIcon;
                    _saveConfig();
                }
            }
        }
        else if (slot.ActionType == WheelActionType.MultiAction)
        {
            DrawComboEditor(slot);
        }
        else if (slot.ActionType == WheelActionType.Teleport)
        {
            DrawTeleportEditor(slot);
        }
        else if (slot.ActionType == WheelActionType.FriendEstate)
        {
            DrawFriendEstateEditor(slot);
        }

        // Shared popups for Slot & Combo Steps
        DrawInstalledPluginPickerPopup(slot);
        DrawCommandPickerPopup(slot, isFallback: false);
        DrawCommandPickerPopup(slot, isFallback: true);
        DrawAetherytePickerPopup(slot);
        DrawFriendPickerPopup(slot);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Icon Section (Native FFXIV Game Icon OR FontAwesome / Monogram)
        DrawSlotIconSection(slot);

        ImGui.Spacing();

        // Custom Slice Accent Color
        bool useCustomCol = slot.UseCustomColor;
        if (ImGui.Checkbox("Custom Accent Color for This Slot", ref useCustomCol))
        {
            slot.UseCustomColor = useCustomCol;
            _saveConfig();
        }

        if (slot.UseCustomColor)
        {
            Vector4 col = slot.CustomColor;
            if (ImGui.ColorEdit4("Slot Accent##slotCol", ref col, ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoInputs))
            {
                slot.CustomColor = new Vector4(col.X, col.Y, col.Z, 1f);
                _saveConfig();
            }
        }
    }

    private void DrawFriendEstateEditor(WheelSlot slot)
    {
        string target = slot.Target;
        float pickBtnW = 156f;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - pickBtnW - 8f);
        if (ImGui.InputTextWithHint("##friendTarget", "ContentId|FriendName (use picker button)", ref target, 96))
        {
            slot.Target = target;
            _saveConfig();
        }

        ImGui.SameLine();
        if (ImGui.Button("Pick Friend...", new Vector2(pickBtnW, 0f)))
        {
            _friendSearch = string.Empty;
            _invoker.GameBridge.GetFriends(requestIfEmpty: true);
            ImGui.OpenPopup("##FriendPickerPopup");
        }

        if (GameBridge.TryParseFriendContentId(slot.Target, out _))
        {
            string friendName = GameBridge.ExtractFriendDisplayName(slot.Target);
            ImGui.TextColored(WheelTheme.OnlineDot, $"Ready to open Estate Teleportation for: {friendName}");
            ImGui.TextColored(WheelTheme.MutedText, "Opens your friend's Estate Teleportation window directly without opening Friend List.");
        }
        else
        {
            ImGui.TextColored(WheelTheme.MutedText, "Click 'Pick Friend...' to choose a friend from your Friend List.");
        }
    }

    private void DrawFriendPickerPopup(WheelSlot slot)
    {
        ImGui.SetNextWindowSize(new Vector2(460f, 380f), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup("##FriendPickerPopup"))
            return;

        ImGui.TextColored(_config.AccentColor, "Friend List (Estate Teleportation)");
        ImGui.SameLine(ImGui.GetContentRegionAvail().X - 66f);
        if (ImGui.SmallButton("Refresh"))
            _invoker.GameBridge.GetFriends(requestIfEmpty: true);

        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##friendSearch", "Search friend name or FC tag...", ref _friendSearch, 64);
        ImGui.Separator();

        ImGui.BeginChild("##friendPickerList", new Vector2(0f, -32f), false);
        var friends = _invoker.GameBridge.GetFriends(requestIfEmpty: false);
        if (friends.Count == 0)
        {
            ImGui.TextWrapped("Friend List is not loaded yet. Open the in-game Friend List (press 'O') once, then click 'Refresh' in the top right.");
        }
        else
        {
            foreach (var f in friends)
            {
                if (!string.IsNullOrWhiteSpace(_friendSearch) &&
                    !f.Name.Contains(_friendSearch, StringComparison.OrdinalIgnoreCase) &&
                    !f.FcTag.Contains(_friendSearch, StringComparison.OrdinalIgnoreCase))
                    continue;

                string fcPart = string.IsNullOrWhiteSpace(f.FcTag) ? string.Empty : $" «{f.FcTag}»";
                string srvTag = f.IsOtherServer ? " [Cross-World]" : string.Empty;
                string row = $"{f.Name}{fcPart}{srvTag}";

                if (f.IsOtherServer)
                    ImGui.PushStyleColor(ImGuiCol.Text, WheelTheme.MutedText);

                if (ImGui.Selectable($"{row}##pick_fr_{f.ContentId}"))
                {
                    slot.Target = $"{f.ContentId}|{f.Name}";
                    int sp = f.Name.IndexOf(' ');
                    slot.Label = sp > 0 ? f.Name[..sp] : f.Name;
                    if (slot.GameIconId == 0 && slot.IconCode == 0)
                        slot.IconCode = 0xF015; // Home
                    _saveConfig();
                    ImGui.CloseCurrentPopup();
                }

                if (f.IsOtherServer)
                    ImGui.PopStyleColor();
            }
        }
        ImGui.EndChild();

        if (ImGui.Button("Close", new Vector2(-1f, 0f)))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    private void DrawTeleportEditor(WheelSlot slot)
    {
        string target = slot.Target;
        float pickBtnW = 156f;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - pickBtnW - 8f);
        if (ImGui.InputTextWithHint("##tpTarget", "AetheryteId:SubIndex (use picker button)", ref target, 32))
        {
            slot.Target = target;
            _saveConfig();
        }

        ImGui.SameLine();
        if (ImGui.Button("Pick Aetheryte...", new Vector2(pickBtnW, 0f)))
        {
            _aetheryteSearch = string.Empty;
            _invoker.GameBridge.RefreshAetherytes(force: true);
            ImGui.OpenPopup("##AetherytePickerPopup");
        }

        if (GameBridge.TryParseTeleportTarget(slot.Target, out uint aethId, out byte subIdx) &&
            _invoker.GameBridge.TryGetAetheryte(aethId, subIdx, out var snap))
        {
            string zoneSuffix = string.IsNullOrWhiteSpace(snap.ZoneName) ? string.Empty : $" ({snap.ZoneName})";
            ImGui.TextColored(WheelTheme.OnlineDot, $"Unlocked: {snap.DisplayName}{zoneSuffix}  ·  {snap.CostText}");
        }
        else if (!string.IsNullOrWhiteSpace(slot.Target))
        {
            ImGui.TextColored(WheelTheme.Warning, $"Aetheryte \"{slot.Target}\" is not unlocked on this character or is invalid.");
        }
        else
        {
            ImGui.TextColored(WheelTheme.MutedText, "Click 'Pick Aetheryte...' to choose a city, estate, or apartment destination.");
        }
    }

    private void DrawAetherytePickerPopup(WheelSlot slot)
    {
        ImGui.SetNextWindowSize(new Vector2(480f, 390f), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup("##AetherytePickerPopup"))
            return;

        ImGui.TextColored(_config.AccentColor, "Unlocked Aetherytes & Estates");
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##aethSearch", "Search city, zone, estate, apartment...", ref _aetheryteSearch, 64);
        ImGui.Separator();

        ImGui.BeginChild("##aethPickerList", new Vector2(0f, -32f), false);
        var list = _invoker.GameBridge.GetUnlockedAetherytes();
        if (list.Count == 0)
        {
            ImGui.TextColored(WheelTheme.MutedText, "No Aetherytes available yet (make sure your character is logged in).");
        }
        else
        {
            foreach (var a in list)
            {
                if (!string.IsNullOrWhiteSpace(_aetheryteSearch) &&
                    !a.DisplayName.Contains(_aetheryteSearch, StringComparison.OrdinalIgnoreCase) &&
                    !a.ZoneName.Contains(_aetheryteSearch, StringComparison.OrdinalIgnoreCase))
                    continue;

                string tag = a.HouseKind switch
                {
                    AetheryteHouseKind.PrivateHouse => "[My House]",
                    AetheryteHouseKind.FcHouse      => "[FC House]",
                    AetheryteHouseKind.Apartment    => "[Apt]",
                    AetheryteHouseKind.SharedHouse  => "[Shared]",
                    _ => a.IsFavourite ? "[Fav]" : ((a.IsFree || a.GilCost == 0) ? "[Free]" : "     "),
                };
                string zone = string.IsNullOrWhiteSpace(a.ZoneName) ? string.Empty : $"  ({a.ZoneName})";
                string row = $"{tag} {a.DisplayName}{zone}  —  {a.CostText}";

                if (ImGui.Selectable($"{row}##pick_aeth_{a.AetheryteId}_{a.SubIndex}"))
                {
                    slot.Target = a.TargetKey;
                    slot.Label = ShortenAetheryteLabel(a);
                    slot.GameIconId = 111u; // Native Teleport icon
                    _saveConfig();
                    ImGui.CloseCurrentPopup();
                }
            }
        }
        ImGui.EndChild();

        if (ImGui.Button("Close", new Vector2(-1f, 0f)))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    private void CreateTeleportRingFromFavorites()
    {
        var list = _invoker.GameBridge.GetUnlockedAetherytes(forceRefresh: true);
        var picks = list.Where(a => a.IsHousing || a.IsFavourite || a.GilCost == 0).Take(7).ToList();
        if (picks.Count < 4)
            picks = list.Take(7).ToList();

        var tpPage = new WheelPage
        {
            Name = _config.Pages.Any(p => string.Equals(p.Name, "Teleport", StringComparison.OrdinalIgnoreCase))
                ? $"Teleport {_config.Pages.Count + 1}"
                : "Teleport",
        };

        foreach (var a in picks)
        {
            tpPage.Slots.Add(new WheelSlot
            {
                Label = ShortenAetheryteLabel(a),
                ActionType = WheelActionType.Teleport,
                Target = a.TargetKey,
                GameIconId = 111u,
                IconCode = 0xF14E,
            });
        }

        if (_config.Pages.Count > 0)
        {
            tpPage.Slots.Add(new WheelSlot
            {
                Label = _config.Pages[0].Name,
                ActionType = WheelActionType.SwitchPage,
                Target = _config.Pages[0].Name,
                IconCode = 0xF015,
            });
        }

        _config.Pages.Add(tpPage);
        _editPageIndex = _config.Pages.Count - 1;
        _editSlotIndex = 0;
    }

    private static string ShortenAetheryteLabel(AetheryteSnapshot a)
    {
        return a.HouseKind switch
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
    }

    private void DrawComboEditor(WheelSlot slot)
    {
        ImGui.TextColored(WheelTheme.MutedText, "Action steps executed sequentially in one click:");
        if (ImGui.SmallButton("+ Add Step"))
        {
            slot.ComboSteps.Add(new WheelComboStep { ActionType = WheelActionType.PluginMainUi });
            _saveConfig();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Template: GPose Studio"))
        {
            slot.Label = "Start Studio";
            slot.IconCode = 0xF0E7; // Bolt
            slot.ComboSteps =
            [
                new WheelComboStep { ActionType = WheelActionType.PluginMainUi, Target = "LumiaStudio", FallbackCommand = "/lumia" },
                new WheelComboStep { ActionType = WheelActionType.PluginMainUi, Target = "Scena",       FallbackCommand = "/scena" },
                new WheelComboStep { ActionType = WheelActionType.PluginMainUi, Target = "Brio",        FallbackCommand = "/brio" },
                new WheelComboStep { ActionType = WheelActionType.PluginMainUi, Target = "Glamourer",   FallbackCommand = "/glamourer" },
            ];
            _saveConfig();
        }

        ImGui.Spacing();

        string[] stepTypes = ["Plugin UI", "Config UI", "Slash Cmd", "Game Cmd"];
        int removeIdx = -1;

        for (int i = 0; i < slot.ComboSteps.Count; i++)
        {
            var step = slot.ComboSteps[i];
            ImGui.PushID(i);

            int typeIdx = step.ActionType switch
            {
                WheelActionType.PluginConfigUi => 1,
                WheelActionType.SlashCommand   => 2,
                WheelActionType.GameCommand    => 3,
                _ => 0,
            };

            ImGui.SetNextItemWidth(92f);
            if (ImGui.Combo("##stType", ref typeIdx, stepTypes, stepTypes.Length))
            {
                step.ActionType = typeIdx switch
                {
                    1 => WheelActionType.PluginConfigUi,
                    2 => WheelActionType.SlashCommand,
                    3 => WheelActionType.GameCommand,
                    _ => WheelActionType.PluginMainUi,
                };
                _saveConfig();
            }

            ImGui.SameLine(0f, 5f);
            bool hasPicker = step.ActionType is WheelActionType.PluginMainUi or WheelActionType.PluginConfigUi or WheelActionType.SlashCommand;
            float rightW = (hasPicker ? 52f : 0f) + 28f;
            ImGui.SetNextItemWidth(MathF.Max(80f, ImGui.GetContentRegionAvail().X - rightW));
            string t = step.Target;
            string hint = step.ActionType == WheelActionType.GameCommand ? "/gpose" :
                          step.ActionType == WheelActionType.SlashCommand ? "/cmd" : "Plugin InternalName";
            if (ImGui.InputTextWithHint("##stTarget", hint, ref t, 128))
            {
                step.Target = t;
                _saveConfig();
            }

            if (hasPicker)
            {
                ImGui.SameLine(0f, 4f);
                if (ImGui.SmallButton("Pick"))
                {
                    _comboPickerStepIdx = i;
                    if (step.ActionType == WheelActionType.SlashCommand)
                    {
                        _commandSearch = string.Empty;
                        _invoker.RefreshCommands();
                        ImGui.PopID();
                        ImGui.OpenPopup("##MainCommandPicker");
                        ImGui.PushID(i);
                    }
                    else
                    {
                        _pluginSearch = string.Empty;
                        _invoker.RefreshCache(force: true);
                        ImGui.PopID();
                        ImGui.OpenPopup("##InstalledPluginPicker");
                        ImGui.PushID(i);
                    }
                }
            }

            ImGui.SameLine(0f, 4f);
            if (ImGui.SmallButton("X"))
                removeIdx = i;

            ImGui.PopID();
        }

        if (removeIdx >= 0 && removeIdx < slot.ComboSteps.Count)
        {
            slot.ComboSteps.RemoveAt(removeIdx);
            _saveConfig();
        }
    }

    private void DrawSlotIconSection(WheelSlot slot)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Icon:");
        ImGui.SameLine();

        if (slot.GameIconId > 0)
        {
            if (_invoker.TryGetGameIconWrap(slot.GameIconId, out var wrap) && wrap != null)
            {
                ImGui.Image(wrap.Handle, new Vector2(20f, 20f));
                ImGui.SameLine();
            }
            ImGui.TextColored(_config.AccentColor, $"FFXIV Icon #{slot.GameIconId}");
        }
        else if (slot.IconCode > 0)
        {
            string currentIconName = CuratedIcons.FirstOrDefault(x => x.Code == slot.IconCode).Name ?? $"0x{slot.IconCode:X4}";
            using (_iconFont.Push())
                ImGui.TextColored(_config.AccentColor, WheelTheme.CodepointToUtf8(slot.IconCode));
            ImGui.SameLine();
            ImGui.TextColored(WheelTheme.MutedText, currentIconName);
        }
        else
        {
            ImGui.TextColored(WheelTheme.MutedText, $"Auto Monogram ({WheelTheme.BuildMonogram(slot.Label)})");
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("FontAwesome..."))
            ImGui.OpenPopup("##IconPickerPopup");

        ImGui.SameLine();
        if (ImGui.SmallButton("FFXIV Game Icon..."))
            ImGui.OpenPopup("##GameIconPickerPopup");

        if (slot.GameIconId > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Clear Game Icon"))
            {
                slot.GameIconId = 0;
                _saveConfig();
            }
        }

        DrawIconPickerPopup(slot);
        DrawGameIconPickerPopup(slot);
    }

    private void DrawPluginStatusLine(WheelSlot slot)
    {
        if (string.IsNullOrWhiteSpace(slot.Target))
        {
            ImGui.TextColored(WheelTheme.MutedText, "Choose a plugin via 'Pick Plugin...' or enter its InternalName.");
            return;
        }

        if (_invoker.TryGetPluginSnapshot(slot.Target, out var snap))
        {
            if (snap.IsLoaded)
            {
                string uiCaps = (snap.HasMainUi, snap.HasConfigUi) switch
                {
                    (true, true) => "Main UI & Config UI available",
                    (true, false) => "Main UI available",
                    (false, true) => "Config UI only",
                    _ => "No standard UI — set a Fallback Command or use Slash Command mode",
                };
                ImGui.TextColored(WheelTheme.OnlineDot, $"Loaded: {snap.Name}  ·  {uiCaps}");
            }
            else
            {
                ImGui.TextColored(WheelTheme.Warning, $"Installed but currently disabled: {snap.Name}");
            }
        }
        else
        {
            ImGui.TextColored(WheelTheme.MutedText, $"Plugin \"{slot.Target}\" was not found among installed plugins.");
        }
    }

    private void DrawInstalledPluginPickerPopup(WheelSlot slot)
    {
        ImGui.SetNextWindowSize(new Vector2(440f, 360f), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup("##InstalledPluginPicker"))
            return;

        ImGui.TextColored(_config.AccentColor, "Installed Dalamud Plugins");
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##pluginSearch", "Search plugin name...", ref _pluginSearch, 64);
        ImGui.Separator();

        ImGui.BeginChild("##pluginPickerList", new Vector2(0f, -32f), false);
        var plugins = _invoker.GetInstalledPlugins();
        foreach (var p in plugins)
        {
            if (!string.IsNullOrWhiteSpace(_pluginSearch) &&
                !p.Name.Contains(_pluginSearch, StringComparison.OrdinalIgnoreCase) &&
                !p.InternalName.Contains(_pluginSearch, StringComparison.OrdinalIgnoreCase))
                continue;

            string badge = p.IsLoaded ? "[ON]" : "[OFF]";
            string caps = p.HasMainUi ? "UI" : (p.HasConfigUi ? "Cfg" : "Cmd");
            string row = $"{badge} {p.Name}  ({p.InternalName})  [{caps}]";

            if (!p.IsLoaded)
                ImGui.PushStyleColor(ImGuiCol.Text, WheelTheme.MutedText);

            if (ImGui.Selectable($"{row}##pick_p_{p.InternalName}"))
            {
                if (_comboPickerStepIdx >= 0 && _comboPickerStepIdx < slot.ComboSteps.Count)
                {
                    var st = slot.ComboSteps[_comboPickerStepIdx];
                    st.Target = p.InternalName;
                    if (st.ActionType == WheelActionType.PluginMainUi && !p.HasMainUi && p.HasConfigUi)
                        st.ActionType = WheelActionType.PluginConfigUi;
                }
                else
                {
                    slot.Target = p.InternalName;
                    slot.Label = p.Name;
                    if (slot.ActionType == WheelActionType.PluginMainUi && !p.HasMainUi && p.HasConfigUi)
                        slot.ActionType = WheelActionType.PluginConfigUi;
                }
                _comboPickerStepIdx = -1;
                _saveConfig();
                ImGui.CloseCurrentPopup();
            }

            if (!p.IsLoaded)
                ImGui.PopStyleColor();
        }
        ImGui.EndChild();

        if (ImGui.Button("Close", new Vector2(-1f, 0f)))
        {
            _comboPickerStepIdx = -1;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void DrawCommandPickerPopup(WheelSlot slot, bool isFallback)
    {
        string popupId = isFallback ? "##FallbackCommandPicker" : "##MainCommandPicker";
        ImGui.SetNextWindowSize(new Vector2(460f, 360f), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup(popupId))
            return;

        ImGui.TextColored(_config.AccentColor, "Registered Dalamud Commands");
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##cmdSearch", "Search /command or description...", ref _commandSearch, 64);
        ImGui.Separator();

        ImGui.BeginChild("##cmdPickerList", new Vector2(0f, -32f), false);
        var commands = _invoker.GetRegisteredCommands();
        foreach (var c in commands)
        {
            if (!string.IsNullOrWhiteSpace(_commandSearch) &&
                !c.Command.Contains(_commandSearch, StringComparison.OrdinalIgnoreCase) &&
                !c.HelpMessage.Contains(_commandSearch, StringComparison.OrdinalIgnoreCase))
                continue;

            string label = string.IsNullOrWhiteSpace(c.HelpMessage)
                ? c.Command
                : $"{c.Command}  —  {c.HelpMessage}";

            if (ImGui.Selectable($"{label}##pick_cmd_{c.Command}"))
            {
                if (!isFallback && _comboPickerStepIdx >= 0 && _comboPickerStepIdx < slot.ComboSteps.Count)
                {
                    slot.ComboSteps[_comboPickerStepIdx].Target = c.Command;
                }
                else if (isFallback)
                {
                    slot.FallbackCommand = c.Command;
                }
                else
                {
                    slot.Target = c.Command;
                    if (string.IsNullOrWhiteSpace(slot.Label) || slot.Label.StartsWith("Slot "))
                    {
                        string clean = c.Command.TrimStart('/');
                        slot.Label = clean.Length > 0 ? char.ToUpperInvariant(clean[0]) + clean[1..] : c.Command;
                    }
                }
                _comboPickerStepIdx = -1;
                _saveConfig();
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.EndChild();

        if (ImGui.Button("Close", new Vector2(-1f, 0f)))
        {
            _comboPickerStepIdx = -1;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void DrawIconPickerPopup(WheelSlot slot)
    {
        ImGui.SetNextWindowSize(new Vector2(370f, 290f), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup("##IconPickerPopup"))
            return;

        ImGui.TextColored(_config.AccentColor, "Choose FontAwesome Icon");
        ImGui.Separator();

        int cols = 6;
        for (int i = 0; i < CuratedIcons.Length; i++)
        {
            var (code, name) = CuratedIcons[i];
            if (i % cols != 0)
                ImGui.SameLine();

            bool active = slot.GameIconId == 0 && slot.IconCode == code;
            if (active)
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(_config.AccentColor.X, _config.AccentColor.Y, _config.AccentColor.Z, 0.40f));

            bool clicked;
            if (code == 0)
            {
                clicked = ImGui.Button("Aa##icon_mono", new Vector2(48f, 36f));
            }
            else
            {
                using (_iconFont.Push())
                    clicked = ImGui.Button($"{WheelTheme.CodepointToUtf8(code)}##icon_{code}", new Vector2(48f, 36f));
            }

            if (active)
                ImGui.PopStyleColor();

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(name);

            if (clicked)
            {
                slot.GameIconId = 0;
                slot.IconCode = code;
                _saveConfig();
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndPopup();
    }

    private void DrawGameIconPickerPopup(WheelSlot slot)
    {
        ImGui.SetNextWindowSize(new Vector2(380f, 330f), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup("##GameIconPickerPopup"))
            return;

        ImGui.TextColored(_config.AccentColor, "Native FFXIV Game Icons");
        ImGui.Separator();
        ImGui.Spacing();

        int customId = (int)slot.GameIconId;
        ImGui.SetNextItemWidth(140f);
        if (ImGui.InputInt("Custom Icon ID##customGameIcon", ref customId, 1, 100))
        {
            slot.GameIconId = (uint)Math.Clamp(customId, 0, 999999);
            _saveConfig();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Use None"))
        {
            slot.GameIconId = 0;
            _saveConfig();
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        ImGui.Spacing();
        ImGui.TextColored(WheelTheme.MutedText, "Popular FFXIV Icons:");

        int cols = 5;
        for (int i = 0; i < CuratedGameIcons.Length; i++)
        {
            var (id, name) = CuratedGameIcons[i];
            if (i % cols != 0)
                ImGui.SameLine();

            bool active = slot.GameIconId == id;
            if (active)
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(_config.AccentColor.X, _config.AccentColor.Y, _config.AccentColor.Z, 0.45f));

            bool clicked;
            if (_invoker.TryGetGameIconWrap(id, out var wrap) && wrap != null)
            {
                ImGui.PushID((int)id);
                clicked = ImGui.ImageButton(wrap.Handle, new Vector2(44f, 44f));
                ImGui.PopID();
            }
            else
            {
                clicked = ImGui.Button($"{id}##gicon_txt_{id}", new Vector2(52f, 52f));
            }

            if (active)
                ImGui.PopStyleColor();

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{name} (#{id})");

            if (clicked)
            {
                slot.GameIconId = id;
                _saveConfig();
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndPopup();
    }

    private void DrawRingNamePopups(WheelPage page)
    {
        if (ImGui.BeginPopup("##NewRingPopup"))
        {
            ImGui.TextUnformatted("New Ring Name:");
            ImGui.SetNextItemWidth(220f);
            bool enter = ImGui.InputText("##newRingName", ref _newPageName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
            if (ImGui.Button("Create") || enter)
            {
                string name = string.IsNullOrWhiteSpace(_newPageName) ? $"Ring {_config.Pages.Count + 1}" : _newPageName.Trim();
                _config.Pages.Add(new WheelPage
                {
                    Name = name,
                    Slots =
                    [
                        new WheelSlot { Label = "Plugins", ActionType = WheelActionType.SlashCommand, Target = "/xlplugins", IconCode = 0xF12E },
                        new WheelSlot { Label = "Back", ActionType = WheelActionType.SwitchPage, Target = _config.Pages[0].Name, IconCode = 0xF015 },
                    ],
                });
                _editPageIndex = _config.Pages.Count - 1;
                _editSlotIndex = 0;
                _saveConfig();
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

        if (ImGui.BeginPopup("##RenameRingPopup"))
        {
            ImGui.TextUnformatted("Rename Ring:");
            ImGui.SetNextItemWidth(220f);
            bool enter = ImGui.InputText("##renameRingInput", ref _newPageName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
            if (ImGui.Button("Save") || enter)
            {
                string trimmed = _newPageName.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    string oldName = page.Name;
                    page.Name = trimmed;
                    foreach (var p in _config.Pages)
                    {
                        foreach (var s in p.Slots)
                        {
                            if (s.ActionType == WheelActionType.SwitchPage &&
                                string.Equals(s.Target, oldName, StringComparison.OrdinalIgnoreCase))
                                s.Target = trimmed;
                        }
                    }
                    _saveConfig();
                }
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void DrawHotkeyAndBehaviorTab()
    {
        ImGui.TextColored(_config.AccentColor, "Global Trigger Hotkey");
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Current Hotkey:");
        ImGui.SameLine();
        ImGui.TextColored(_config.AccentColor, HotkeyController.FormatHotkey(_config));

        ImGui.SameLine(0f, 18f);
        bool recGlobal = _hotkeys.IsRecording && _hotkeys.RecordingPageIndex < 0;
        if (recGlobal)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(_config.AccentColor.X, _config.AccentColor.Y, _config.AccentColor.Z, 0.42f));
            if (ImGui.Button("Press any key or Mouse 3/4/5... (ESC to cancel)"))
                _hotkeys.CancelRecording();
            ImGui.PopStyleColor();
        }
        else
        {
            if (ImGui.Button("Record Global Hotkey"))
                _hotkeys.StartRecordingGlobal();
        }

        ImGui.Spacing();
        ImGui.TextColored(WheelTheme.MutedText, "Quick Presets:");
        ImGui.SameLine();
        if (ImGui.SmallButton("Alt + Q")) { SetHotkey(0x51, false, true, false); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Middle Mouse")) { SetHotkey(HotkeyController.VkMButton, false, false, false); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Mouse 4")) { SetHotkey(HotkeyController.VkXButton1, false, false, false); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Mouse 5")) { SetHotkey(HotkeyController.VkXButton2, false, false, false); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Ctrl + Space")) { SetHotkey(0x20, true, false, false); }

        if (HotkeyController.IsBareAlphanumericWarning(_config.TriggerKeyCode, _config.RequireCtrl, _config.RequireAlt, _config.RequireShift) &&
            !_config.BlockWhenGameChatActive)
        {
            ImGui.TextColored(WheelTheme.Warning,
                "Tip: Enable 'Block hotkeys while typing in FFXIV Chat Box' below so letter keys don't trigger while chatting.");
        }

        ImGui.Spacing();
        ImGui.TextColored(_config.AccentColor, "Per-Ring Dedicated Hotkeys (Optional)");
        ImGui.Separator();
        for (int i = 0; i < _config.Pages.Count; i++)
        {
            var p = _config.Pages[i];
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{p.Name}:");
            ImGui.SameLine(155f);
            ImGui.TextColored(p.HotkeyKeyCode > 0 ? _config.AccentColor : WheelTheme.MutedText,
                HotkeyController.FormatPageHotkey(p));
            ImGui.SameLine(310f);

            bool recThis = _hotkeys.IsRecording && _hotkeys.RecordingPageIndex == i;
            if (recThis)
            {
                if (ImGui.SmallButton($"Listening... (ESC)##rec_p_{i}"))
                    _hotkeys.CancelRecording();
            }
            else
            {
                if (ImGui.SmallButton($"Record##rec_p_{i}"))
                    _hotkeys.StartRecordingForPage(i);
                if (p.HotkeyKeyCode > 0)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Clear##clr_p_{i}"))
                    {
                        p.HotkeyKeyCode = 0;
                        p.HotkeyCtrl = false;
                        p.HotkeyAlt = false;
                        p.HotkeyShift = false;
                        _saveConfig();
                    }
                }
            }

            ImGui.SameLine(445f);
            bool disGpose = p.DisableInGpose;
            if (ImGui.Checkbox($"Disable in GPose##dis_gp_p_{i}", ref disGpose))
            {
                p.DisableInGpose = disGpose;
                _saveConfig();
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(_config.AccentColor, "Interaction, Navigation & Audio");
        ImGui.Separator();
        ImGui.Spacing();

        int mode = (int)_config.ActivationMode;
        string[] modes =
        [
            "Hold to Open & Release to Select (Recommended)",
            "Toggle (Press Hotkey to Open, Click Slice to Run)",
        ];
        ImGui.SetNextItemWidth(380f);
        if (ImGui.Combo("Activation Mode", ref mode, modes, modes.Length))
        {
            _config.ActivationMode = (WheelActivationMode)mode;
            _saveConfig();
        }

        int origin = (int)_config.SpawnOrigin;
        string[] origins = ["At Mouse Cursor", "Screen Center"];
        ImGui.SetNextItemWidth(380f);
        if (ImGui.Combo("Spawn Position", ref origin, origins, origins.Length))
        {
            _config.SpawnOrigin = (WheelSpawnOrigin)origin;
            _saveConfig();
        }

        ImGui.Spacing();

        bool hoverSwitch = _config.HoverAutoSwitchEnabled;
        if (ImGui.Checkbox("Auto-switch sub-ring when hovering a 'Switch Ring' slot", ref hoverSwitch))
        {
            _config.HoverAutoSwitchEnabled = hoverSwitch;
            _saveConfig();
        }
        if (_config.HoverAutoSwitchEnabled)
        {
            ImGui.SameLine();
            int delay = _config.HoverAutoSwitchDelayMs;
            ImGui.SetNextItemWidth(130f);
            if (ImGui.SliderInt("Delay##hoverDelay", ref delay, 120, 800, "%d ms"))
            {
                _config.HoverAutoSwitchDelayMs = delay;
                _saveConfig();
            }
        }

        bool blockChat = _config.BlockWhenGameChatActive;
        if (ImGui.Checkbox("Block hotkeys while typing in FFXIV Chat Box", ref blockChat))
        {
            _config.BlockWhenGameChatActive = blockChat;
            _saveConfig();
        }

        bool uiSounds = _config.EnableUiSounds;
        if (ImGui.Checkbox("Play subtle FFXIV UI sound effects on hover & select", ref uiSounds))
        {
            _config.EnableUiSounds = uiSounds;
            _saveConfig();
        }

        bool allowScroll = _config.AllowScrollPageSwitch;
        if (ImGui.Checkbox("Switch rings with Mouse Scroll Wheel while open", ref allowScroll))
        {
            _config.AllowScrollPageSwitch = allowScroll;
            _saveConfig();
        }

        bool rightClickCancel = _config.CloseOnRightClick;
        if (ImGui.Checkbox("Close / Cancel wheel on Right-Click", ref rightClickCancel))
        {
            _config.CloseOnRightClick = rightClickCancel;
            _saveConfig();
        }

        bool rememberPage = _config.RememberLastPage;
        if (ImGui.Checkbox("Remember last active ring", ref rememberPage))
        {
            _config.RememberLastPage = rememberPage;
            _saveConfig();
        }

        bool disableCutscene = _config.DisableInCutscene;
        if (ImGui.Checkbox("Disable hotkey during story cutscenes (GPose always allowed)", ref disableCutscene))
        {
            _config.DisableInCutscene = disableCutscene;
            _saveConfig();
        }

        bool disableCombat = _config.DisableInCombat;
        if (ImGui.Checkbox("Disable hotkey during Combat", ref disableCombat))
        {
            _config.DisableInCombat = disableCombat;
            _saveConfig();
        }

        bool disableDuty = _config.DisableInDuty;
        if (ImGui.Checkbox("Disable hotkey inside Duty / Instances (GPose Explorer Mode still allowed)", ref disableDuty))
        {
            _config.DisableInDuty = disableDuty;
            _saveConfig();
        }

        bool autoGpose = _config.AutoSwitchGposePage;
        if (ImGui.Checkbox("Auto-select dedicated ring inside GPose", ref autoGpose))
        {
            _config.AutoSwitchGposePage = autoGpose;
            _saveConfig();
        }

        if (_config.AutoSwitchGposePage && _config.Pages.Count > 0)
        {
            int gposeIdx = Math.Clamp(_config.GposePageIndex, 0, _config.Pages.Count - 1);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(180f);
            if (ImGui.BeginCombo("##GposeRingCombo", _config.Pages[gposeIdx].Name))
            {
                for (int i = 0; i < _config.Pages.Count; i++)
                {
                    if (ImGui.Selectable($"{_config.Pages[i].Name}##gp_{i}", i == gposeIdx))
                    {
                        _config.GposePageIndex = i;
                        _saveConfig();
                    }
                }
                ImGui.EndCombo();
            }
        }
    }

    private void DrawAppearanceTab()
    {
        ImGui.TextColored(_config.AccentColor, "Layout Presets");
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.Button("Standard Dark Glass"))
        {
            _config.ApplyStylePreset(miniCompact: false);
            _saveConfig();
        }
        ImGui.SameLine();
        if (ImGui.Button("Mini Compact Ring (Icon-Only)"))
        {
            _config.ApplyStylePreset(miniCompact: true);
            _saveConfig();
        }

        ImGui.Spacing();
        ImGui.TextColored(_config.AccentColor, "Minimalist Dark Glass Style");
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(_config.AccentColor, "Wheel Theme & Colors");
        ImGui.Separator();
        ImGui.Spacing();

        int themeIdx = (int)_config.ThemePreset;
        string[] themeNames =
        [
            WheelTheme.GetThemeName(WheelThemePreset.ObsidianGlass),
            WheelTheme.GetThemeName(WheelThemePreset.FfxivHydaelyn),
            WheelTheme.GetThemeName(WheelThemePreset.SolutionNine),
            WheelTheme.GetThemeName(WheelThemePreset.FrostLight),
            WheelTheme.GetThemeName(WheelThemePreset.SakuraPlum),
            WheelTheme.GetThemeName(WheelThemePreset.StealthOutline),
            WheelTheme.GetThemeName(WheelThemePreset.Custom),
        ];
        ImGui.SetNextItemWidth(250f);
        if (ImGui.Combo("Wheel Theme##themePreset", ref themeIdx, themeNames, themeNames.Length))
        {
            _config.ThemePreset = (WheelThemePreset)themeIdx;
            _saveConfig();
        }
        if (_config.ThemePreset != WheelThemePreset.Custom)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Apply Theme Accent"))
            {
                var pal = WheelTheme.ResolvePalette(_config);
                _config.AccentColor = pal.RecommendedAccent;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Set the Global Accent Color to this theme's signature accent color.");
        }
        else
        {
            ImGui.Spacing();
            Vector4 cFill = _config.CustomSliceFill;
            if (ImGui.ColorEdit4("Slice Base Fill##custFill", ref cFill, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
            {
                _config.CustomSliceFill = new Vector4(cFill.X, cFill.Y, cFill.Z, 1f);
                _saveConfig();
            }
            ImGui.SameLine(0f, 14f);
            Vector4 cHub = _config.CustomHubFill;
            if (ImGui.ColorEdit4("Center Hub##custHub", ref cHub, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
            {
                _config.CustomHubFill = new Vector4(cHub.X, cHub.Y, cHub.Z, 1f);
                _saveConfig();
            }
            ImGui.SameLine(0f, 14f);
            Vector4 cBorder = _config.CustomBorderColor;
            if (ImGui.ColorEdit4("Border##custBorder", ref cBorder, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
            {
                _config.CustomBorderColor = cBorder;
                _saveConfig();
            }
            ImGui.SameLine(0f, 14f);
            Vector4 cText = _config.CustomTextColor;
            if (ImGui.ColorEdit4("Text##custText", ref cText, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
            {
                _config.CustomTextColor = new Vector4(cText.X, cText.Y, cText.Z, 1f);
                _saveConfig();
            }
        }

        ImGui.Spacing();

        Vector4 accent = _config.AccentColor;
        if (ImGui.ColorEdit4("Accent Color", ref accent, ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoInputs))
        {
            _config.AccentColor = new Vector4(accent.X, accent.Y, accent.Z, 1f);
            _saveConfig();
        }

        ImGui.SameLine(0f, 14f);
        foreach (var (name, presetCol) in WheelTheme.AccentPresets)
        {
            if (ImGui.ColorButton($"##preset_{name}", presetCol, ImGuiColorEditFlags.NoAlpha, new Vector2(20f, 20f)))
            {
                _config.AccentColor = presetCol;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(name);
            ImGui.SameLine(0f, 5f);
        }
        ImGui.NewLine();

        ImGui.Spacing();

        bool autoScale = _config.AutoScaleResolution;
        if (ImGui.Checkbox("Auto-Scale for 2K / 4K & Dalamud UI Scale", ref autoScale))
        {
            _config.AutoScaleResolution = autoScale;
            _saveConfig();
        }
        ImGui.SameLine(0f, 10f);
        float liveScale = WheelOverlay.GetResolutionScale(_config);
        ImGui.TextColored(WheelTheme.MutedText, $"(Active: {liveScale:0.00}x)");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Automatically scales the wheel on 1440p (2K), 2160p (4K), ultrawide monitors, and GPose hotsampling while staying 1.00x on 1080p.");

        ImGui.Spacing();

        float outer = _config.OuterRadius;
        ImGui.SetNextItemWidth(280f);
        if (ImGui.SliderFloat("Outer Radius", ref outer, 76f, 280f, "%.0f px"))
        {
            _config.OuterRadius = outer;
            _config.InnerRadius = MathF.Min(_config.InnerRadius, outer - 28f);
            _saveConfig();
        }

        float inner = _config.InnerRadius;
        ImGui.SetNextItemWidth(280f);
        if (ImGui.SliderFloat("Center Deadzone Radius", ref inner, 24f, MathF.Max(34f, _config.OuterRadius - 28f), "%.0f px"))
        {
            _config.InnerRadius = inner;
            _saveConfig();
        }

        float gap = _config.SliceGapDeg;
        ImGui.SetNextItemWidth(280f);
        if (ImGui.SliderFloat("Slice Gap", ref gap, 0f, 6f, "%.1f deg"))
        {
            _config.SliceGapDeg = gap;
            _saveConfig();
        }

        float opacity = _config.BackgroundOpacity;
        ImGui.SetNextItemWidth(280f);
        if (ImGui.SliderFloat("Glass Opacity", ref opacity, 0.40f, 0.96f, "%.2f"))
        {
            _config.BackgroundOpacity = opacity;
            _saveConfig();
        }

        float iconScale = _config.IconScale;
        ImGui.SetNextItemWidth(280f);
        if (ImGui.SliderFloat("Icon Scale", ref iconScale, 0.65f, 1.75f, "%.2fx"))
        {
            _config.IconScale = iconScale;
            _saveConfig();
        }

        float labelScale = _config.LabelScale;
        ImGui.SetNextItemWidth(280f);
        if (ImGui.SliderFloat("Label Scale", ref labelScale, 0.65f, 1.60f, "%.2fx"))
        {
            _config.LabelScale = labelScale;
            _saveConfig();
        }

        float animSpeed = _config.AnimationSpeed;
        ImGui.SetNextItemWidth(280f);
        if (ImGui.SliderFloat("Animation Speed (0 = Instant)", ref animSpeed, 0f, 30f, "%.0f"))
        {
            _config.AnimationSpeed = animSpeed;
            _saveConfig();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        bool showIcons = _config.ShowIcons;
        if (ImGui.Checkbox("Show Slice Icons", ref showIcons)) { _config.ShowIcons = showIcons; _saveConfig(); }

        bool showLabels = _config.ShowLabels;
        if (ImGui.Checkbox("Show Slice Labels", ref showLabels)) { _config.ShowLabels = showLabels; _saveConfig(); }

        bool showDots = _config.ShowStatusDot;
        if (ImGui.Checkbox("Show Status Indicator Dots", ref showDots)) { _config.ShowStatusDot = showDots; _saveConfig(); }

        bool showCenter = _config.ShowCenterInfo;
        if (ImGui.Checkbox("Show Center Hub Info & Page Dots", ref showCenter)) { _config.ShowCenterInfo = showCenter; _saveConfig(); }

        bool showGuide = _config.ShowFlickGuide;
        if (ImGui.Checkbox("Show Subtle Flick Direction Guide", ref showGuide)) { _config.ShowFlickGuide = showGuide; _saveConfig(); }
    }

    private void DrawImportExportTab()
    {
        ImGui.TextColored(_config.AccentColor, "Export Current Configuration");
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextWrapped("Copy your entire QuickWheel setup (rings, slots, icons, colors, and settings) to your clipboard as a compact shareable code for backup or sharing.");
        ImGui.Spacing();

        if (ImGui.Button("Copy Export Code to Clipboard", new Vector2(240f, 0f)))
        {
            try
            {
                string code = WheelConfig.ExportToCode(_config);
                ImGui.SetClipboardText(code);
                _importExportStatus = $"Copied export code to clipboard ({code.Length} characters).";
                _importExportError = false;
            }
            catch (Exception ex)
            {
                _importExportStatus = $"Export failed: {ex.Message}";
                _importExportError = true;
            }
        }

        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(_config.AccentColor, "Import Configuration");
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextWrapped("Paste a QuickWheel export code (QW1:...) or JSON configuration below, then click 'Import & Apply'.");
        ImGui.Spacing();

        if (ImGui.Button("Paste from Clipboard"))
        {
            _importBuffer = ImGui.GetClipboardText() ?? string.Empty;
        }
        ImGui.SameLine();
        if (ImGui.Button("Import & Apply"))
        {
            if (WheelConfig.TryImportFromCode(_importBuffer, out var parsed, out string err) && parsed != null)
            {
                _config.CopyFrom(parsed);
                _editPageIndex = 0;
                _editSlotIndex = 0;
                _saveConfig();
                _importExportStatus = $"Successfully imported {_config.Pages.Count} ring(s)!";
                _importExportError = false;
            }
            else
            {
                _importExportStatus = err;
                _importExportError = true;
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Clear Box"))
            _importBuffer = string.Empty;

        ImGui.Spacing();
        ImGui.InputTextMultiline("##importCodeBox", ref _importBuffer, 65536, new Vector2(-1f, 160f));

        if (!string.IsNullOrEmpty(_importExportStatus))
        {
            ImGui.Spacing();
            ImGui.TextColored(_importExportError ? WheelTheme.Danger : WheelTheme.OnlineDot, _importExportStatus);
        }
    }

    private void AutoFillCurrentPageFromInstalledPlugins(WheelPage page)
    {
        _invoker.RefreshCache(force: true);
        var candidates = _invoker.GetInstalledPlugins()
            .Where(p => p.IsLoaded && (p.HasMainUi || p.HasConfigUi) &&
                        !string.Equals(p.InternalName, "QuickWheel", StringComparison.OrdinalIgnoreCase))
            .Take(8)
            .ToList();

        if (candidates.Count == 0)
            return;

        page.Slots.Clear();
        foreach (var p in candidates)
        {
            page.Slots.Add(new WheelSlot
            {
                Label = p.Name,
                ActionType = p.HasMainUi ? WheelActionType.PluginMainUi : WheelActionType.PluginConfigUi,
                Target = p.InternalName,
                IconCode = GuessIconForPlugin(p.InternalName),
            });
        }

        _editSlotIndex = 0;
    }

    private static int GuessIconForPlugin(string internalName)
    {
        string n = internalName.ToLowerInvariant();
        if (n.Contains("lumia") || n.Contains("light") || n.Contains("helesthetic")) return 0xF0EB;
        if (n.Contains("scena") || n.Contains("ktisis") || n.Contains("stage")) return 0xF1B2;
        if (n.Contains("brio") || n.Contains("gpose") || n.Contains("cam")) return 0xF030;
        if (n.Contains("penumbra") || n.Contains("color")) return 0xF53F;
        if (n.Contains("glamour") || n.Contains("mare") || n.Contains("customize")) return 0xF553;
        if (n.Contains("simple") || n.Contains("tweak") || n.Contains("config")) return 0xF1DE;
        return 0;
    }

    private void DrawCollectiblePickerPopup(WheelSlot slot)
    {
        if (!ImGui.BeginPopup("##CollectibleVisualPicker"))
            return;

        string kindTitle = _collectiblePickerKind switch
        {
            CollectibleKind.Emote   => "Pick FFXIV Emote",
            CollectibleKind.Mount   => "Pick FFXIV Mount",
            CollectibleKind.Minion  => "Pick FFXIV Minion",
            CollectibleKind.Fashion => "Pick Fashion Accessory",
            _ => "Pick FFXIV Action",
        };

        ImGui.TextColored(_config.AccentColor, kindTitle);
        ImGui.SameLine(315f);
        ImGui.Checkbox("Unlocked only", ref _collectibleUnlockedOnly);
        ImGui.Separator();

        ImGui.SetNextItemWidth(430f);
        ImGui.InputTextWithHint("##colSearch", "Search by name or command...", ref _collectibleSearch, 64);
        ImGui.Spacing();

        var items = _invoker.GameBridge.GetCollectibles(_collectiblePickerKind, _collectibleUnlockedOnly);

        ImGui.BeginChild("##colScroll", new Vector2(430f, 320f), true);
        if (items.Count == 0)
        {
            ImGui.TextColored(WheelTheme.MutedText, "No unlocked items found (or character is not logged in).");
        }
        else
        {
            int shown = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!string.IsNullOrWhiteSpace(_collectibleSearch) &&
                    !item.Name.Contains(_collectibleSearch, StringComparison.OrdinalIgnoreCase) &&
                    !item.Command.Contains(_collectibleSearch, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (shown >= 350)
                {
                    ImGui.TextColored(WheelTheme.MutedText, "...type to narrow results...");
                    break;
                }

                shown++;
                ImGui.PushID((int)item.RowId);
                if (_invoker.TryGetGameIconWrap(item.IconId, out var wrap) && wrap != null)
                {
                    ImGui.Image(wrap.Handle, new Vector2(22f, 22f));
                    ImGui.SameLine(0f, 8f);
                }

                bool locked = !item.IsUnlocked;
                if (locked)
                    ImGui.PushStyleColor(ImGuiCol.Text, WheelTheme.MutedText);

                string rowText = _collectiblePickerKind == CollectibleKind.Emote
                    ? $"{item.Name}   ({item.Command})"
                    : item.Name;

                if (ImGui.Selectable($"{rowText}##col_row", false, ImGuiSelectableFlags.None, new Vector2(0f, 22f)))
                {
                    slot.Label = item.Name.Length > 28 ? item.Name[..28] : item.Name;
                    slot.Target = item.Command;
                    slot.GameIconId = item.IconId;
                    _saveConfig();
                    ImGui.CloseCurrentPopup();
                }

                if (locked)
                    ImGui.PopStyleColor();
                ImGui.PopID();
            }
        }
        ImGui.EndChild();

        if (ImGui.Button("Close", new Vector2(-1f, 0f)))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    private void DrawControllerTab()
    {
        var snap = _gamepad.PollState(_config, forceScan: true);
        float availH = MathF.Max(260f, ImGui.GetContentRegionAvail().Y);

        // Left Pane: Live Controller Status & Visual Analog Stick Tester
        ImGui.BeginChild("##ControllerTesterPane", new Vector2(280f, availH), true);
        {
            ImGui.TextColored(_config.AccentColor, "Live Controller Tester");
            ImGui.Separator();
            ImGui.Spacing();

            // Connection badge
            Vector4 statusCol = snap.Connected ? WheelTheme.OnlineDot : WheelTheme.OfflineDot;
            ImGui.TextColored(statusCol, snap.Connected ? $"● Connected ({snap.BackendName})" : "● Disconnected");
            if (!snap.Connected)
            {
                ImGui.TextWrapped("Connect an Xbox, PlayStation, or third-party controller (XInput or DirectInput) to test live input.");
            }

            ImGui.Spacing();

            // Visual Stick Radar (shows live stick position + deadzone circle!)
            float boxSide = MathF.Min(ImGui.GetContentRegionAvail().X, 185f);
            float padX = MathF.Max(0f, (ImGui.GetContentRegionAvail().X - boxSide) * 0.5f);
            if (padX > 0f)
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + padX);

            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 boxSize = new(boxSide, boxSide);
            Vector2 center = origin + boxSize * 0.5f;
            float rMax = boxSide * 0.42f;
            float rDead = rMax * Math.Clamp(_config.GamepadStickDeadzone, 0.12f, 0.70f);

            ImGui.InvisibleButton("##StickTesterCanvas", boxSize);
            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + boxSize, WheelTheme.ToU32(0.045f, 0.052f, 0.072f, 0.78f), 8f);
            dl.AddRect(origin, origin + boxSize, WheelTheme.ToU32(0.75f, 0.85f, 1.00f, 0.14f), 8f);

            // Crosshair + outer range + deadzone circle
            dl.AddLine(new Vector2(center.X - rMax, center.Y), new Vector2(center.X + rMax, center.Y), WheelTheme.ToU32(0.60f, 0.70f, 0.85f, 0.16f), 1f);
            dl.AddLine(new Vector2(center.X, center.Y - rMax), new Vector2(center.X, center.Y + rMax), WheelTheme.ToU32(0.60f, 0.70f, 0.85f, 0.16f), 1f);
            dl.AddCircle(center, rMax, WheelTheme.ToU32(0.75f, 0.85f, 1.00f, 0.24f), 40, 1.2f);
            dl.AddCircleFilled(center, rDead, WheelTheme.ToU32(0.95f, 0.74f, 0.30f, 0.08f), 32);
            dl.AddCircle(center, rDead, WheelTheme.ToU32(_config.AccentColor, 0.45f), 32, 1.1f);

            Vector2 activeStick = _config.GamepadUseLeftStick ? snap.LeftStick : snap.RightStick;
            float mag = activeStick.Length();
            Vector2 clamped = mag > 1f ? activeStick / mag : activeStick;
            Vector2 dotPos = center + clamped * rMax;
            bool outsideDeadzone = snap.Connected && mag >= _config.GamepadStickDeadzone;

            if (snap.Connected && mag > 0.02f)
            {
                dl.AddLine(center, dotPos, WheelTheme.ToU32(outsideDeadzone ? _config.AccentColor : WheelTheme.MutedText, 0.70f), 2f);
            }
            dl.AddCircleFilled(dotPos, outsideDeadzone ? 6.5f : 5.0f,
                WheelTheme.ToU32(outsideDeadzone ? _config.AccentColor : WheelTheme.MutedText, snap.Connected ? 0.96f : 0.40f), 16);

            ImGui.Spacing();
            ImGui.TextColored(WheelTheme.MutedText, $"Aim Stick ({(_config.GamepadUseLeftStick ? "Left" : "Right")}): X={activeStick.X:+0.00;-0.00}  Y={activeStick.Y:+0.00;-0.00}");
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(WheelTheme.MutedText, "Pressed Buttons:");
            ImGui.TextWrapped(snap.Connected ? GamepadController.GetActiveButtonsText(snap.Buttons) : "—");
            if (snap.Connected && snap.RawButtonsMask != 0)
                ImGui.TextColored(WheelTheme.MutedText, $"Raw Mask: 0x{snap.RawButtonsMask:X4}");
        }
        ImGui.EndChild();

        ImGui.SameLine();

        // Right Pane: Gamepad Settings & Usage Guide
        ImGui.BeginChild("##ControllerSettingsPane", new Vector2(0f, availH), true);
        {
            ImGui.TextColored(_config.AccentColor, "Gamepad / Controller Settings");
            ImGui.Separator();
            ImGui.Spacing();

            bool enableGp = _config.EnableGamepad;
            if (ImGui.Checkbox("Enable Gamepad / Controller Support", ref enableGp))
            {
                _config.EnableGamepad = enableGp;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Supports Xbox, PlayStation, and third-party controllers via XInput with automatic DirectInput fallback.");

            ImGui.BeginDisabled(!_config.EnableGamepad);
            ImGui.Spacing();

            // Trigger Combo Preset
            int presetIdx = (int)_config.GamepadTriggerPreset;
            string[] presetNames =
            [
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.LbRb),
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.LbL3),
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.RbR3),
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.L3R3),
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.BackL3),
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.BackStart),
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.L3Only),
                GamepadController.GetTriggerPresetName(GamepadTriggerPreset.R3Only),
            ];
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Trigger Combo##gpTrigger", ref presetIdx, presetNames, presetNames.Length))
            {
                _config.GamepadTriggerPreset = (GamepadTriggerPreset)presetIdx;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Follows your Activation Mode (Hold-to-Open or Toggle) from the Hotkey & Behavior tab.");

            // Aim Stick
            int stickIdx = _config.GamepadUseLeftStick ? 1 : 0;
            string[] stickNames = ["Right Stick (Recommended — keep walking)", "Left Stick"];
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Aim Stick##gpStick", ref stickIdx, stickNames, stickNames.Length))
            {
                _config.GamepadUseLeftStick = stickIdx == 1;
                _saveConfig();
            }

            // Deadzone
            float dz = _config.GamepadStickDeadzone;
            ImGui.SetNextItemWidth(250f);
            if (ImGui.SliderFloat("Stick Deadzone##gpDz", ref dz, 0.12f, 0.65f, "%.2f"))
            {
                _config.GamepadStickDeadzone = dz;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Increase if your controller has slight stick drift. Watch the gold circle on the left tester.");

            // Invert Y (for DirectInput controllers)
            bool invertY = _config.GamepadInvertY;
            if (ImGui.Checkbox("Invert Aim Stick Y-Axis", ref invertY))
            {
                _config.GamepadInvertY = invertY;
                _saveConfig();
            }

            ImGui.Spacing();
            bool hoverExec = _config.GamepadHoverAutoExecute;
            if (ImGui.Checkbox("Hover Stick to Auto-Execute (no A / trigger release needed)", ref hoverExec))
            {
                _config.GamepadHoverAutoExecute = hoverExec;
                _saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Hold your Aim Stick on any slice or Atlas destination until the outer progress arc fills to execute automatically without lifting your thumb to press A.");

            if (_config.GamepadHoverAutoExecute)
            {
                int execDelay = _config.GamepadHoverExecuteDelayMs;
                ImGui.SetNextItemWidth(250f);
                if (ImGui.SliderInt("Hover Execute Delay##gpExecDelay", ref execDelay, 250, 1000, "%d ms"))
                {
                    _config.GamepadHoverExecuteDelayMs = execDelay;
                    _saveConfig();
                }
            }

            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(_config.AccentColor, "How to Use on Controller");
            DrawWrappedBullet("Open Wheel: Hold (or press in Toggle mode) your Trigger Combo — wheel spawns centered on screen.");
            DrawWrappedBullet("Select Slice: Tilt your Aim Stick toward any slice, then release Trigger Combo, press A / Cross, or hold stick if Hover Auto-Execute is enabled.");
            DrawWrappedBullet("Cancel: Return stick to center before releasing, or press B / Circle.");
            DrawWrappedBullet("Switch Rings / Atlas Pages: Press D-Pad Left or D-Pad Right.");
            DrawWrappedBullet("2-Ring Atlas (Teleport / Friends / Gearsets): Aim at Region/Friend/Role, hold 0.36s or press A to enter Outer Ring, aim at destination, then release, press A, or hold stick to execute (press B to go back).");
        }
        ImGui.EndChild();
    }

    private static void DrawWrappedBullet(string text)
    {
        ImGui.Bullet();
        ImGui.TextWrapped(text);
    }

    private void SetHotkey(int vk, bool ctrl, bool alt, bool shift)
    {
        _config.TriggerKeyCode = vk;
        _config.RequireCtrl = ctrl;
        _config.RequireAlt = alt;
        _config.RequireShift = shift;
        _hotkeys.CancelRecording();
        _saveConfig();
    }

    private void ClampSelection()
    {
        if (_config.Pages.Count == 0)
        {
            _editPageIndex = 0;
            _editSlotIndex = 0;
            return;
        }

        _editPageIndex = Math.Clamp(_editPageIndex, 0, _config.Pages.Count - 1);
        int slotCount = _config.Pages[_editPageIndex].Slots.Count;
        _editSlotIndex = slotCount == 0 ? 0 : Math.Clamp(_editSlotIndex, 0, slotCount - 1);
    }
}
