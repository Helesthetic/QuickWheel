using System.Numerics;
using Dalamud.Bindings.ImGui;
using QuickWheel.Core;

namespace QuickWheel.UI;

public readonly record struct WheelPalette(
    Vector4 SliceFill,
    Vector4 HubFill,
    Vector4 Border,
    Vector4 Text,
    Vector4 HoverText,
    Vector4 SubText,
    Vector4 RecommendedAccent,
    Vector4 GilColor,
    float FillAlphaMul,
    float HubAlphaMul,
    float HoverWash,
    float BorderThickness,
    bool IsLight);

/// <summary>
/// Scoped Minimalist Dark Glass ImGui theme for QuickWheel settings & popups.
/// Strictly scoped via IDisposable so other Dalamud plugins are never affected.
/// </summary>
public static class WheelTheme
{
    public static readonly (string Name, Vector4 Color)[] AccentPresets =
    [
        ("Studio Gold",  new Vector4(0.95f, 0.74f, 0.30f, 1.00f)),
        ("Frost Blue",   new Vector4(0.42f, 0.76f, 1.00f, 1.00f)),
        ("Studio Mint",  new Vector4(0.28f, 0.90f, 0.62f, 1.00f)),
        ("Soft Rose",    new Vector4(0.96f, 0.48f, 0.64f, 1.00f)),
        ("Violet Mist",  new Vector4(0.70f, 0.56f, 0.98f, 1.00f)),
        ("Pure Frost",   new Vector4(0.90f, 0.94f, 1.00f, 1.00f)),
    ];

    public static readonly Vector4 OnlineDot  = new(0.26f, 0.92f, 0.58f, 1.00f);
    public static readonly Vector4 SwitchDot  = new(0.46f, 0.78f, 1.00f, 1.00f);
    public static readonly Vector4 OfflineDot = new(0.54f, 0.58f, 0.68f, 0.52f);
    public static readonly Vector4 GilYellow  = new(1.00f, 0.84f, 0.30f, 1.00f);
    public static readonly Vector4 MutedText  = new(0.62f, 0.67f, 0.77f, 0.92f);
    public static readonly Vector4 Danger     = new(0.98f, 0.42f, 0.40f, 1.00f);
    public static readonly Vector4 Warning    = new(1.00f, 0.78f, 0.28f, 1.00f);

    /// <summary>
    /// Returns the official FFXIV expansion logo accent color for a given ExVersion RowId.
    /// Automatically adapts contrast for light themes (e.g. Frost Light).
    /// </summary>
    public static Vector4 GetExpansionAccent(uint exVersionId, bool isLight, Vector4 fallback) => exVersionId switch
    {
        0 => isLight ? new Vector4(0.008f, 0.518f, 0.780f, 1f) : new Vector4(0.180f, 0.769f, 0.902f, 1f), // ARR (2.0): Aetheryte Cyan (#2EC4E6)
        1 => isLight ? new Vector4(0.145f, 0.388f, 0.922f, 1f) : new Vector4(0.420f, 0.620f, 1.000f, 1f), // Heavensward (3.0): Glacial Blue (#6B9EFF)
        2 => isLight ? new Vector4(0.863f, 0.149f, 0.149f, 1f) : new Vector4(0.937f, 0.267f, 0.267f, 1f), // Stormblood (4.0): Crimson Red (#EF4444)
        3 => isLight ? new Vector4(0.494f, 0.133f, 0.808f, 1f) : new Vector4(0.659f, 0.333f, 0.969f, 1f), // Shadowbringers (5.0): Royal Violet (#A855F7)
        4 => isLight ? new Vector4(0.310f, 0.392f, 0.596f, 1f) : new Vector4(0.796f, 0.835f, 0.961f, 1f), // Endwalker (6.0): Lunar Silver (#CBD5F5)
        5 => isLight ? new Vector4(0.851f, 0.467f, 0.024f, 1f) : new Vector4(0.961f, 0.620f, 0.043f, 1f), // Dawntrail (7.0): Sunburst Amber (#F59E0B)
        _ => fallback,
    };

    public static string GetThemeName(WheelThemePreset preset) => preset switch
    {
        WheelThemePreset.ObsidianGlass  => "Obsidian Glass (Default)",
        WheelThemePreset.FfxivHydaelyn  => "FFXIV Hydaelyn (Blue & Gold)",
        WheelThemePreset.SolutionNine   => "Solution Nine (Cyberpunk)",
        WheelThemePreset.FrostLight     => "Frost Light (Minimal White)",
        WheelThemePreset.SakuraPlum     => "Sakura Plum (Cozy Pink)",
        WheelThemePreset.StealthOutline => "Stealth Outline (Transparent)",
        WheelThemePreset.Custom         => "Custom Theme",
        _ => "Obsidian Glass (Default)",
    };

