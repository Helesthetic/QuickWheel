using System.Numerics;
using System.Runtime.InteropServices;

namespace QuickWheel.Core;

public enum GamepadTriggerPreset
{
    LbRb = 0,
    LbL3 = 1,
    RbR3 = 2,
    L3R3 = 3,
    BackL3 = 4,
    BackStart = 5,
    L3Only = 6,
    R3Only = 7,
}

[Flags]
public enum GamepadButtons : uint
{
    None          = 0,
    DPadUp        = 1 << 0,
    DPadDown      = 1 << 1,
    DPadLeft      = 1 << 2,
    DPadRight     = 1 << 3,
    Start         = 1 << 4,
    Back          = 1 << 5,
    LeftThumb     = 1 << 6,
    RightThumb    = 1 << 7,
    LeftShoulder  = 1 << 8,
    RightShoulder = 1 << 9,
    A             = 1 << 10,
    B             = 1 << 11,
    X             = 1 << 12,
    Y             = 1 << 13,
}

public readonly record struct GamepadSnapshot(
    bool Connected,
    string BackendName,
    GamepadButtons Buttons,
    uint RawButtonsMask,
    Vector2 LeftStick,
    Vector2 RightStick);

public readonly record struct GamepadFrameInput(
    bool Active,
    Vector2 AimVector,
    bool ConfirmPressed,
    bool CancelPressed,
    bool PagePrevPressed,
    bool PageNextPressed);

/// <summary>
/// Lightweight dual-backend Windows controller reader:
/// 1. Native XInput (xinput1_4.dll / xinput9_1_0.dll) for Xbox, modern OEM (Gamesir/8BitDo/Fantech/Flydigi), ROG Ally, Steam Input.
/// 2. Automatic fallback to Windows Multimedia Joystick API (winmm.dll joyGetPosEx) for legacy DirectInput / generic OEM controllers.
/// Zero external NuGet dependencies and throttled when disconnected for zero FPS overhead.
/// </summary>
public sealed class GamepadController
{
    private const uint ErrorSuccess = 0;
    private const uint JoyReturnAll = 0x000000FF;

    private bool _xinput14Unavailable;
    private bool _xinput910Unavailable;
    private int _activeXInputSlot = -1;
    private int _activeJoySlot = -1;
    private DateTime _lastScanUtc = DateTime.MinValue;

    private GamepadButtons _prevButtons;
    private bool _prevTriggerHeld;
    private bool _holdSessionActive;

    public GamepadSnapshot LastSnapshot { get; private set; } = new(false, "Disconnected", GamepadButtons.None, 0, Vector2.Zero, Vector2.Zero);

    public static string GetTriggerPresetName(GamepadTriggerPreset preset) => preset switch
    {
        GamepadTriggerPreset.LbRb      => "LB + RB  (L1 + R1)",
        GamepadTriggerPreset.LbL3      => "LB + L3  (L1 + L3)",
        GamepadTriggerPreset.RbR3      => "RB + R3  (R1 + R3)",
        GamepadTriggerPreset.L3R3      => "L3 + R3",
        GamepadTriggerPreset.BackL3    => "Select / Back + L3",
        GamepadTriggerPreset.BackStart => "Select / Back + Start",
        GamepadTriggerPreset.L3Only    => "L3  (Left Stick Click)",
        GamepadTriggerPreset.R3Only    => "R3  (Right Stick Click)",
        _ => "LB + RB  (L1 + R1)",
    };

    public static string GetActiveButtonsText(GamepadButtons buttons)
    {
        if (buttons == GamepadButtons.None)
            return "None";

        var list = new List<string>(6);
        if (buttons.HasFlag(GamepadButtons.A)) list.Add("A / Cross");
        if (buttons.HasFlag(GamepadButtons.B)) list.Add("B / Circle");
        if (buttons.HasFlag(GamepadButtons.X)) list.Add("X / Square");
        if (buttons.HasFlag(GamepadButtons.Y)) list.Add("Y / Triangle");
        if (buttons.HasFlag(GamepadButtons.LeftShoulder)) list.Add("LB / L1");
        if (buttons.HasFlag(GamepadButtons.RightShoulder)) list.Add("RB / R1");
        if (buttons.HasFlag(GamepadButtons.LeftThumb)) list.Add("L3");
        if (buttons.HasFlag(GamepadButtons.RightThumb)) list.Add("R3");
        if (buttons.HasFlag(GamepadButtons.Back)) list.Add("Back / Select");
        if (buttons.HasFlag(GamepadButtons.Start)) list.Add("Start");
        if (buttons.HasFlag(GamepadButtons.DPadUp)) list.Add("D-Up");
        if (buttons.HasFlag(GamepadButtons.DPadDown)) list.Add("D-Down");
        if (buttons.HasFlag(GamepadButtons.DPadLeft)) list.Add("D-Left");
        if (buttons.HasFlag(GamepadButtons.DPadRight)) list.Add("D-Right");
        return list.Count > 0 ? string.Join(" + ", list) : "None";
    }

