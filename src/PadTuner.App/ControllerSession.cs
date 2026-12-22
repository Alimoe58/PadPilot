using System.Diagnostics;
using PadTuner.Core;
using PadTuner.Core.Controllers;
using PadTuner.Core.Emulation;
using PadTuner.Core.Games;
using PadTuner.Core.Mapping;
using PadTuner.Core.Mods;
using PadTuner.Core.Mouse;
using PadTuner.Core.Power;

namespace PadTuner.App;

/// <summary>
/// One connected controller with its own profile: emulation, mapping, mouse, lights, rumble and battery.
/// It works from the profile's data alone; the pages of the window only edit that profile.
/// Without a controller there is one session without a device, so profiles can be set up beforehand.
/// Everything here runs on the UI thread, except what the services do on the controller's read thread.
/// </summary>
public sealed class ControllerSession : ObservableObject, IDisposable
{
    private static readonly TimeSpan BlinkTime = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan IdentifyTime = TimeSpan.FromMilliseconds(250);
    private const byte IdentifyRumble = 140;

    private readonly ModOverrides _modOverrides;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly IdleTracker _idle = new();
    private readonly BatteryWarning _batteryWarning = new();
    private Vector3S _gyroBias;
    private volatile bool _dirty = true;
    private TimeSpan _blinkUntil;
    private TimeSpan _identifyUntil;
    private bool _overriding;
    private TimeSpan _lastAnimationFrame;
    private TimeSpan _lastSecond;
    private int _batteryPercent = -1;
    private bool _charging;
    private string _batteryText = "";
    private bool? _micMuted;
    private (byte Left, byte Right) _rumbleTest;

    // Rumble requested by a game through the virtual controller (written on a ViGEm thread).
    private volatile int _gameRumble;

    /// <param name="key">Under which the controller's profile is remembered; empty without a device.</param>
    /// <param name="number">Tells controllers apart in the window, starting at 1.</param>
    public ControllerSession(IController? device, string key, int number, ModOverrides modOverrides, GameSwitcher? games = null)
    {
        Device = device;
        Key = key;
        Number = number;
        Games = games ?? new GameSwitcher();
        _modOverrides = modOverrides;
        Emulation.Transform = Mapping.Transform;
        Emulation.StatusChanged += () => EmulationChanged?.Invoke(this);
        Emulation.RumbleRequested += (large, small) =>
        {
            _gameRumble = large << 8 | small;
            _dirty = true;
        };
        Mapping.Special += action => ActionRequested?.Invoke(this, action);
    }

    public IController? Device { get; }
    public string Key { get; }
    public int Number { get; }

    /// <summary>Which of the user's profiles is in use, and its current content.</summary>
    public string ProfileName { get; set; } = "";
    public Profile Profile { get; private set; } = new();

    /// <summary>Follows the running games for this controller.</summary>
    public GameSwitcher Games { get; }

    /// <summary>The profile the user gave this controller, even while a game's profile is in use.</summary>
    public string HomeProfile => Games.ReturnTo ?? ProfileName;

    public EmulationService Emulation { get; } = new();
    public MouseService Mouse { get; } = new();
    public MappingService Mapping { get; } = new();

    /// <summary>For the list in the header, e.g. "2 · Xbox Series X Controller".</summary>
    public string Label => $"{Number} · {Device?.DisplayName}";

    /// <summary>What screen readers say for the entry in the list.</summary>
    public override string ToString() => Label;

    public string BatteryText { get => _batteryText; private set => Set(ref _batteryText, value); }

    /// <summary>What a game wants right now (0–255), shown on the Emulation page.</summary>
    public (int Large, int Small) GameRumble => (_gameRumble >> 8, _gameRumble & 0xFF);

    /// <summary>The sliders on the Lightbar page; not part of a profile.</summary>
    public (byte Left, byte Right) RumbleTest { get => _rumbleTest; set { if (_rumbleTest != value) { _rumbleTest = value; _dirty = true; } } }

    /// <summary>Resting value of the gyro; belongs to the controller, not to a profile.</summary>
    public Vector3S GyroBias
    {
        get => _gyroBias;
        set
        {
            _gyroBias = value;
            Mouse.Gyro = Mouse.Gyro with { Bias = value };
        }
    }

    /// <summary>Raised on any thread when a button mapped to a special action is pressed, or the controller was idle for too long.</summary>
    public event Action<ControllerSession, SpecialAction>? ActionRequested;

    /// <summary>Raised when the state of the virtual controller changed.</summary>
    public event Action<ControllerSession>? EmulationChanged;

    /// <summary>Raised when the battery reaches the warning level (percent).</summary>
    public event Action<ControllerSession, int>? LowBattery;

    /// <summary>Starts reading the controller. Set the profile first, so nothing runs with the wrong settings.</summary>
    public void Start()
    {
        if (Device == null)
            return;
        Device.MotionDisabled = AppSettings.Current.GyroDisabled;
        Mapping.Attach(Device); // before the emulation, which asks it for combinations
        Emulation.Attach(Device);
        Mouse.Attach(Device);
        _idle.Reset(_clock.Elapsed);
    }

    /// <summary>Takes over a profile's settings, at once.</summary>
    public void Use(Profile profile)
    {
        Profile = profile;
        Mapping.Settings = profile.Mapping.Sanitized(); // profile files can be edited by hand
        Mapping.TouchpadIsMouse = profile.TouchpadMouse.Enabled;
        Mouse.Touchpad = profile.TouchpadMouse;
        Mouse.SwipeButtons = Mapping.Settings.SwipeHolds;
        Mouse.Gyro = profile.GyroMouse with { Bias = _gyroBias };
        Emulation.Deadzones = new DeadzoneProfile { LeftStick = profile.LeftStick, RightStick = profile.RightStick, L2 = profile.L2, R2 = profile.R2 };
        if (Emulation.Mode != profile.EmulationMode) // setting the same mode again would retry after an error
            Emulation.Mode = profile.EmulationMode;
        _dirty = true;
    }