    public static WheelPalette ResolvePalette(WheelConfig config) => config.ThemePreset switch
    {
        WheelThemePreset.FfxivHydaelyn => new WheelPalette(
            SliceFill:         new(0.086f, 0.118f, 0.200f, 1.00f), // #161E33
            HubFill:           new(0.063f, 0.090f, 0.161f, 1.00f), // #101729
            Border:            new(0.831f, 0.686f, 0.373f, 0.38f), // #D4AF5F
            Text:              new(0.961f, 0.922f, 0.839f, 0.94f), // #F5EBD6
            HoverText:         new(1.000f, 0.976f, 0.922f, 1.00f), // #FFF9EB
            SubText:           new(0.722f, 0.659f, 0.510f, 0.90f), // #B8A882
            RecommendedAccent: new(0.902f, 0.722f, 0.298f, 1.00f), // #E6B84C
            GilColor:          GilYellow,
            FillAlphaMul:      1.00f,
            HubAlphaMul:       1.00f,
            HoverWash:         0.24f,
            BorderThickness:   1.25f,
            IsLight:           false),

        WheelThemePreset.SolutionNine => new WheelPalette(
            SliceFill:         new(0.039f, 0.043f, 0.078f, 1.00f), // #0A0B14
            HubFill:           new(0.027f, 0.031f, 0.063f, 1.00f), // #070810
            Border:            new(0.239f, 0.949f, 1.000f, 0.34f), // #3DF2FF
            Text:              new(0.910f, 0.969f, 1.000f, 0.94f), // #E8F7FF
            HoverText:         new(1.000f, 1.000f, 1.000f, 1.00f), // #FFFFFF
            SubText:           new(0.490f, 0.655f, 0.769f, 0.92f), // #7DA7C4
            RecommendedAccent: new(0.851f, 0.275f, 0.937f, 1.00f), // #D946EF
            GilColor:          GilYellow,
            FillAlphaMul:      1.04f,
            HubAlphaMul:       1.04f,
            HoverWash:         0.30f,
            BorderThickness:   1.35f,
            IsLight:           false),

        WheelThemePreset.FrostLight => new WheelPalette(
            SliceFill:         new(0.929f, 0.949f, 0.980f, 1.00f), // #EDF2FA
            HubFill:           new(0.969f, 0.980f, 1.000f, 1.00f), // #F7FAFF
            Border:            new(0.278f, 0.333f, 0.412f, 0.28f), // #475569
            Text:              new(0.094f, 0.125f, 0.188f, 0.94f), // #182030
            HoverText:         new(0.035f, 0.051f, 0.086f, 1.00f), // #090D16
            SubText:           new(0.322f, 0.376f, 0.471f, 0.92f), // #526078
            RecommendedAccent: new(0.145f, 0.388f, 0.922f, 1.00f), // #2563EB
            GilColor:          new(0.720f, 0.490f, 0.040f, 1.00f), // Warm amber readable on light glass
            FillAlphaMul:      1.00f,
            HubAlphaMul:       1.02f,
            HoverWash:         0.20f,
            BorderThickness:   1.15f,
            IsLight:           true),

        WheelThemePreset.SakuraPlum => new WheelPalette(
            SliceFill:         new(0.110f, 0.071f, 0.129f, 1.00f), // #1C1221
            HubFill:           new(0.078f, 0.051f, 0.094f, 1.00f), // #140D18
            Border:            new(0.961f, 0.604f, 0.722f, 0.28f), // #F59AB8
            Text:              new(0.988f, 0.922f, 0.949f, 0.94f), // #FCEBF2
            HoverText:         new(1.000f, 1.000f, 1.000f, 1.00f), // #FFFFFF
            SubText:           new(0.729f, 0.561f, 0.639f, 0.90f), // #BA8FA3
            RecommendedAccent: new(0.980f, 0.557f, 0.722f, 1.00f), // #FA8EB8
            GilColor:          GilYellow,
            FillAlphaMul:      1.00f,
            HubAlphaMul:       1.00f,
            HoverWash:         0.25f,
            BorderThickness:   1.15f,
            IsLight:           false),

        WheelThemePreset.StealthOutline => new WheelPalette(
            SliceFill:         new(0.039f, 0.051f, 0.078f, 1.00f), // #0A0D14
            HubFill:           new(0.035f, 0.047f, 0.071f, 1.00f), // #090C12
            Border:            new(0.796f, 0.835f, 0.882f, 0.34f), // #CBD5E1
            Text:              new(0.945f, 0.961f, 0.976f, 0.92f), // #F1F5F9
            HoverText:         new(1.000f, 1.000f, 1.000f, 1.00f), // #FFFFFF
            SubText:           new(0.580f, 0.639f, 0.722f, 0.88f), // #94A3B8
            RecommendedAccent: new(0.220f, 0.741f, 0.973f, 1.00f), // #38BDF8
            GilColor:          GilYellow,
            FillAlphaMul:      0.26f,
            HubAlphaMul:       0.52f,
            HoverWash:         0.26f,
            BorderThickness:   1.25f,
            IsLight:           false),

        WheelThemePreset.Custom => BuildCustomPalette(config),

        _ => new WheelPalette( // ObsidianGlass
            SliceFill:         new(0.067f, 0.078f, 0.106f, 1.00f), // #11141B
            HubFill:           new(0.055f, 0.063f, 0.086f, 1.00f), // #0E1016
            Border:            new(0.749f, 0.839f, 1.000f, 0.14f), // #BFD6FF
            Text:              new(0.898f, 0.918f, 0.961f, 0.92f), // #E5EAF5
            HoverText:         new(1.000f, 1.000f, 1.000f, 1.00f), // #FFFFFF
            SubText:           new(0.580f, 0.639f, 0.749f, 0.86f), // #94A3BF
            RecommendedAccent: new(0.949f, 0.737f, 0.302f, 1.00f), // #F2BC4D
            GilColor:          GilYellow,
            FillAlphaMul:      1.00f,
            HubAlphaMul:       1.00f,
            HoverWash:         0.24f,
            BorderThickness:   1.00f,
            IsLight:           false),
    };