    /// <summary>
    /// Refreshes controller state (safe to call from Settings tester even when wheel is closed).
    /// </summary>
    public GamepadSnapshot PollState(WheelConfig config, bool forceScan = false)
    {
        if (!config.EnableGamepad && !forceScan)
        {
            LastSnapshot = new(false, "Disabled", GamepadButtons.None, 0, Vector2.Zero, Vector2.Zero);
            return LastSnapshot;
        }

        // 1. Try already-active XInput slot
        if (_activeXInputSlot >= 0 && TryReadXInput((uint)_activeXInputSlot, config.GamepadInvertY, out var snap))
        {
            LastSnapshot = snap;
            return snap;
        }
        _activeXInputSlot = -1;

        // 2. Try already-active OEM/DirectInput slot
        if (_activeJoySlot >= 0 && TryReadWinMm((uint)_activeJoySlot, config.GamepadInvertY, out snap))
        {
            LastSnapshot = snap;
            return snap;
        }
        _activeJoySlot = -1;

        // 3. Throttled discovery scan when disconnected (zero FPS overhead when no controller is plugged in)
        var now = DateTime.UtcNow;
        if (!forceScan && (now - _lastScanUtc).TotalSeconds < 1.5)
        {
            LastSnapshot = new(false, "Disconnected", GamepadButtons.None, 0, Vector2.Zero, Vector2.Zero);
            return LastSnapshot;
        }
        _lastScanUtc = now;

        for (uint i = 0; i < 4; i++)
        {
            if (TryReadXInput(i, config.GamepadInvertY, out snap))
            {
                _activeXInputSlot = (int)i;
                LastSnapshot = snap;
                return snap;
            }
        }

        for (uint i = 0; i < 4; i++)
        {
            if (TryReadWinMm(i, config.GamepadInvertY, out snap))
            {
                _activeJoySlot = (int)i;
                LastSnapshot = snap;
                return snap;
            }
        }

        LastSnapshot = new(false, "Disconnected", GamepadButtons.None, 0, Vector2.Zero, Vector2.Zero);
        return LastSnapshot;
    }

    public HotkeyEvent PollTrigger(
        WheelConfig config,
        nint gameHwnd,
        bool isWheelOpen,
        bool allowOpen,
        bool isTextInputActive,
        bool isGpose,
        out GamepadFrameInput frameInput)
    {
        frameInput = default;

        if (!config.Enabled || !config.EnableGamepad)
        {
            _holdSessionActive = false;
            _prevTriggerHeld = false;
            _prevButtons = GamepadButtons.None;
            return HotkeyEvent.None;
        }

        var snap = PollState(config, forceScan: false);
        if (!snap.Connected)
        {
            bool wasHolding = _holdSessionActive;
            _holdSessionActive = false;
            _prevTriggerHeld = false;
            _prevButtons = GamepadButtons.None;
            return wasHolding && isWheelOpen ? HotkeyEvent.CancelWheel : HotkeyEvent.None;
        }

        if (!IsGameFocused(gameHwnd))
        {
            bool wasHolding = _holdSessionActive;
            _holdSessionActive = false;
            _prevTriggerHeld = false;
            _prevButtons = snap.Buttons;
            return wasHolding && isWheelOpen ? HotkeyEvent.CancelWheel : HotkeyEvent.None;
        }

        GamepadButtons btns = snap.Buttons;
        GamepadButtons newlyPressed = btns & ~_prevButtons;
        _prevButtons = btns;

        Vector2 rawStick = config.GamepadUseLeftStick ? snap.LeftStick : snap.RightStick;
        float deadzone = Math.Clamp(config.GamepadStickDeadzone, 0.12f, 0.70f);
        Vector2 aim = rawStick.Length() >= deadzone ? rawStick : Vector2.Zero;

        frameInput = new GamepadFrameInput(
            Active: true,
            AimVector: aim,
            ConfirmPressed: newlyPressed.HasFlag(GamepadButtons.A),
            CancelPressed: newlyPressed.HasFlag(GamepadButtons.B),
            PagePrevPressed: newlyPressed.HasFlag(GamepadButtons.DPadLeft),
            PageNextPressed: newlyPressed.HasFlag(GamepadButtons.DPadRight));

        bool triggerHeld = IsTriggerPresetHeld(btns, config.GamepadTriggerPreset);
        bool triggerJustPressed = triggerHeld && !_prevTriggerHeld;
        _prevTriggerHeld = triggerHeld;

        if (config.ActivationMode == WheelActivationMode.HoldToOpen)
        {
            if (_holdSessionActive)
            {
                if (!triggerHeld)
                {
                    _holdSessionActive = false;
                    return isWheelOpen ? HotkeyEvent.ReleaseConfirm : HotkeyEvent.None;
                }
                return HotkeyEvent.None;
            }

            if (triggerJustPressed && allowOpen && !isTextInputActive)
            {
                if (isGpose && config.Pages.Count > 0 && config.Pages.All(p => p.DisableInGpose))
                    return HotkeyEvent.None;

                _holdSessionActive = true;
                return HotkeyEvent.OpenWheel;
            }

            return HotkeyEvent.None;
        }
        else // Toggle mode
        {
            _holdSessionActive = false;
            if (triggerJustPressed)
            {
                if (isWheelOpen)
                    return HotkeyEvent.ToggleWheel;

                if (allowOpen && !isTextInputActive)
                {
                    if (isGpose && config.Pages.Count > 0 && config.Pages.All(p => p.DisableInGpose))
                        return HotkeyEvent.None;
                    return HotkeyEvent.ToggleWheel;
                }
            }
            return HotkeyEvent.None;
        }
    }

