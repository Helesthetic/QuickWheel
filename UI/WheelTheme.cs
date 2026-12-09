using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace QuickWheel.UI;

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
