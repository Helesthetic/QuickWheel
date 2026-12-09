using System.Runtime.InteropServices;

namespace QuickWheel.Core;

public enum HotkeyEvent
{
    None = 0,
    OpenWheel = 1,
    ReleaseConfirm = 2,
    ToggleWheel = 3,
    CancelWheel = 4,
}

public readonly record struct HotkeyResult(HotkeyEvent Event, int TargetPageIndex = -1);

public sealed class HotkeyController
{
    // Virtual-Key constants
    public const int VkLButton  = 0x01;
    public const int VkRButton  = 0x02;
    public const int VkMButton  = 0x04;
    public const int VkXButton1 = 0x05;
    public const int VkXButton2 = 0x06;
    public const int VkEscape   = 0x1B;
    public const int VkShift    = 0x10;
    public const int VkControl  = 0x11;
    public const int VkMenu     = 0x12; // Alt

    private int _heldTriggerVk;
    private bool _holdSessionActive;
    private bool _isRecording;
    private int _recordingPageIndex = -1; // -1 = Global hotkey, >= 0 = Page index
    private DateTime _recordStartUtc;

    public bool IsRecording => _isRecording;
    public int RecordingPageIndex => _recordingPageIndex;

    public void StartRecordingGlobal()
    {
        _isRecording = true;
        _recordingPageIndex = -1;
        _recordStartUtc = DateTime.UtcNow;
    }

    public void StartRecordingForPage(int pageIndex)
    {
        _isRecording = true;
        _recordingPageIndex = pageIndex;
        _recordStartUtc = DateTime.UtcNow;
    }

    public void CancelRecording()
    {
        _isRecording = false;
        _recordingPageIndex = -1;
    }

    /// <summary>
    /// Polls for a new key/mouse hotkey binding while in recording mode.
    /// Returns true if config was updated.
    /// </summary>
    public bool PollRecording(WheelConfig config, nint gameHwnd)
    {
        if (!_isRecording)
            return false;

        // Brief grace window so clicking the "Record" button doesn't immediately capture clicks
        if ((DateTime.UtcNow - _recordStartUtc).TotalMilliseconds < 220)
            return false;

        if (!IsGameFocused(gameHwnd))
            return false;

        if (IsVkDown(VkEscape))
        {
            CancelRecording();
            return false;
        }

        bool ctrl = IsVkDown(VkControl);
        bool alt = IsVkDown(VkMenu);
        bool shift = IsVkDown(VkShift);

        foreach (int vk in RecordableMouseKeys)
        {
            if (IsVkDown(vk))
            {
                ApplyBinding(config, vk, ctrl, alt, shift);
                return true;
            }
        }

        foreach (int vk in RecordableKeyboardKeys)
        {
            if (IsVkDown(vk))
            {
                ApplyBinding(config, vk, ctrl, alt, shift);
                return true;
            }
        }

        return false;
    }

    private void ApplyBinding(WheelConfig config, int vk, bool ctrl, bool alt, bool shift)
    {
        if (_recordingPageIndex >= 0 && _recordingPageIndex < config.Pages.Count)
        {
            var page = config.Pages[_recordingPageIndex];
            page.HotkeyKeyCode = vk;
            page.HotkeyCtrl = ctrl;
            page.HotkeyAlt = alt;
            page.HotkeyShift = shift;
        }
        else
        {
            config.TriggerKeyCode = vk;
            config.RequireCtrl = ctrl;
            config.RequireAlt = alt;
            config.RequireShift = shift;
        }

        CancelRecording();
        _heldTriggerVk = vk; // Prevent immediate re-open on the same press
        _holdSessionActive = false;
    }