    public void ResetHoldState()
    {
        _holdSessionActive = false;
    }

    private static bool IsTriggerPresetHeld(GamepadButtons b, GamepadTriggerPreset preset) => preset switch
    {
        GamepadTriggerPreset.LbRb      => b.HasFlag(GamepadButtons.LeftShoulder) && b.HasFlag(GamepadButtons.RightShoulder),
        GamepadTriggerPreset.LbL3      => b.HasFlag(GamepadButtons.LeftShoulder) && b.HasFlag(GamepadButtons.LeftThumb),
        GamepadTriggerPreset.RbR3      => b.HasFlag(GamepadButtons.RightShoulder) && b.HasFlag(GamepadButtons.RightThumb),
        GamepadTriggerPreset.L3R3      => b.HasFlag(GamepadButtons.LeftThumb) && b.HasFlag(GamepadButtons.RightThumb),
        GamepadTriggerPreset.BackL3    => b.HasFlag(GamepadButtons.Back) && b.HasFlag(GamepadButtons.LeftThumb),
        GamepadTriggerPreset.BackStart => b.HasFlag(GamepadButtons.Back) && b.HasFlag(GamepadButtons.Start),
        GamepadTriggerPreset.L3Only    => b.HasFlag(GamepadButtons.LeftThumb),
        GamepadTriggerPreset.R3Only    => b.HasFlag(GamepadButtons.RightThumb),
        _ => b.HasFlag(GamepadButtons.LeftShoulder) && b.HasFlag(GamepadButtons.RightShoulder),
    };

