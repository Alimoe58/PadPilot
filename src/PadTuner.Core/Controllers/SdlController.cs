using SDL;
using static SDL.SDL3;

namespace PadTuner.Core.Controllers;

/// <summary>
/// A controller opened through SDL. SDL calls only happen on the source's worker thread; the app reads
/// the latest state and leaves its output here. Values are converted to PadTuner's units (DualSense style).
/// </summary>
public sealed unsafe class SdlController : IController
{
    private const uint RumbleMilliseconds = 1500;
    private static readonly TimeSpan RumbleRefresh = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan PowerRefresh = TimeSpan.FromSeconds(2);

    private readonly SdlControllerSource _source;
    private readonly SDL_Gamepad* _pad;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly int _touchpad;
    private readonly bool _xinput;
    private readonly ControllerFeatures _fixedFeatures;
    private readonly TouchIds _touchIds = new();
    private bool _closed; // worker thread only
    private volatile bool _gone;
    private volatile ControllerState? _latest;
    private volatile OutputState? _output;
    private volatile bool _motionDisabled;
    private long _reportCount;

    private OutputState? _applied;
    private TimeSpan _rumbleSent;
    private TimeSpan _powerRead;
    private int _batteryPercent;
    private volatile ChargeStatus _charge = ChargeStatus.Unknown;