    public HotkeyResult PollTrigger(
        WheelConfig config,
        nint gameHwnd,
        bool isWheelOpen,
        bool allowOpen,
        bool isTextInputActive,
        bool isGpose)
    {
        if (_isRecording || !config.Enabled)
        {
            _heldTriggerVk = 0;
            _holdSessionActive = false;
            return new HotkeyResult(HotkeyEvent.None);
        }

        bool focused = IsGameFocused(gameHwnd);
        if (!focused)
        {
            bool wasHolding = _holdSessionActive;
            _heldTriggerVk = 0;
            _holdSessionActive = false;
            return wasHolding && isWheelOpen
                ? new HotkeyResult(HotkeyEvent.CancelWheel)
                : new HotkeyResult(HotkeyEvent.None);
        }

        // If a Hold-to-Open session is currently active, watch its initiating VK for release
        if (config.ActivationMode == WheelActivationMode.HoldToOpen && _holdSessionActive)
        {
            if (_heldTriggerVk <= 0 || !IsVkDown(_heldTriggerVk))
            {
                _holdSessionActive = false;
                _heldTriggerVk = 0;
                return isWheelOpen
                    ? new HotkeyResult(HotkeyEvent.ReleaseConfirm)
                    : new HotkeyResult(HotkeyEvent.None);
            }

            return new HotkeyResult(HotkeyEvent.None);
        }

        // Release latch once previously pressed key goes up
        if (_heldTriggerVk > 0)
        {
            if (IsVkDown(_heldTriggerVk))
                return new HotkeyResult(HotkeyEvent.None);
            _heldTriggerVk = 0;
        }

        // Check per-ring dedicated hotkeys first (higher specificity), then global hotkey
        bool ctrl = IsVkDown(VkControl);
        bool alt = IsVkDown(VkMenu);
        bool shift = IsVkDown(VkShift);

        int matchedVk = 0;
        int matchedPageIdx = -1;

        for (int i = 0; i < config.Pages.Count; i++)
        {
            var page = config.Pages[i];
            if (isGpose && page.DisableInGpose)
                continue;

            if (page.HotkeyKeyCode > 0 &&
                ctrl == page.HotkeyCtrl &&
                alt == page.HotkeyAlt &&
                shift == page.HotkeyShift &&
                IsVkDown(page.HotkeyKeyCode))
            {
                matchedVk = page.HotkeyKeyCode;
                matchedPageIdx = i;
                break;
            }
        }

        if (matchedVk == 0 &&
            config.TriggerKeyCode > 0 &&
            ctrl == config.RequireCtrl &&
            alt == config.RequireAlt &&
            shift == config.RequireShift &&
            IsVkDown(config.TriggerKeyCode))
        {
            if (isGpose && config.Pages.Count > 0 && config.Pages.All(p => p.DisableInGpose))
                return new HotkeyResult(HotkeyEvent.None);

            matchedVk = config.TriggerKeyCode;
            matchedPageIdx = -1;
        }

        if (matchedVk == 0)
            return new HotkeyResult(HotkeyEvent.None);

        if (config.ActivationMode == WheelActivationMode.HoldToOpen)
        {
            if (allowOpen && !isTextInputActive)
            {
                _heldTriggerVk = matchedVk;
                _holdSessionActive = true;
                return new HotkeyResult(HotkeyEvent.OpenWheel, matchedPageIdx);
            }

            return new HotkeyResult(HotkeyEvent.None);
        }
        else // Toggle mode
        {
            _holdSessionActive = false;
            _heldTriggerVk = matchedVk;
            if (isWheelOpen || (allowOpen && !isTextInputActive))
                return new HotkeyResult(HotkeyEvent.ToggleWheel, matchedPageIdx);

            return new HotkeyResult(HotkeyEvent.None);
        }
    }

    public void ResetHoldState()
    {
        _holdSessionActive = false;
        _heldTriggerVk = 0;
    }

    public static bool IsVkDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool IsGameFocused(nint gameHwnd)
    {
        if (gameHwnd == 0)
            return true;
        return GetForegroundWindow() == gameHwnd;
    }

    public static string FormatHotkey(WheelConfig config)
        => FormatCombo(config.TriggerKeyCode, config.RequireCtrl, config.RequireAlt, config.RequireShift);

    public static string FormatPageHotkey(WheelPage page)
        => FormatCombo(page.HotkeyKeyCode, page.HotkeyCtrl, page.HotkeyAlt, page.HotkeyShift);

    public static string FormatCombo(int vk, bool ctrl, bool alt, bool shift)
    {
        if (vk <= 0)
            return "None";

        var parts = new List<string>(4);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(GetVkName(vk));
        return string.Join(" + ", parts);
    }

    public static bool IsBareAlphanumericWarning(int vk, bool ctrl, bool alt, bool shift)
    {
        if (ctrl || alt || shift)
            return false;
        return (vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A) || vk == 0x20;
    }

    public static string GetVkName(int vk) => vk switch
    {
        VkMButton  => "Middle Mouse",
        VkXButton1 => "Mouse 4 (Back)",
        VkXButton2 => "Mouse 5 (Fwd)",
        0x09 => "Tab",
        0x14 => "CapsLock",
        0x20 => "Space",
        0x2D => "Insert",
        0x2E => "Delete",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0xC0 => "~ / `",
        0xBD => "-",
        0xBB => "=",
        0xDB => "[",
        0xDD => "]",
        0xDC => "\\",
        0xBA => ";",
        0xDE => "'",
        0xBC => ",",
        0xBE => ".",
        0xBF => "/",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
        >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
        _ => $"VK 0x{vk:X2}",
    };

    private static readonly int[] RecordableMouseKeys =
    [
        VkMButton, VkXButton1, VkXButton2,
    ];

    private static readonly int[] RecordableKeyboardKeys = BuildRecordableKeys();

    private static int[] BuildRecordableKeys()
    {
        var keys = new List<int>
        {
            0x09, 0x14, 0x20, 0x21, 0x22, 0x23, 0x24, 0x2D, 0x2E,
            0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE,
        };
        for (int vk = 0x30; vk <= 0x39; vk++) keys.Add(vk);
        for (int vk = 0x41; vk <= 0x5A; vk++) keys.Add(vk);
        for (int vk = 0x60; vk <= 0x69; vk++) keys.Add(vk);
        for (int vk = 0x70; vk <= 0x7B; vk++) keys.Add(vk);
        return keys.ToArray();
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
}
