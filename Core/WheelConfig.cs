using System.IO.Compression;
using System.Numerics;
using System.Text;
using Dalamud.Configuration;
using Newtonsoft.Json;

namespace QuickWheel.Core;

public enum WheelActionType
{
    PluginMainUi = 0,
    PluginConfigUi = 1,
    SlashCommand = 2,
    SwitchPage = 3,
    GameCommand = 4,
    MultiAction = 5,
    Teleport = 6,
    FriendEstate = 7,
}

public enum WheelActivationMode
{
    HoldToOpen = 0,
    Toggle = 1,
}

public enum WheelSpawnOrigin
{
    AtCursor = 0,
    ScreenCenter = 1,
}

[Serializable]
public sealed class WheelComboStep
{
    public WheelActionType ActionType { get; set; } = WheelActionType.PluginMainUi;
    public string Target { get; set; } = string.Empty;
    public string FallbackCommand { get; set; } = string.Empty;

    public WheelComboStep Clone() => new()
    {
        ActionType = ActionType,
        Target = Target,
        FallbackCommand = FallbackCommand,
    };
}

[Serializable]
public sealed class WheelSlot
{
    public string Label { get; set; } = "New Slot";
    public WheelActionType ActionType { get; set; } = WheelActionType.SlashCommand;

    /// <summary>
    /// InternalName of plugin (for PluginMainUi/PluginConfigUi),
    /// slash command string (for SlashCommand/GameCommand), or page name (for SwitchPage).
    /// </summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>
    /// Optional fallback slash command if the target plugin does not expose OpenMainUi/OpenConfigUi.
    /// </summary>
    public string FallbackCommand { get; set; } = string.Empty;

    /// <summary>
    /// Unicode codepoint of FontAwesomeIcon (0 = show automatic monogram badge).
    /// </summary>
    public int IconCode { get; set; }

    /// <summary>
    /// Optional native FFXIV Game Icon ID (0 = use FontAwesome / monogram instead).
    /// </summary>
    public uint GameIconId { get; set; }

    public bool UseCustomColor { get; set; }
    public Vector4 CustomColor { get; set; } = new(0.95f, 0.74f, 0.30f, 1.00f);

    /// <summary>
    /// Sequential steps executed when ActionType == MultiAction (Studio Combo).
    /// </summary>
    public List<WheelComboStep> ComboSteps { get; set; } = [];

    public WheelSlot Clone() => new()
    {
        Label = Label,
        ActionType = ActionType,
        Target = Target,
        FallbackCommand = FallbackCommand,
        IconCode = IconCode,
        GameIconId = GameIconId,
        UseCustomColor = UseCustomColor,
        CustomColor = CustomColor,
        ComboSteps = ComboSteps.Select(s => s.Clone()).ToList(),
    };
}

[Serializable]
public sealed class CachedFriendEstate
{
    public int RowIndex { get; set; }
    public string EstateType { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public uint GilCost { get; set; }

    public string CostText => GilCost == 0 ? "Free" : $"{GilCost} Gil";

    public string ShortLabel
    {
        get
        {
            string kind = EstateType.Contains("Apartment", StringComparison.OrdinalIgnoreCase)
                ? "Apartment"
                : (EstateType.Contains("Private", StringComparison.OrdinalIgnoreCase)
                    ? "Private Estate"
                    : (string.IsNullOrWhiteSpace(EstateType) ? "Estate" : EstateType));
            return string.IsNullOrWhiteSpace(District) ? kind : $"{kind} · {District}";
        }
    }

    public CachedFriendEstate Clone() => new()
    {
        RowIndex = RowIndex,
        EstateType = EstateType,
        Address = Address,
        District = District,
        GilCost = GilCost,
    };
}

[Serializable]
public sealed class AtlasFriendEntry
{
    public ulong ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public List<CachedFriendEstate> CachedEstates { get; set; } = [];

    public AtlasFriendEntry Clone() => new()
    {
        ContentId = ContentId,
        Name = Name,
        Label = Label,
        CachedEstates = CachedEstates.Select(e => e.Clone()).ToList(),
    };
}

[Serializable]
public sealed class WheelPage
{
    public string Name { get; set; } = "Default";
    public List<WheelSlot> Slots { get; set; } = [];

    /// <summary>
    /// When true, this ring dynamically renders a 2-ring Concentric Teleport Atlas:
    /// Inner Ring = unlocked FFXIV Regions (Home & Favs, La Noscea, Black Shroud, etc.),
    /// Outer Ring = Aetherytes of the hovered/locked region.
    /// </summary>
    public bool IsTeleportAtlas { get; set; }