    /// <summary>Sends the output again with the next frame, e.g. because a mod changed something.</summary>
    public void Refresh() => _dirty = true;

    /// <summary>Rumbles briefly, so the user can feel which controller this is.</summary>
    public void Identify() => _identifyUntil = _clock.Elapsed + IdentifyTime;

    public void SetMicMuted(bool? muted)
    {
        if (_micMuted == muted)
            return;
        _micMuted = muted;
        _dirty = true;
    }

    /// <summary>Called once per frame: at most one output report, and the checks that run every second.</summary>
    public void Tick()
    {
        if (Device == null)
            return;
        var now = _clock.Elapsed;

        // Low-battery blink and identifying run frame by frame, plus one frame to go back to normal.
        bool overriding = now < _blinkUntil || now < _identifyUntil;
        if (overriding || _overriding)
            _dirty = true;
        _overriding = overriding;
        // Breathing / rainbow: about 30 updates per second are smooth and leave Bluetooth room for the rest.
        if (LightbarEffects.IsAnimated(Profile.Outputs.Effect(), _charging) && now - _lastAnimationFrame >= TimeSpan.FromMilliseconds(33))
        {
            _lastAnimationFrame = now;
            _dirty = true;
        }
        if (_dirty)
        {
            _dirty = false;
            if (!Device.Send(BuildOutput(now)))
                _dirty = true; // retry next frame
        }

        if (!Device.TryGetLatest(out var state, out _))
            return;
        _idle.Update(state!, now);
        if (now - _lastSecond >= TimeSpan.FromSeconds(1))
        {
            _lastSecond = now;
            EverySecond(state!, now);
        }
    }

    private void EverySecond(ControllerState state, TimeSpan now)
    {
        var settings = AppSettings.Current;

        bool charging = state.Charge is ChargeStatus.Charging;
        if (state.BatteryPercent != _batteryPercent || charging != _charging)
        {
            _batteryPercent = state.BatteryPercent;
            _charging = charging;
            _dirty = true;
        }
        BatteryText = state.Charge == ChargeStatus.Unknown ? "" : $"{state.BatteryPercent} %";
        if (settings.LowBatteryWarning && _batteryWarning.Update(state.BatteryPercent, state.Charge, settings.LowBatteryLevel))
        {
            if (settings.LowBatteryBlink)
                _blinkUntil = now + BlinkTime;
            LowBattery?.Invoke(this, state.BatteryPercent);
        }

        // The mic LED shows whether the Windows microphone is muted, if a button is set up to mute it.
        SetMicMuted(Mapping.Settings.Uses(SpecialAction.ToggleMicMute) ? Microphone.IsMuted() : null);

        if (settings.IdleTurnOff != IdleTimeout.Never && Device!.Features.HasFlag(ControllerFeatures.TurnOff)
            && _idle.IdleTime(now) >= TimeSpan.FromMinutes((int)settings.IdleTurnOff))
        {
            _idle.Reset(now); // don't try again every second if Windows refuses
            ActionRequested?.Invoke(this, SpecialAction.TurnOffController);
        }
    }

    /// <summary>
    /// The profile's lights and triggers, with mod commands laid on top; rumble from the game and the
    /// test sliders is added on top of that (the strongest value wins).
    /// </summary>
    private OutputState BuildOutput(TimeSpan now)
    {
        var profile = Profile.Outputs;
        var output = profile.ToState();
        var effect = profile.Effect();
        if (effect != LightbarEffect.Static && (effect != LightbarEffect.Battery || _batteryPercent >= 0))
        {
            var color = (output.LightbarRed, output.LightbarGreen, output.LightbarBlue);
            double brightness = Math.Max(color.LightbarRed, Math.Max(color.LightbarGreen, color.LightbarBlue)) / 255.0;
            var (r, g, b) = LightbarEffects.Color(effect, color, brightness, _batteryPercent, _charging, now.TotalSeconds, profile.EffectSpeed);
            output = output with { LightbarRed = r, LightbarGreen = g, LightbarBlue = b };
        }
        if (_micMuted is bool muted)
            output = output with { MicLed = muted ? MicLed.On : MicLed.Off };
        output = output with { RumbleLeft = _rumbleTest.Left, RumbleRight = _rumbleTest.Right };
        output = _modOverrides.ApplyTo(output);

        // Low battery: blink red for a moment, over everything else.
        if (now < _blinkUntil)
        {
            bool on = (int)((_blinkUntil - now).TotalMilliseconds / 250) % 2 == 0;
            output = output with { LightbarRed = on ? (byte)255 : (byte)0, LightbarGreen = 0, LightbarBlue = 0 };
        }

        var (large, small) = Profile.RumblePassthrough ? GameRumble : (0, 0);
        int identify = now < _identifyUntil ? IdentifyRumble : 0;
        return output with
        {
            RumbleLeft = (byte)Math.Max(output.RumbleLeft, Math.Max(large, identify)),
            RumbleRight = (byte)Math.Max(output.RumbleRight, small),
        };
    }

    /// <summary>Stops everything. The device itself is closed by whoever opened it.</summary>
    public void Dispose()
    {
        // Detach first: the device's read thread must not be inside the emulation while it shuts down.
        Emulation.Dispose();
        Mouse.Dispose();
        Mapping.Dispose();
    }
}