    private bool TryReadXInput(uint index, bool invertY, out GamepadSnapshot snap)
    {
        snap = default;
        uint res = 1;

        if (!_xinput14Unavailable)
        {
            try
            {
                res = XInputGetState14(index, out var st14);
                if (res == ErrorSuccess)
                {
                    snap = ConvertXInput(index, st14, invertY);
                    return true;
                }
                return false;
            }
            catch (DllNotFoundException)
            {
                _xinput14Unavailable = true;
            }
            catch
            {
                return false;
            }
        }

        if (!_xinput910Unavailable)
        {
            try
            {
                res = XInputGetState910(index, out var st910);
                if (res == ErrorSuccess)
                {
                    snap = ConvertXInput(index, st910, invertY);
                    return true;
                }
                return false;
            }
            catch (DllNotFoundException)
            {
                _xinput910Unavailable = true;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static GamepadSnapshot ConvertXInput(uint slot, XInputState st, bool invertY)
    {
        ushort w = st.Gamepad.Buttons;
        GamepadButtons b = GamepadButtons.None;
        if ((w & 0x0001) != 0) b |= GamepadButtons.DPadUp;
        if ((w & 0x0002) != 0) b |= GamepadButtons.DPadDown;
        if ((w & 0x0004) != 0) b |= GamepadButtons.DPadLeft;
        if ((w & 0x0008) != 0) b |= GamepadButtons.DPadRight;
        if ((w & 0x0010) != 0) b |= GamepadButtons.Start;
        if ((w & 0x0020) != 0) b |= GamepadButtons.Back;
        if ((w & 0x0040) != 0) b |= GamepadButtons.LeftThumb;
        if ((w & 0x0080) != 0) b |= GamepadButtons.RightThumb;
        if ((w & 0x0100) != 0) b |= GamepadButtons.LeftShoulder;
        if ((w & 0x0200) != 0) b |= GamepadButtons.RightShoulder;
        if ((w & 0x1000) != 0) b |= GamepadButtons.A;
        if ((w & 0x2000) != 0) b |= GamepadButtons.B;
        if ((w & 0x4000) != 0) b |= GamepadButtons.X;
        if ((w & 0x8000) != 0) b |= GamepadButtons.Y;

        // Screen coordinates: +X right, +Y down (XInput thumbY is +up, so negate unless inverted)
        float ySign = invertY ? 1f : -1f;
        Vector2 ls = new(
            Math.Clamp(st.Gamepad.ThumbLX / 32767f, -1f, 1f),
            Math.Clamp((st.Gamepad.ThumbLY / 32767f) * ySign, -1f, 1f));
        Vector2 rs = new(
            Math.Clamp(st.Gamepad.ThumbRX / 32767f, -1f, 1f),
            Math.Clamp((st.Gamepad.ThumbRY / 32767f) * ySign, -1f, 1f));

        return new GamepadSnapshot(true, $"XInput #{slot + 1}", b, w, ls, rs);
    }

    private static bool TryReadWinMm(uint joyId, bool invertY, out GamepadSnapshot snap)
    {
        snap = default;
        try
        {
            var info = new JoyInfoEx
            {
                Size = (uint)Marshal.SizeOf<JoyInfoEx>(),
                Flags = JoyReturnAll,
            };

            if (JoyGetPosEx(joyId, ref info) != ErrorSuccess)
                return false;

            // Standard HID / DirectInput OEM mapping (covers PS4/PS5 HID & generic USB OEM pads)
            uint raw = info.Buttons;
            GamepadButtons b = GamepadButtons.None;
            if ((raw & (1u << 1)) != 0) b |= GamepadButtons.A; // Cross / Btn 2 (or Btn 1 on some pads)
            if ((raw & (1u << 0)) != 0) b |= GamepadButtons.X;
            if ((raw & (1u << 2)) != 0) b |= GamepadButtons.B;
            if ((raw & (1u << 3)) != 0) b |= GamepadButtons.Y;
            if ((raw & (1u << 4)) != 0) b |= GamepadButtons.LeftShoulder;
            if ((raw & (1u << 5)) != 0) b |= GamepadButtons.RightShoulder;
            if ((raw & (1u << 8)) != 0) b |= GamepadButtons.Back;
            if ((raw & (1u << 9)) != 0) b |= GamepadButtons.Start;
            if ((raw & (1u << 10)) != 0) b |= GamepadButtons.LeftThumb;
            if ((raw & (1u << 11)) != 0) b |= GamepadButtons.RightThumb;

            // POV Hat (in hundredths of a degree; 65535 = centered)
            if (info.Pov < 36000)
            {
                if (info.Pov >= 31500 || info.Pov <= 4500) b |= GamepadButtons.DPadUp;
                if (info.Pov >= 4500 && info.Pov <= 13500) b |= GamepadButtons.DPadRight;
                if (info.Pov >= 13500 && info.Pov <= 22500) b |= GamepadButtons.DPadDown;
                if (info.Pov >= 22500 && info.Pov <= 31500) b |= GamepadButtons.DPadLeft;
            }

            float ySign = invertY ? -1f : 1f;
            Vector2 ls = new(
                Math.Clamp((info.Xpos - 32767.5f) / 32767.5f, -1f, 1f),
                Math.Clamp(((info.Ypos - 32767.5f) / 32767.5f) * ySign, -1f, 1f));
            // Most OEM / DualSense HID expose right stick on Z & R axes
            Vector2 rs = new(
                Math.Clamp((info.Zpos - 32767.5f) / 32767.5f, -1f, 1f),
                Math.Clamp(((info.Rpos - 32767.5f) / 32767.5f) * ySign, -1f, 1f));

            snap = new GamepadSnapshot(true, $"DirectInput / OEM #{joyId + 1}", b, raw, ls, rs);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsGameFocused(nint gameHwnd)
    {
        if (gameHwnd == 0)
            return true;
        return GetForegroundWindow() == gameHwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx
    {
        public uint Size;
        public uint Flags;
        public uint Xpos;
        public uint Ypos;
        public uint Zpos;
        public uint Rpos;
        public uint Upos;
        public uint Vpos;
        public uint Buttons;
        public uint ButtonNumber;
        public uint Pov;
        public uint Reserved1;
        public uint Reserved2;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState14(uint dwUserIndex, out XInputState pState);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState910(uint dwUserIndex, out XInputState pState);

    [DllImport("winmm.dll", EntryPoint = "joyGetPosEx")]
    private static extern uint JoyGetPosEx(uint uJoyID, ref JoyInfoEx pji);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
}