    /// <param name="devicePath">Path of the Windows device, or SDL's own name for it if that isn't known.</param>
    internal SdlController(SdlControllerSource source, SDL_Gamepad* pad, SDL_JoystickID id, string devicePath)
    {
        _source = source;
        _pad = pad;
        Id = id;
        DisplayName = SDL_GetGamepadName(pad) ?? "Gamepad";
        DevicePath = devicePath;
        _xinput = XInputPads.IsSlot(SDL_GetGamepadPath(pad) ?? "");
        VendorId = SDL_GetGamepadVendor(pad);
        ProductId = SDL_GetGamepadProduct(pad);
        SerialNumber = SDL_GetGamepadSerial(pad) is { Length: > 0 } serial ? serial : null;
        Connection = SDL_GetGamepadConnectionState(pad) == SDL_JoystickConnectionState.SDL_JOYSTICK_CONNECTION_WIRELESS
            ? ConnectionType.Bluetooth
            : ConnectionType.Usb;

        Kind = SdlConvert.Kind(SDL_GetRealGamepadType(pad), VendorId, SDL_GetGamepadButtonLabel(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH));
        foreach (var (sdl, button) in SdlConvert.ButtonMap)
            if (SDL_GamepadHasButton(pad, sdl))
                AvailableButtons |= button;
        if (SDL_GamepadHasAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER)) AvailableButtons |= Buttons.L2;
        if (SDL_GamepadHasAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER)) AvailableButtons |= Buttons.R2;

        // Two pads (Steam): the right one works as mouse, like on the Steam controllers themselves.
        _touchpad = SDL_GetNumGamepadTouchpads(pad) - 1;
        bool gyro = SDL_GamepadHasSensor(pad, SDL_SensorType.SDL_SENSOR_GYRO);
        if (gyro)
        {
            SDL_SetGamepadSensorEnabled(pad, SDL_SensorType.SDL_SENSOR_GYRO, true);
            SDL_SetGamepadSensorEnabled(pad, SDL_SensorType.SDL_SENSOR_ACCEL, true);
        }
        ReadPower();

        var props = SDL_GetGamepadProperties(pad);
        _fixedFeatures = (SDL_GetBooleanProperty(props, SDL_PROP_GAMEPAD_CAP_RUMBLE_BOOLEAN, false) ? ControllerFeatures.Rumble : 0)
            | (SDL_GetBooleanProperty(props, SDL_PROP_GAMEPAD_CAP_RGB_LED_BOOLEAN, false) ? ControllerFeatures.Lightbar : 0)
            | (gyro ? ControllerFeatures.Motion : 0)
            | (_touchpad >= 0 ? ControllerFeatures.Touchpad : 0);
    }

    internal SDL_JoystickID Id { get; }

    /// <summary>Unplugged, or closed by the app.</summary>
    internal bool IsGone => _gone;

    public string DisplayName { get; }
    public ControllerKind Kind { get; }
    public Buttons AvailableButtons { get; }

    /// <summary>Whether there is a battery is only known once the controller has reported it.</summary>
    public ControllerFeatures Features =>
        _fixedFeatures | (_charge != ChargeStatus.Unknown ? ControllerFeatures.Battery : ControllerFeatures.None);

    public bool IsExperimental => true;
    public ConnectionType Connection { get; }
    public int VendorId { get; }
    public int ProductId { get; }
    public string DevicePath { get; }
    public string? SerialNumber { get; }
    public long ReportCount => Interlocked.Read(ref _reportCount);
    public bool MotionDisabled { get => _motionDisabled; set => _motionDisabled = value; }

    public event Action<ControllerState>? StateReceived;
    public event Action<IController>? Disconnected;

    /// <summary>SDL hands out finished values, so there is no raw report.</summary>
    public bool TryGetLatest(out ControllerState? state, out byte[] raw)
    {
        state = _latest;
        raw = [];
        return state != null;
    }

    public bool Send(OutputState state)
    {
        _output = state;
        return !_gone;
    }

    public bool TurnOff() => false;

    /// <summary>Applies pending output and passes the current input on. Called a few hundred times per second.</summary>
    internal void Update()
    {
        if (_closed)
            return;
        ApplyOutput();
        if (_clock.Elapsed - _powerRead >= PowerRefresh)
            ReadPower();

        var state = ReadState();
        _latest = state;
        Interlocked.Increment(ref _reportCount);
        StateReceived?.Invoke(state);
    }

    internal void ReportGone() => Disconnected?.Invoke(this);

    internal void CloseHandle()
    {
        _gone = true;
        if (_closed)
            return;
        _closed = true;
        SDL_RumbleGamepad(_pad, 0, 0, 0);
        SDL_CloseGamepad(_pad);
    }

    public void Dispose()
    {
        if (_gone)
            return;
        _gone = true;
        if (_source.IsWorkerThread)
        {
            _source.Close(this);
            return;
        }
        // Wait briefly, so motors are off before the app goes on (or ends).
        using var done = new ManualResetEventSlim();
        if (_source.Post(() => { _source.Close(this); done.Set(); }))
            done.Wait(TimeSpan.FromSeconds(1));
    }

    private void ApplyOutput()
    {
        if (_output is not OutputState output)
            return;
        bool rumbleChanged = _applied == null || output.RumbleLeft != _applied.RumbleLeft || output.RumbleRight != _applied.RumbleRight;
        bool rumbling = (output.RumbleLeft | output.RumbleRight) != 0;
        // SDL stops rumble after the given time, so it is renewed while it should go on.
        if (rumbleChanged || (rumbling && _clock.Elapsed - _rumbleSent >= RumbleRefresh))
        {
            SDL_RumbleGamepad(_pad, (ushort)(output.RumbleLeft * 257), (ushort)(output.RumbleRight * 257), RumbleMilliseconds);
            _rumbleSent = _clock.Elapsed;
        }
        if (Features.HasFlag(ControllerFeatures.Lightbar) && (_applied == null
            || (output.LightbarRed, output.LightbarGreen, output.LightbarBlue) != (_applied.LightbarRed, _applied.LightbarGreen, _applied.LightbarBlue)))
        {
            SDL_SetGamepadLED(_pad, output.LightbarRed, output.LightbarGreen, output.LightbarBlue);
        }
        _applied = output;
    }

    private void ReadPower()
    {
        _powerRead = _clock.Elapsed;
        int percent = -1;
        var power = SDL_GetGamepadPowerInfo(_pad, &percent);
        (_batteryPercent, _charge) = SdlConvert.Battery(power, percent, _xinput);
    }

    private ControllerState ReadState()
    {
        var buttons = Buttons.None;
        foreach (var (sdl, button) in SdlConvert.ButtonMap)
            if (SDL_GetGamepadButton(_pad, sdl))
                buttons |= button;

        byte l2 = SdlConvert.Trigger(SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER));
        byte r2 = SdlConvert.Trigger(SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER));
        if (l2 >= SdlConvert.TriggerPressed) buttons |= Buttons.L2;
        if (r2 >= SdlConvert.TriggerPressed) buttons |= Buttons.R2;

        return new ControllerState
        {
            Buttons = buttons,
            LeftX = SdlConvert.Stick(SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX)),
            LeftY = SdlConvert.Stick(SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY)),
            RightX = SdlConvert.Stick(SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX)),
            RightY = SdlConvert.Stick(SDL_GetGamepadAxis(_pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY)),
            L2 = l2,
            R2 = r2,
            Touch1 = ReadFinger(0),
            Touch2 = ReadFinger(1),
            Gyro = ReadSensor(SDL_SensorType.SDL_SENSOR_GYRO, SdlConvert.GyroUnits),
            Accel = ReadSensor(SDL_SensorType.SDL_SENSOR_ACCEL, SdlConvert.AccelUnits),
            BatteryPercent = _batteryPercent,
            Charge = _charge,
        };
    }

    private TouchPoint ReadFinger(int finger)
    {
        if (_touchpad < 0)
            return default;
        SDLBool down = false;
        float x = 0, y = 0, pressure = 0;
        return SDL_GetGamepadTouchpadFinger(_pad, _touchpad, finger, &down, &x, &y, &pressure)
            ? _touchIds.Next(finger, down, x, y)
            : default;
    }

    private Vector3S ReadSensor(SDL_SensorType type, double units)
    {
        if (_motionDisabled || !Features.HasFlag(ControllerFeatures.Motion))
            return default;
        float* v = stackalloc float[3];
        return SDL_GetGamepadSensorData(_pad, type, v, 3)
            ? new Vector3S(SdlConvert.ToShort(v[0] * units), SdlConvert.ToShort(v[1] * units), SdlConvert.ToShort(v[2] * units))
            : default;
    }
}