    private static WheelPalette BuildCustomPalette(WheelConfig config)
    {
        float luma = 0.299f * config.CustomSliceFill.X + 0.587f * config.CustomSliceFill.Y + 0.114f * config.CustomSliceFill.Z;
        bool isLight = luma > 0.58f;
        Vector4 hoverTxt = isLight ? new(0.04f, 0.05f, 0.08f, 1f) : new(1f, 1f, 1f, 1f);
        Vector4 subTxt = new(config.CustomTextColor.X, config.CustomTextColor.Y, config.CustomTextColor.Z, 0.72f);
        Vector4 gilCol = isLight ? new(0.72f, 0.49f, 0.04f, 1f) : GilYellow;
        return new WheelPalette(
            SliceFill:         new(config.CustomSliceFill.X, config.CustomSliceFill.Y, config.CustomSliceFill.Z, 1f),
            HubFill:           new(config.CustomHubFill.X, config.CustomHubFill.Y, config.CustomHubFill.Z, 1f),
            Border:            config.CustomBorderColor,
            Text:              new(config.CustomTextColor.X, config.CustomTextColor.Y, config.CustomTextColor.Z, 0.94f),
            HoverText:         hoverTxt,
            SubText:           subTxt,
            RecommendedAccent: config.AccentColor,
            GilColor:          gilCol,
            FillAlphaMul:      1.00f,
            HubAlphaMul:       1.00f,
            HoverWash:         0.24f,
            BorderThickness:   1.15f,
            IsLight:           isLight);
    }

    public readonly struct Scope : IDisposable
    {
        private readonly int _colors;
        private readonly int _vars;

        internal Scope(int colors, int vars)
        {
            _colors = colors;
            _vars = vars;
        }

        public void Dispose()
        {
            if (_vars > 0) ImGui.PopStyleVar(_vars);
            if (_colors > 0) ImGui.PopStyleColor(_colors);
        }
    }