    /// <summary>
    /// When true, this ring renders a dedicated 2-ring Friend Estate Atlas:
    /// Inner Ring = Curated Friends, Outer Ring = That friend's Estates (Apartments / Private Estate) with auto-select teleport.
    /// </summary>
    public bool IsFriendAtlas { get; set; }

    /// <summary>
    /// For Teleport Atlas rings: place newest unlocked expansion regions on Atlas Page 1.
    /// </summary>
    public bool AtlasNewestFirst { get; set; } = true;

    // Optional dedicated per-ring trigger hotkey (0 = none)
    public int HotkeyKeyCode { get; set; }
    public bool HotkeyCtrl { get; set; }
    public bool HotkeyAlt { get; set; }
    public bool HotkeyShift { get; set; }
    public bool DisableInGpose { get; set; }
}

[Serializable]
public sealed class WheelConfig : IPluginConfiguration
{
    private const string ExportPrefix = "QW1:";

    public int Version { get; set; } = 2;

    // Activation & Input
    public bool Enabled { get; set; } = true;
    public WheelActivationMode ActivationMode { get; set; } = WheelActivationMode.HoldToOpen;
    public WheelSpawnOrigin SpawnOrigin { get; set; } = WheelSpawnOrigin.AtCursor;

    // Default global hotkey: Alt + Q (VK_Q = 0x51). Supports mouse buttons too (0x04 MMB, 0x05 X1, 0x06 X2).
    public int TriggerKeyCode { get; set; } = 0x51;
    public bool RequireCtrl { get; set; }
    public bool RequireAlt { get; set; } = true;
    public bool RequireShift { get; set; }

    // Behavior
    public bool AllowScrollPageSwitch { get; set; } = true;
    public bool HoverAutoSwitchEnabled { get; set; } = true;
    public int HoverAutoSwitchDelayMs { get; set; } = 280;
    public int AtlasRegionSwitchDelayMs { get; set; } = 180;
    public bool BlockWhenGameChatActive { get; set; } = true;
    public bool AutoSwitchGposePage { get; set; } = true;
    public int GposePageIndex { get; set; } = 1;
    public bool DisableInCutscene { get; set; } = true;
    public bool DisableInCombat { get; set; }
    public bool DisableInDuty { get; set; }
    public bool CloseOnRightClick { get; set; } = true;
    public bool RememberLastPage { get; set; } = true;
    public bool EnableUiSounds { get; set; } = true;
    public int ActivePageIndex { get; set; }

    // Visuals (Minimalist Dark Glass)
    public float OuterRadius { get; set; } = 156f;
    public float InnerRadius { get; set; } = 52f;
    public float SliceGapDeg { get; set; } = 2.0f;
    public float BackgroundOpacity { get; set; } = 0.86f;
    public float AnimationSpeed { get; set; } = 16.0f;
    public float IconScale { get; set; } = 1.00f;
    public float LabelScale { get; set; } = 1.00f;
    public Vector4 AccentColor { get; set; } = new(0.95f, 0.74f, 0.30f, 1.00f);
    public bool ShowIcons { get; set; } = true;
    public bool ShowLabels { get; set; } = true;
    public bool ShowStatusDot { get; set; } = true;
    public bool ShowCenterInfo { get; set; } = true;
    public bool ShowFlickGuide { get; set; } = true;

    public List<WheelPage> Pages { get; set; } = [];
    public List<AtlasFriendEntry> AtlasFriends { get; set; } = [];

    public void EnsureDefaults()
    {
        OuterRadius = Math.Clamp(OuterRadius, 76f, 320f);
        InnerRadius = Math.Clamp(InnerRadius, 24f, OuterRadius - 28f);
        SliceGapDeg = Math.Clamp(SliceGapDeg, 0f, 8f);
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0.35f, 0.98f);
        AnimationSpeed = Math.Clamp(AnimationSpeed, 0f, 40f);
        IconScale = Math.Clamp(IconScale, 0.65f, 1.75f);
        LabelScale = Math.Clamp(LabelScale, 0.65f, 1.60f);
        HoverAutoSwitchDelayMs = Math.Clamp(HoverAutoSwitchDelayMs, 120, 800);
        AtlasRegionSwitchDelayMs = Math.Clamp(AtlasRegionSwitchDelayMs, 0, 450);

