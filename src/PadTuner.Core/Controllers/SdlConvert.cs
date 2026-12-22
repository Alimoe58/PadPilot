using SDL;

namespace PadTuner.Core.Controllers;

/// <summary>SDL's values in PadTuner's units, which follow the DualSense.</summary>
public static class SdlConvert
{
    /// <summary>From this trigger value (0–255) on, the trigger also counts as a pressed button.</summary>
    public const byte TriggerPressed = 25;

    /// <summary>SDL reports turning in rad/s; PadTuner uses about 16.4 units per °/s.</summary>
    public const double GyroUnits = 180 / Math.PI * Mouse.GyroMouse.RawPerDegreePerSecond;

    /// <summary>SDL reports acceleration in m/s²; PadTuner uses 8192 units per g.</summary>
    public const double AccelUnits = 8192 / 9.80665;

    /// <summary>By position, not by label: the lower button is Cross, A on Xbox and B on Nintendo.</summary>
    public static readonly (SDL_GamepadButton Sdl, Buttons Button)[] ButtonMap =
    [
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, Buttons.Cross),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, Buttons.Circle),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, Buttons.Square),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, Buttons.Triangle),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, Buttons.Create),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, Buttons.Options),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, Buttons.PS),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, Buttons.L3),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, Buttons.R3),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, Buttons.L1),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, Buttons.R1),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, Buttons.DPadUp),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, Buttons.DPadDown),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, Buttons.DPadLeft),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, Buttons.DPadRight),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_TOUCHPAD, Buttons.TouchpadClick),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_MISC1, Buttons.Mute), // Xbox share, Switch capture
    ];

    /// <summary>Decides which button names are shown. Unknown controllers mostly have Xbox-style A/B/X/Y buttons.</summary>
    /// <param name="southLabel">What is printed on the lower face button.</param>
    public static ControllerKind Kind(SDL_GamepadType type, int vendorId, SDL_GamepadButtonLabel southLabel) => type switch
    {
        _ when vendorId == 0x28DE => ControllerKind.Steam,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => ControllerKind.DualShock,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360 or SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOXONE => ControllerKind.Xbox,
        _ => southLabel switch
        {
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_B => ControllerKind.Nintendo,
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_CROSS => ControllerKind.DualShock,
            _ => ControllerKind.Xbox,
        },
    };

    /// <summary>−32768…32767 → 0–255 with 128 in the centre.</summary>
    public static byte Stick(short value) => (byte)(128 + value / 256); // rounds towards the centre: a resting stick can be -1

    /// <summary>0…32767 → 0–255.</summary>
    public static byte Trigger(short value) => (byte)(Math.Max((int)value, 0) * 255 / short.MaxValue);

    public static short ToShort(double value) => (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    /// <param name="xinput">XInput can't tell charging; SDL then says "charging, 100 %" for every wired controller, even without a battery.</param>
    public static (int Percent, ChargeStatus Charge) Battery(SDL_PowerState power, int percent, bool xinput)
    {
        if (xinput && power == SDL_PowerState.SDL_POWERSTATE_CHARGING)
            return (0, ChargeStatus.Unknown);
        var charge = power switch
        {
            SDL_PowerState.SDL_POWERSTATE_ON_BATTERY => ChargeStatus.Discharging,
            SDL_PowerState.SDL_POWERSTATE_CHARGING => ChargeStatus.Charging,
            SDL_PowerState.SDL_POWERSTATE_CHARGED => ChargeStatus.Full,
            _ => ChargeStatus.Unknown,
        };
        return percent < 0 ? (0, ChargeStatus.Unknown) : (Math.Min(percent, 100), charge);
    }
}

/// <summary>Gives every touch its own number, which SDL doesn't report: a new one each time a finger lands.</summary>
public sealed class TouchIds
{
    private readonly bool[] _down = new bool[2];
    private readonly byte[] _ids = new byte[2];
    private byte _next;

    /// <param name="x">0–1 from left to right.</param>
    /// <param name="y">0–1 from top to bottom.</param>
    public TouchPoint Next(int finger, bool down, float x, float y)
    {
        if (down && !_down[finger])
            _ids[finger] = _next = (byte)((_next + 1) & 0x7F);
        _down[finger] = down;
        return new TouchPoint(down, _ids[finger], (int)(Math.Clamp(x, 0, 1) * 1919), (int)(Math.Clamp(y, 0, 1) * 1079));
    }
}