    public static Scope Push(Vector4 accent, float windowAlpha = 0.93f)
    {
        float a = Math.Clamp(windowAlpha, 0.45f, 0.98f);
        int c = 0;
        int v = 0;

        void Col(ImGuiCol idx, Vector4 col) { ImGui.PushStyleColor(idx, col); c++; }
        void VarF(ImGuiStyleVar idx, float val) { ImGui.PushStyleVar(idx, val); v++; }
        void VarV(ImGuiStyleVar idx, Vector2 val) { ImGui.PushStyleVar(idx, val); v++; }

        Col(ImGuiCol.Text,               new(0.94f, 0.96f, 0.99f, 1.00f));
        Col(ImGuiCol.TextDisabled,       new(0.56f, 0.61f, 0.72f, 0.90f));
        Col(ImGuiCol.WindowBg,           new(0.068f, 0.078f, 0.104f, a));
        Col(ImGuiCol.ChildBg,            new(0.095f, 0.108f, 0.144f, 0.72f));
        Col(ImGuiCol.PopupBg,            new(0.082f, 0.094f, 0.128f, 0.97f));
        Col(ImGuiCol.Border,             new(0.74f, 0.84f, 1.00f, 0.14f));
        Col(ImGuiCol.BorderShadow,       new(0f, 0f, 0f, 0f));

        Col(ImGuiCol.TitleBg,            new(0.058f, 0.066f, 0.090f, 0.96f));
        Col(ImGuiCol.TitleBgActive,      new(0.075f, 0.086f, 0.116f, 0.98f));
        Col(ImGuiCol.TitleBgCollapsed,   new(0.058f, 0.066f, 0.090f, 0.75f));

        Col(ImGuiCol.FrameBg,            new(0.125f, 0.140f, 0.184f, 0.78f));
        Col(ImGuiCol.FrameBgHovered,     new(0.165f, 0.185f, 0.240f, 0.88f));
        Col(ImGuiCol.FrameBgActive,      new(0.200f, 0.222f, 0.285f, 0.95f));

        Col(ImGuiCol.CheckMark,          accent);
        Col(ImGuiCol.SliderGrab,         new(accent.X, accent.Y, accent.Z, 0.84f));
        Col(ImGuiCol.SliderGrabActive,   accent);

        Col(ImGuiCol.Button,             new(0.145f, 0.162f, 0.212f, 0.82f));
        Col(ImGuiCol.ButtonHovered,      new(accent.X * 0.35f + 0.12f, accent.Y * 0.35f + 0.13f, accent.Z * 0.35f + 0.17f, 0.90f));
        Col(ImGuiCol.ButtonActive,       new(accent.X * 0.50f + 0.10f, accent.Y * 0.50f + 0.11f, accent.Z * 0.50f + 0.14f, 0.96f));

        Col(ImGuiCol.Header,             new(accent.X, accent.Y, accent.Z, 0.20f));
        Col(ImGuiCol.HeaderHovered,      new(accent.X, accent.Y, accent.Z, 0.32f));
        Col(ImGuiCol.HeaderActive,       new(accent.X, accent.Y, accent.Z, 0.44f));

        Col(ImGuiCol.Tab,                new(0.105f, 0.118f, 0.156f, 0.80f));
        Col(ImGuiCol.TabHovered,         new(accent.X, accent.Y, accent.Z, 0.34f));
        Col(ImGuiCol.TabActive,          new(accent.X, accent.Y, accent.Z, 0.26f));

        Col(ImGuiCol.Separator,          new(0.74f, 0.84f, 1.00f, 0.12f));
        Col(ImGuiCol.ScrollbarBg,        new(0.05f, 0.06f, 0.08f, 0.35f));
        Col(ImGuiCol.ScrollbarGrab,      new(0.32f, 0.36f, 0.46f, 0.65f));
        Col(ImGuiCol.ScrollbarGrabHovered, new(0.45f, 0.50f, 0.62f, 0.80f));

        VarF(ImGuiStyleVar.WindowRounding, 10f);
        VarF(ImGuiStyleVar.ChildRounding,  7f);
        VarF(ImGuiStyleVar.FrameRounding,  5.5f);
        VarF(ImGuiStyleVar.PopupRounding,  7f);
        VarF(ImGuiStyleVar.TabRounding,    6f);
        VarF(ImGuiStyleVar.GrabRounding,   5f);
        VarF(ImGuiStyleVar.WindowBorderSize, 1f);
        VarF(ImGuiStyleVar.ChildBorderSize,  1f);
        VarV(ImGuiStyleVar.WindowPadding,  new(14f, 12f));
        VarV(ImGuiStyleVar.FramePadding,   new(8f, 4.5f));
        VarV(ImGuiStyleVar.ItemSpacing,    new(8f, 6f));

        return new Scope(c, v);
    }

    public static uint ToU32(float r, float g, float b, float a)
        => ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, Math.Clamp(a, 0f, 1f)));

    public static uint ToU32(Vector4 c, float alphaScale = 1f)
        => ImGui.ColorConvertFloat4ToU32(new Vector4(c.X, c.Y, c.Z, Math.Clamp(c.W * alphaScale, 0f, 1f)));

    public static string CodepointToUtf8(int codepoint)
    {
        if (codepoint <= 0)
            return string.Empty;
        return char.ConvertFromUtf32(codepoint);
    }

    public static string BuildMonogram(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return "?";

        string trimmed = label.Trim();
        int space = trimmed.IndexOf(' ');
        if (space > 0 && space + 1 < trimmed.Length)
            return $"{char.ToUpperInvariant(trimmed[0])}{char.ToUpperInvariant(trimmed[space + 1])}";

        return trimmed.Length >= 2
            ? $"{char.ToUpperInvariant(trimmed[0])}{char.ToUpperInvariant(trimmed[1])}"
            : char.ToUpperInvariant(trimmed[0]).ToString();
    }
}