        if (Pages.Count == 0)
        {
            Pages.Add(new WheelPage
            {
                Name = "General",
                Slots =
                [
                    new WheelSlot
                    {
                        Label = "GPose",
                        ActionType = WheelActionType.GameCommand,
                        Target = "/gpose",
                        IconCode = 0xF030, // Camera
                    },
                    new WheelSlot
                    {
                        Label = "Plugins",
                        ActionType = WheelActionType.SlashCommand,
                        Target = "/xlplugins",
                        IconCode = 0xF12E, // PuzzlePiece
                    },
                    new WheelSlot
                    {
                        Label = "Penumbra",
                        ActionType = WheelActionType.PluginMainUi,
                        Target = "Penumbra",
                        FallbackCommand = "/penumbra",
                        IconCode = 0xF53F, // Palette
                    },
                    new WheelSlot
                    {
                        Label = "Glamourer",
                        ActionType = WheelActionType.PluginMainUi,
                        Target = "Glamourer",
                        FallbackCommand = "/glamourer",
                        IconCode = 0xF553, // Tshirt
                    },
                    new WheelSlot
                    {
                        Label = "GPose Ring",
                        ActionType = WheelActionType.SwitchPage,
                        Target = "GPose Studio",
                        IconCode = 0xF008, // Film
                    },
                    new WheelSlot
                    {
                        Label = "Wheel Config",
                        ActionType = WheelActionType.SlashCommand,
                        Target = "/qwheel",
                        IconCode = 0xF1DE, // SlidersH
                    },
                ],
            });

            Pages.Add(new WheelPage
            {
                Name = "GPose Studio",
                Slots =
                [
                    new WheelSlot
                    {
                        Label = "Lumia Studio",
                        ActionType = WheelActionType.PluginMainUi,
                        Target = "LumiaStudio",
                        FallbackCommand = "/lumia",
                        IconCode = 0xF0EB, // Lightbulb
                    },
                    new WheelSlot
                    {
                        Label = "Scena 3D",
                        ActionType = WheelActionType.PluginMainUi,
                        Target = "Scena",
                        FallbackCommand = "/scena",
                        IconCode = 0xF1B2, // Cube
                    },
                    new WheelSlot
                    {
                        Label = "Brio",
                        ActionType = WheelActionType.PluginMainUi,
                        Target = "Brio",
                        FallbackCommand = "/brio",
                        IconCode = 0xF008, // Film
                    },
                    new WheelSlot
                    {
                        Label = "Ktisis",
                        ActionType = WheelActionType.PluginMainUi,
                        Target = "Ktisis",
                        FallbackCommand = "/ktisis",
                        IconCode = 0xF183, // Pose
                    },
                    new WheelSlot
                    {
                        Label = "Glamourer",
                        ActionType = WheelActionType.PluginMainUi,
                        Target = "Glamourer",
                        FallbackCommand = "/glamourer",
                        IconCode = 0xF553, // Tshirt
                    },
                    new WheelSlot
                    {
                        Label = "General Ring",
                        ActionType = WheelActionType.SwitchPage,
                        Target = "General",
                        IconCode = 0xF015, // Home
                    },
                ],
            });
        }

        foreach (var page in Pages)
        {
            page.Slots ??= [];
            foreach (var slot in page.Slots)
            {
                slot.ComboSteps ??= [];
                if ((int)slot.ActionType < 0 || (int)slot.ActionType > (int)WheelActionType.FriendEstate)
                    slot.ActionType = WheelActionType.SlashCommand;
            }
        }

        AtlasFriends ??= [];
        AtlasFriends.RemoveAll(f => f == null || f.ContentId == 0);
        foreach (var f in AtlasFriends)
            f.CachedEstates ??= [];

        if (ActivePageIndex < 0 || ActivePageIndex >= Pages.Count)
            ActivePageIndex = 0;
        if (GposePageIndex < 0 || GposePageIndex >= Pages.Count)
            GposePageIndex = Pages.Count > 1 ? 1 : 0;
    }

    public void ApplyStylePreset(bool miniCompact)
    {
        if (miniCompact)
        {
            OuterRadius = 112f;
            InnerRadius = 38f;
            SliceGapDeg = 2.4f;
            IconScale = 1.18f;
            LabelScale = 0.90f;
            ShowIcons = true;
            ShowLabels = false;
            ShowCenterInfo = true;
            ShowStatusDot = true;
            ShowFlickGuide = true;
        }
        else
        {
            OuterRadius = 156f;
            InnerRadius = 52f;
            SliceGapDeg = 2.0f;
            IconScale = 1.00f;
            LabelScale = 1.00f;
            ShowIcons = true;
            ShowLabels = true;
            ShowCenterInfo = true;
            ShowStatusDot = true;
            ShowFlickGuide = true;
        }
    }

