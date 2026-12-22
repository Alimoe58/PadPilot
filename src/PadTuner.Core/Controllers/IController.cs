namespace PadTuner.Core.Controllers;

/// <summary>What a controller looks like; decides which drawing and button names are shown.</summary>
public enum ControllerKind
{
    Generic,
    DualSense,
    DualShock,
    Xbox,
    Nintendo,
    Steam,
}

/// <summary>What a controller can do. Outputs it doesn't have are ignored by <see cref="IController.Send"/>.</summary>
[Flags]
public enum ControllerFeatures
{
    None = 0,
    Rumble = 1 << 0,
    Lightbar = 1 << 1,
    PlayerLeds = 1 << 2,
    MicLed = 1 << 3,
    AdaptiveTriggers = 1 << 4,
    Motion = 1 << 5,
    Touchpad = 1 << 6,
    Battery = 1 << 7,

    /// <summary>Can be switched off by the PC (see <see cref="IController.TurnOff"/>).</summary>
    TurnOff = 1 << 8,
}

/// <summary>
/// An open, connected controller of any brand. Input arrives on a background thread; the UI picks up
/// the latest state at its own pace via <see cref="TryGetLatest"/>.
/// </summary>
public interface IController : IDisposable
{
    string DisplayName { get; }
    ControllerKind Kind { get; }
    ControllerFeatures Features { get; }

    /// <summary>Buttons this controller has; the app leaves out the others.</summary>
    Buttons AvailableButtons { get; }

    /// <summary>Support for this controller was never tested with a real one; the app says so.</summary>
    bool IsExperimental { get; }

    ConnectionType Connection { get; }
    int VendorId { get; }
    int ProductId { get; }

    /// <summary>Windows device path; identifies the controller while it is connected and lets HidHide hide it.</summary>
    string DevicePath { get; }

    /// <summary>
    /// Identifies this very controller, also over another connection or after a restart; null if it doesn't tell.
    /// Personal: only for the local settings file, never for bug reports.
    /// </summary>
    string? SerialNumber { get; }

    /// <summary>Number of input reports received so far.</summary>
    long ReportCount { get; }

    /// <summary>When set, gyro and accelerometer values are zeroed, so nothing in the app receives motion data.</summary>
    bool MotionDisabled { get; set; }

    /// <summary>Raised on the read thread for every input report, for low-latency consumers like emulation.</summary>
    event Action<ControllerState>? StateReceived;

    /// <summary>Raised on the read thread when the controller is unplugged or the connection drops.</summary>
    event Action<IController>? Disconnected;

    /// <summary>The latest state and the report it came from. False until the first report has arrived.</summary>
    bool TryGetLatest(out ControllerState? state, out byte[] raw);

    /// <summary>Sends lights, rumble and trigger effects. Returns false if the write failed.</summary>
    bool Send(OutputState state);

    /// <summary>Turns the controller off. Returns false when that isn't possible or Windows refused.</summary>
    bool TurnOff();
}