    public static string ExportToCode(WheelConfig config)
    {
        string json = JsonConvert.SerializeObject(config, Formatting.None);
        byte[] raw = Encoding.UTF8.GetBytes(json);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ExportPrefix + Convert.ToBase64String(ms.ToArray());
    }

    public static bool TryImportFromCode(string code, out WheelConfig? imported, out string error)
    {
        imported = null;
        error = string.Empty;

        string trimmed = (code ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            error = "Kode impor kosong.";
            return false;
        }

        try
        {
            string json;
            if (trimmed.StartsWith(ExportPrefix, StringComparison.Ordinal))
            {
                byte[] compressed = Convert.FromBase64String(trimmed[ExportPrefix.Length..]);
                using var input = new MemoryStream(compressed);
                using var gz = new GZipStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                gz.CopyTo(output);
                json = Encoding.UTF8.GetString(output.ToArray());
            }
            else if (trimmed.StartsWith('{'))
            {
                // Also accept raw JSON directly for convenience
                json = trimmed;
            }
            else
            {
                error = "Format kode tidak dikenali (harus diawali 'QW1:' atau JSON valid).";
                return false;
            }

            var cfg = JsonConvert.DeserializeObject<WheelConfig>(json);
            if (cfg == null || cfg.Pages == null || cfg.Pages.Count == 0)
            {
                error = "Konfigurasi tidak memiliki ring yang valid.";
                return false;
            }

            cfg.EnsureDefaults();
            imported = cfg;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Gagal membaca konfigurasi: {ex.Message}";
            return false;
        }
    }

    public void CopyFrom(WheelConfig source)
    {
        Enabled = source.Enabled;
        ActivationMode = source.ActivationMode;
        SpawnOrigin = source.SpawnOrigin;
        TriggerKeyCode = source.TriggerKeyCode;
        RequireCtrl = source.RequireCtrl;
        RequireAlt = source.RequireAlt;
        RequireShift = source.RequireShift;
        AllowScrollPageSwitch = source.AllowScrollPageSwitch;
        HoverAutoSwitchEnabled = source.HoverAutoSwitchEnabled;
        HoverAutoSwitchDelayMs = source.HoverAutoSwitchDelayMs;
        AtlasRegionSwitchDelayMs = source.AtlasRegionSwitchDelayMs;
        BlockWhenGameChatActive = source.BlockWhenGameChatActive;
        AutoSwitchGposePage = source.AutoSwitchGposePage;
        GposePageIndex = source.GposePageIndex;
        DisableInCutscene = source.DisableInCutscene;
        DisableInCombat = source.DisableInCombat;
        DisableInDuty = source.DisableInDuty;
        CloseOnRightClick = source.CloseOnRightClick;
        RememberLastPage = source.RememberLastPage;
        EnableUiSounds = source.EnableUiSounds;
        ActivePageIndex = source.ActivePageIndex;
        OuterRadius = source.OuterRadius;
        InnerRadius = source.InnerRadius;
        SliceGapDeg = source.SliceGapDeg;
        BackgroundOpacity = source.BackgroundOpacity;
        AnimationSpeed = source.AnimationSpeed;
        IconScale = source.IconScale;
        LabelScale = source.LabelScale;
        AccentColor = source.AccentColor;
        ShowIcons = source.ShowIcons;
        ShowLabels = source.ShowLabels;
        ShowStatusDot = source.ShowStatusDot;
        ShowCenterInfo = source.ShowCenterInfo;
        ShowFlickGuide = source.ShowFlickGuide;

        Pages.Clear();
        foreach (var p in source.Pages)
        {
            Pages.Add(new WheelPage
            {
                Name = p.Name,
                IsTeleportAtlas = p.IsTeleportAtlas,
                IsFriendAtlas = p.IsFriendAtlas,
                AtlasNewestFirst = p.AtlasNewestFirst,
                HotkeyKeyCode = p.HotkeyKeyCode,
                HotkeyCtrl = p.HotkeyCtrl,
                HotkeyAlt = p.HotkeyAlt,
                HotkeyShift = p.HotkeyShift,
                DisableInGpose = p.DisableInGpose,
                Slots = p.Slots.Select(s => s.Clone()).ToList(),
            });
        }

        AtlasFriends.Clear();
        if (source.AtlasFriends != null)
        {
            foreach (var f in source.AtlasFriends)
                AtlasFriends.Add(f.Clone());
        }

        EnsureDefaults();
    }
}
