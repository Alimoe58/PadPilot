using System.Windows.Threading;
using PadTuner.Core;
using PadTuner.Core.Controllers;
using PadTuner.Core.Emulation;
using PadTuner.Core.Mapping;
using PadTuner.Core.Power;

namespace PadTuner.App;

/// <summary>Which button view is shown. New controller families get their own value and view.</summary>
public enum ButtonLayout
{
    Generic,
    PlayStation5,
    OffsetSticks,
}

/// <summary>
/// The window's data: opens and closes controllers, and shows the selected one. What a controller does
/// is up to its <see cref="ControllerSession"/>; the pages edit the selected controller's profile.
/// </summary>
public sealed class MainViewModel : ObservableObject, IProfileHost, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _uiTimer;
    private readonly ControllerFinder _finder;

    // Without a controller a session without a device is selected.
    private ControllerSession _selected;
    private bool _edited;            // the pages have changes the sessions don't know yet
    private bool _chosenWithoutController; // the profile picked while nothing was connected goes to the next controller
    private readonly Dictionary<string, ControllerSession> _earlier = []; // disconnected since the start, by key

    private long _rateCount;
    private DateTime _rateTime = DateTime.UtcNow;
    private ControllerState? _lastState;
    private DateTime _lastHiddenRefresh;

    // Mods: commands arrive on network/file threads and are laid over every controller's profile.
    private readonly PadTuner.Core.Mods.ModOverrides _modOverrides = new();
    private readonly PadTuner.Core.Mods.UdpModServer _modUdp = new();
    private readonly PadTuner.Core.Mods.ModFileWatcher _modFile = new();
    private volatile string _modStatusJson = "{\"ok\":true,\"connected\":false}";
    // HidHide calls start a short-lived process, so they run in the background, one after another.
    private readonly HidHideController _hidHide = new(AppSettings.Current.HidHideHiddenInstances, AppSettings.Current.HidHideCloakSetByUs);
    private Task _hidHideWork = Task.CompletedTask;
    private string? _hidHideWanted;
    private string _statusKey = "Status_Searching";

    /// <summary>Without a controller all pages are shown, so everything can be set up beforehand.</summary>
    private const ControllerFeatures Everything = ~ControllerFeatures.None;

    private ControllerState _state = new();
    private string _status = "";
    private string _connection = "–";
    private string _battery = "–";
    private string _reportRate = "–";
    private string _rawHex = "";
    // Shown before a controller connects; TryConnect then picks the matching one.
    private ButtonLayout _layout = ButtonLayout.PlayStation5;
    private string _controllerName = "";
    private bool _isBluetooth;
    private bool _isConnected;
    private bool _isExperimental;
    private bool _hasBattery;
    private ControllerFeatures _features = Everything;
    private Buttons _availableButtons = ~Buttons.None;
    private string _batteryGlyph = "";
    private string _powerMessage = "";

    /// <summary>All connected controllers, in the order they were connected.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ControllerSession> Controllers { get; } = [];
    public bool HasSeveral => Controllers.Count > 1;
    public bool HasOneOrNone => !HasSeveral;

    /// <summary>The controller shown in the window. Picking one lets it rumble briefly.</summary>
    public ControllerSession? SelectedController
    {
        get => _selected.Device != null ? _selected : null;
        set
        {
            // The list briefly pushes null while it changes.
            if (value == null || value == _selected || !Controllers.Contains(value))
                return;
            Select(value);
            value.Identify();
        }
    }

    private IController? Device => _selected.Device;

    IReadOnlyList<ControllerSession> IProfileHost.Sessions => Controllers.Count > 0 ? Controllers : [_selected];
    ControllerSession IProfileHost.Selected => _selected;
    Profile IProfileHost.Capture() => CaptureProfile();
    void IProfileHost.Show(Profile profile) => ShowProfile(profile);

    public ControllerState State { get => _state; private set => Set(ref _state, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Connection { get => _connection; private set => Set(ref _connection, value); }
    public string Battery { get => _battery; private set => Set(ref _battery, value); }
    public string ReportRate { get => _reportRate; private set => Set(ref _reportRate, value); }
    public string RawHex { get => _rawHex; private set => Set(ref _rawHex, value); }
    public ButtonLayout Layout { get => _layout; private set => Set(ref _layout, value); }
    public string ControllerName { get => _controllerName; private set => Set(ref _controllerName, value); }

    public bool IsConnected { get => _isConnected; private set => Set(ref _isConnected, value); }

    /// <summary>The connected controller is one PadTuner was never tested with.</summary>
    public bool IsExperimental { get => _isExperimental; private set => Set(ref _isExperimental, value); }

    /// <summary>What the connected controller can do; pages and settings for anything else are hidden.</summary>
    public ControllerFeatures Features
    {
        get => _features;
        private set
        {
            if (!Set(ref _features, value))
                return;
            OnPropertyChanged(nameof(HasLights));
            OnPropertyChanged(nameof(LightsTitle));
            OnPropertyChanged(nameof(LightsGlyph));
            OnPropertyChanged(nameof(CanTurnOff));
        }
    }

    public Buttons AvailableButtons { get => _availableButtons; private set => Set(ref _availableButtons, value); }

    /// <summary>The lightbar page also holds the rumble test, which is all that's left of it without lights.</summary>
    public string LightsTitle => Loc.Get(HasLights ? "Tab_Lightbar" : "Tab_Rumble");
    public string LightsGlyph => HasLights ? "\uEA80" : "\uE877";
    public bool HasLights => (Features & (ControllerFeatures.Lightbar | ControllerFeatures.PlayerLeds | ControllerFeatures.MicLed)) != 0;

    public bool CanTurnOff => IsConnected && Features.HasFlag(ControllerFeatures.TurnOff);

    /// <summary>False when the controller has no battery or doesn't report it.</summary>
    public bool HasBattery { get => _hasBattery; private set => Set(ref _hasBattery, value); }

    /// <summary>Icon for the header: Bluetooth or cable.</summary>
    public string ConnectionGlyph => IsBluetooth ? "" : "";

    /// <summary>Battery icon for the header: empty to full in 11 steps, with a plug while charging.</summary>
    public string BatteryGlyph { get => _batteryGlyph; private set => Set(ref _batteryGlyph, value); }

    public bool IsBluetooth
    {
        get => _isBluetooth;
        private set
        {
            if (Set(ref _isBluetooth, value))
                OnPropertyChanged(nameof(ConnectionGlyph));
        }
    }
    public string PowerMessage { get => _powerMessage; private set => Set(ref _powerMessage, value); }

    private string _trayText = "PadTuner";

    /// <summary>One line about all controllers for the tray icon.</summary>
    public string TrayText { get => _trayText; private set => Set(ref _trayText, value); }

    /// <summary>Raised on the UI thread with a ready text when a battery reaches the warning level.</summary>
    public event Action<string>? LowBattery;

    public OutputViewModel Output { get; } = new();
    public UpdateViewModel Update { get; } = new(AppSettings.Current);
    public MappingViewModel Mapping { get; }
    public DeadzonesViewModel Deadzones { get; } = new(AppSettings.Current);
    public SettingsViewModel Settings { get; } = new(AppSettings.Current);
    public EmulationViewModel Emulation { get; }
    public MouseViewModel Mouse { get; }
    public ModsViewModel Mods { get; }
    public ProfilesViewModel Profiles { get; }

    /// <summary>False while the window is hidden in the tray; the live view then only refreshes twice a second.</summary>
    public bool IsUiVisible { get; set; } = true;

    /// <param name="finder">Where controllers come from; only given in tests.</param>
    public MainViewModel(Dispatcher dispatcher, ControllerFinder? finder = null)
    {
        _dispatcher = dispatcher;
        _finder = finder ?? new ControllerFinder(new DualSenseSource(), new SdlControllerSource());
        _uiTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick(), dispatcher);
        _selected = NewSession(null, "", 0);
        Settings.Changed += () =>
        {
            foreach (var session in Controllers)
                session.Device!.MotionDisabled = AppSettings.Current.GyroDisabled;
            Mouse!.RefreshGyroSwitch();
        };
        Mouse = new MouseViewModel(AppSettings.Current);
        Mouse.CalibrationRequested += CalibrateGyro;
        Mapping = new MappingViewModel();
        Emulation = new EmulationViewModel(AppSettings.Current);
        Emulation.Show(_selected.Emulation);
        Emulation.DriversChecked += () =>
        {
            foreach (var session in Controllers)
                if (session.Emulation.Status == EmulationStatus.DriverMissing)
                    session.Emulation.Retry();
        };

        // The snapshot is refreshed once per second; whether a mod is in control is added live,
        // so the reply to a command already reflects that command.
        _modUdp.StatusJson = () => _modStatusJson[..^1] + $",\"modOverrides\":{(_modOverrides.IsActive ? "true" : "false")}}}";
        _modUdp.Received += (cmd, error) => OnModCommand("UDP", cmd, error);
        _modFile.Received += (cmd, error) => OnModCommand(Loc.Get("Mods_SourceFile"), cmd, error);
        Mods = new ModsViewModel(_modUdp, _modFile, _modOverrides, AppSettings.Current);
        Mods.OverridesCleared += RefreshOutputs;

        Loc.Instance.PropertyChanged += (_, _) => UpdateTexts();
        UpdateTexts();

        // A previous run may have crashed while a controller was hidden: give it back first.
        UpdateHidHide(again: true);

        // Must stay last: capturing and loading a profile touches all the view models above.
        Profiles = new ProfilesViewModel(this, AppSettings.Current);
        Profiles.Assigned += (session, byUser) =>
        {
            if (byUser && session.Device == null)
                _chosenWithoutController = true;
            Remember(session);
            UpdateHidHide();
        };
        Profiles.Renamed += OnProfileRenamed;
        Remember(_selected);

        // Sliders fire many changes per second; Tick() passes them on once per frame.
        Output.Changed += () => _edited = true;
        Deadzones.Changed += () => _edited = true;
        Mouse.Changed += () => _edited = true;
        Mapping.Changed += () => _edited = true;
        Emulation.Changed += () => _edited = true;
    }

    private ControllerSession NewSession(IController? device, string key, int number, PadTuner.Core.Games.GameSwitcher? games = null)
    {
        var session = new ControllerSession(device, key, number, _modOverrides, games);
        session.ActionRequested += (s, action) => _dispatcher.BeginInvoke(() => OnSpecialAction(s, action));
        session.EmulationChanged += s => _dispatcher.BeginInvoke(() =>
        {
            if (s == _selected)
                Emulation!.UpdateStatus();
            UpdateHidHide(again: true);
        });
        session.LowBattery += (s, percent) => LowBattery?.Invoke(HasSeveral
            ? Loc.Format("Battery_LowNamed", s.Label, percent)
            : Loc.Format("Battery_Low", percent));
        return session;
    }

    /// <summary>
    /// Plain-text summary for bug reports: app, Windows, controller, drivers and the main settings.
    /// Leaves out anything personal (no serial number, Bluetooth address, user name or paths).
    /// </summary>
    public string BuildDiagnostics()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"PadTuner {UpdateViewModel.CurrentText}");
        sb.AppendLine($"Windows: {WindowsDescription()}");
        sb.AppendLine($".NET: {Environment.Version}");

        if (Controllers.Count == 0)
            sb.AppendLine("Controller: not connected");
        foreach (var session in Controllers)
        {
            var device = session.Device!;
            bool hasState = device.TryGetLatest(out var state, out _);
            sb.AppendLine($"Controller {session.Number}{(session == _selected && HasSeveral ? " (selected)" : "")}: " +
                          $"{device.DisplayName} (VID 0x{device.VendorId:X4}, PID 0x{device.ProductId:X4}), " +
                          $"{(device.Connection == ConnectionType.Usb ? "USB" : "Bluetooth")}, " +
                          (hasState ? $"battery {state!.BatteryPercent} % ({state.Charge})" : "no input yet") +
                          (session == _selected ? $", {ReportRate}" : ""));
            sb.AppendLine($"  Features: {device.Features}{(device.IsExperimental ? " (experimental, via SDL)" : "")}");
            sb.AppendLine($"  Emulation: {session.Emulation.Mode}, status {session.Emulation.Status}" +
                          $"{(session.Emulation.ErrorMessage is string problem ? $" ({problem})" : "")}, " +
                          $"hidden: {(_hidHide.IsHidden(device.DevicePath) ? "yes" : "no")}");
        }

        sb.AppendLine($"Drivers: {Emulation.ViGEm.Summary} | {Emulation.HidHideDriver.Summary}" +
                      $"{(Emulation.HidHideDriver.Installed && !HidHideController.IsInstalled ? " (HidHideCLI.exe not found)" : "")}");
        sb.AppendLine($"Emulation set to: {Emulation.Mode}, hide controller with HidHide: {(Emulation.HideController ? "on" : "off")}");
        sb.AppendLine($"Mouse: touchpad {(Mouse.TouchpadEnabled ? "on" : "off")}, gyro {(Mouse.GyroEnabled ? $"on ({Mouse.Activation})" : "off")}, " +
                      $"gyro data {(AppSettings.Current.GyroDisabled ? "disabled" : "enabled")}");
        sb.AppendLine($"Mods: UDP {(AppSettings.Current.ModUdpEnabled ? $"on (port {AppSettings.Current.ModUdpPort}, {(Mods.UdpOk ? "listening" : "not listening")})" : "off")}, " +
                      $"text file {(AppSettings.Current.ModFileEnabled ? "on" : "off")}, mod overrides active: {(_modOverrides.IsActive ? "yes" : "no")}");
        var map = Mapping.Settings;
        sb.AppendLine($"Mapping: {map.Buttons.Count} button(s) changed" +
                      $"{(map.Buttons.Count > 0 ? $" ({string.Join(", ", map.Buttons.Select(b => $"{b.Key}→{b.Value.Kind}"))})" : "")}, " +
                      $"{map.Combos.Count} combination(s), left stick {map.LeftStick}, right stick {map.RightStick}");
        sb.AppendLine($"Battery warning: {(AppSettings.Current.LowBatteryWarning ? $"at {AppSettings.Current.LowBatteryLevel} %" : "off")}, " +
                      $"idle turn-off: {AppSettings.Current.IdleTurnOff}, update check: {(AppSettings.Current.CheckForUpdates ? "on" : "off")}");
        sb.Append($"Language: {Loc.Instance.Language}");
        if (CrashLog.LastEntry() is string crash)
        {
            sb.AppendLine().AppendLine().AppendLine("Last error:");
            sb.Append(crash.Length > 4000 ? crash[..4000] + " …" : crash);
        }
        return sb.ToString();
    }

    private static string WindowsDescription()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string product = key?.GetValue("ProductName") as string ?? "Windows";
            string build = key?.GetValue("CurrentBuild") as string ?? "?";
            // Windows 11 still reports "Windows 10" as product name; the build number tells them apart.
            if (int.TryParse(build, out int b) && b >= 22000)
                product = product.Replace("Windows 10", "Windows 11");
            string release = key?.GetValue("DisplayVersion") as string ?? "";
            string ubr = key?.GetValue("UBR")?.ToString() ?? "0";
            return $"{product} {release} (build {build}.{ubr}), {(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")}".Replace("  ", " ");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return Environment.OSVersion.VersionString;
        }
    }

    private Profile CaptureProfile() => new()
    {
        Outputs = Output.ToProfile(),
        LeftStick = Deadzones.LeftStick.Settings,
        RightStick = Deadzones.RightStick.Settings,
        L2 = Deadzones.L2.Settings,
        R2 = Deadzones.R2.Settings,
        EmulationMode = Emulation.Mode,
        HideControllerWithHidHide = Emulation.HideController,
        RumblePassthrough = Emulation.RumblePassthrough,
        TouchpadMouse = Mouse.TouchpadSettings,
        GyroMouse = Mouse.GyroSettings with { Bias = default }, // calibration belongs to the controller, not the profile
        Mapping = Mapping.Settings,
    };

    private void ShowProfile(Profile p)
    {
        Output.Apply(p.Outputs);
        Deadzones.LeftStick.Apply(p.LeftStick);
        Deadzones.RightStick.Apply(p.RightStick);
        Deadzones.L2.Apply(p.L2);
        Deadzones.R2.Apply(p.R2);
        Emulation.Mode = p.EmulationMode;
        Emulation.HideController = p.HideControllerWithHidHide;
        Emulation.RumblePassthrough = p.RumblePassthrough;
        Mouse.Apply(p.TouchpadMouse, p.GyroMouse);
        Mapping.Apply(p.Mapping);
    }

    /// <summary>A controller button mapped to a special action was pressed, or the controller was idle for too long.</summary>
    private void OnSpecialAction(ControllerSession session, SpecialAction action)
    {
        if (!Controllers.Contains(session))
            return; // disconnected in the meantime
        switch (action)
        {
            case SpecialAction.ToggleMicMute:
                session.SetMicMuted(Microphone.Toggle()); // other controllers follow within a second
                break;
            case SpecialAction.NextProfile:
                Profiles.SwitchToNext(session);
                break;
            case SpecialAction.TurnOffController:
                TurnOff(session);
                break;
        }
    }

    /// <summary>Turns the shown Bluetooth controller off; over USB this isn't possible.</summary>
    public void TurnOffController() => TurnOff(_selected);

    private void TurnOff(ControllerSession session)
    {
        if (session.Device is not { } device)
            return;
        string message = device.Connection != ConnectionType.Bluetooth ? "Power_UsbOnly"
            : !device.Features.HasFlag(ControllerFeatures.TurnOff) ? "Power_NotSupported"
            : device.TurnOff() ? "Power_TurnedOff"
            : "Power_Failed";
        if (session == _selected)
            PowerMessage = Loc.Get(message);
    }

    private void CalibrateGyro()
    {
        var session = _selected;
        if (session.Device == null)
        {
            Mouse.CalibrationDone(success: false);
            return;
        }
        session.Mouse.StartCalibration(TimeSpan.FromSeconds(2), bias => _dispatcher.BeginInvoke(() =>
        {
            if (bias is Vector3S b)
            {
                session.GyroBias = b;
                Remember(session);
            }
            if (session == _selected && bias is Vector3S shown)
                Mouse.Bias = shown;
            Mouse.CalibrationDone(bias != null);
        }));
    }

    private void RefreshOutputs()
    {
        foreach (var session in Controllers)
            session.Refresh();
    }

    /// <summary>Called on a network or file thread for every mod command.</summary>
    private void OnModCommand(string source, PadTuner.Core.Mods.ModCommand? cmd, string? error)
    {
        if (cmd != null && !cmd.IsStatusRequest)
        {
            _modOverrides.Apply(cmd);
        }
        _dispatcher.BeginInvoke(() =>
        {
            RefreshOutputs();
            Mods.Report(source, cmd, error);
        });
    }

    /// <summary>The reply mods get to every command, refreshed once per second. Tells about the first controller.</summary>
    private void UpdateModStatus()
    {
        var first = Controllers.FirstOrDefault();
        ControllerState? state = null;
        bool connected = first != null && first.Device!.TryGetLatest(out state, out _);
        var status = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["connected"] = connected,
            ["controller"] = connected ? first!.Device!.DisplayName : null,
            ["connection"] = connected ? (first!.Device!.Connection == ConnectionType.Usb ? "usb" : "bluetooth") : null,
            ["battery"] = connected ? state!.BatteryPercent : null,
            ["charging"] = connected ? state!.Charge is ChargeStatus.Charging or ChargeStatus.Full : null,
            ["emulation"] = first?.Emulation.Status == EmulationStatus.Active ? first.Emulation.Mode.ToString().ToLowerInvariant() : "off",
            ["controllers"] = Controllers.Count,
        };
        _modStatusJson = System.Text.Json.JsonSerializer.Serialize(status);
    }

    /// <summary>
    /// Hides every real controller that has an active virtual one (if its profile wants that),
    /// and makes sure all others are visible.
    /// </summary>
    /// <param name="again">Also try when the same controllers were asked for last time.</param>
    private void UpdateHidHide(bool again = false)
    {
        if (!HidHideController.IsInstalled)
            return;

        string[] paths = Controllers
            .Where(s => s.Profile.HideControllerWithHidHide && s.Emulation.Status == EmulationStatus.Active)
            .Select(s => s.Device!.DevicePath)
            .ToArray();
        string wanted = string.Join("|", paths);
        if (wanted == _hidHideWanted && !again)
            return;
        _hidHideWanted = wanted;
        string appPath = Environment.ProcessPath ?? "";

        _hidHideWork = _hidHideWork.ContinueWith(_ =>
        {
            _hidHide.Update(paths, appPath);
            string? error = _hidHide.LastError;
            _dispatcher.BeginInvoke(() =>
            {
                _hidHideError = error;
                SaveHidHideState();
                ShowHidHideState();
            });
        }, TaskScheduler.Default);
    }

    private string? _hidHideError;

    private void ShowHidHideState()
    {
        bool hidden = Device != null && _hidHide.IsHidden(Device.DevicePath);
        // An error only concerns this controller if it should be hidden and isn't, or if none should be.
        bool wanted = _selected.Profile.HideControllerWithHidHide && _selected.Emulation.Status == EmulationStatus.Active;
        Emulation.SetHidHideState(hidden, hidden || (!wanted && _hidHideWanted != "") ? null : _hidHideError);
    }

    private void SaveHidHideState()
    {
        var settings = AppSettings.Current;
        var hidden = _hidHide.HiddenInstances;
        if (settings.HidHideHiddenInstances.SequenceEqual(hidden) && settings.HidHideCloakSetByUs == _hidHide.CloakSetByUs)
            return;
        settings.HidHideHiddenInstances = [.. hidden];
        settings.HidHideCloakSetByUs = _hidHide.CloakSetByUs;
        settings.Save();
    }

    /// <summary>Keeps in mind which profile and calibration belong to the controller, for the next time it connects.</summary>
    private void Remember(ControllerSession session)
    {
        var settings = AppSettings.Current;
        bool changed = false;
        if (session == _selected && settings.ActiveProfile != session.HomeProfile)
        {
            settings.ActiveProfile = session.HomeProfile;
            changed = true;
        }
        if (session.Device != null)
        {
            if (!settings.Controllers.TryGetValue(session.Key, out var known))
                settings.Controllers[session.Key] = known = new KnownController();
            changed |= known.Profile != session.HomeProfile || known.GyroBias != session.GyroBias;
            known.Profile = session.HomeProfile;
            known.GyroBias = session.GyroBias;
        }
        if (changed)
            settings.Save();
    }

    private void OnProfileRenamed(string oldName, string newName)
    {
        foreach (var session in Controllers.Append(_selected).Concat(_earlier.Values).Distinct())
        {
            session.Games.ProfileRenamed(oldName, newName);
            if (session.ProfileName == oldName)
                session.ProfileName = newName;
        }
        foreach (var known in AppSettings.Current.Controllers.Values)
            if (known.Profile == oldName)
                known.Profile = newName;
        AppSettings.Current.ActiveProfile = _selected.HomeProfile;
        AppSettings.Current.Save();
    }

    public void Start()
    {
        _finder.Changed += OnDeviceListChanged;
        ConnectNew();
        if (Controllers.Count == 0)
            ShowController(); // from "searching" to "not found"
        _uiTimer.Start();

        // Ask GitHub a little later, so the start isn't slowed down.
        _dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            await Update.CheckAtStartupAsync();
        });
    }

    private void OnDeviceListChanged() =>
        _dispatcher.BeginInvoke(() =>
        {
            // Bluetooth disconnects don't always surface as a read error, so also check the device list.
            foreach (var session in Controllers.Where(s => !_finder.IsPresent(s.Device!)).ToList())
                Disconnect(session);
            ConnectNew();
        });

    /// <summary>Starts a session for every controller that isn't in use yet.</summary>
    private void ConnectNew()
    {
        foreach (var device in _finder.OpenNew())
        {
            string key = KeyFor(device);
            var settings = AppSettings.Current;
            var before = _earlier.GetValueOrDefault(key);
            settings.Controllers.TryGetValue(key, out var known);

            // A profile picked while nothing was connected was meant for this controller.
            bool chosen = _chosenWithoutController && _selected.Device == null;
            int number = Enumerable.Range(1, Controllers.Count + 1).First(n => Controllers.All(c => c.Number != n));
            var session = NewSession(device, key, number, chosen ? _selected.Games : before?.Games);
            // Up to PadPilot 1.4 there was one calibration for the one controller, a DualSense.
            session.GyroBias = known?.GyroBias
                ?? (settings.Controllers.Count == 0 && device.Kind == ControllerKind.DualSense ? settings.GyroMouse.Bias : default);
            Profiles.Start(session, chosen ? _selected.ProfileName : before?.ProfileName ?? known?.Profile);
            _chosenWithoutController = false;
            _earlier.Remove(key);

            device.Disconnected += d => _dispatcher.BeginInvoke(() =>
            {
                if (Controllers.FirstOrDefault(s => s.Device == d) is { } gone)
                {
                    Disconnect(gone);
                    ConnectNew();
                }
            });
            Controllers.Add(session);
            session.Start();
            if (_selected.Device == null)
                Select(session);
            Remember(session);
            OnControllersChanged();
        }
    }

    /// <summary>
    /// Under which name a controller is remembered: model and serial number. Some don't tell their number;
    /// those share one entry per model, and further ones connected at the same time are counted.
    /// </summary>
    private string KeyFor(IController device)
    {
        string model = $"{device.VendorId:X4}:{device.ProductId:X4}";
        string key = device.SerialNumber != null ? $"{model}:{device.SerialNumber}" : model;
        string candidate = key;
        for (int i = 2; Controllers.Any(c => c.Key == candidate); i++)
            candidate = $"{key}#{i}";
        return candidate;
    }

    private void Disconnect(ControllerSession session)
    {
        if (session == _selected)
        {
            var next = Controllers.FirstOrDefault(c => c != session);
            if (next == null)
            {
                next = NewSession(null, "", 0);
                Profiles.Start(next, session.HomeProfile);
            }
            Select(next);
        }
        Controllers.Remove(session);
        _earlier[session.Key] = session;
        session.Dispose();
        _finder.Close(session.Device!);
        OnControllersChanged();
    }

    private void OnControllersChanged()
    {
        OnPropertyChanged(nameof(HasSeveral));
        OnPropertyChanged(nameof(HasOneOrNone));
        Profiles.SessionsChanged();
        UpdateHidHide();
        UpdateModStatus();
        UpdateTexts();
    }

    /// <summary>Shows another controller; the pages then edit its profile.</summary>
    private void Select(ControllerSession session)
    {
        Profiles.SaveActive();
        _edited = false;
        Output.StopRumble();
        _selected.RumbleTest = default;
        _selected = session;
        Mouse.Bias = session.GyroBias;
        Emulation.Show(session.Emulation);
        Profiles.ShowSelected();
        ShowController();
        ShowHidHideState();
        OnPropertyChanged(nameof(SelectedController));
    }

    /// <summary>Fills in everything about the selected controller itself: names, pages, state.</summary>
    private void ShowController()
    {
        _lastState = null;
        PowerMessage = "";
        if (Device == null)
        {
            _statusKey = "Status_NotFound";
            Connection = Battery = ReportRate = "–";
            RawHex = "";
            ControllerName = "";
            State = new ControllerState();
            IsConnected = false;
            IsBluetooth = false;
            IsExperimental = false;
            HasBattery = false;
            Layout = ButtonLayout.PlayStation5; // fits the button names shown without a controller
            AdaptTo(ControllerKind.DualSense, Everything, ~Buttons.None);
            Output.LeftTrigger.Live = Output.RightTrigger.Live = -1;
            UpdateTexts();
            return;
        }

        _rateCount = Device.ReportCount;
        _rateTime = DateTime.UtcNow;
        _statusKey = Device.IsExperimental ? "Status_ConnectedExperimental" : "Status_Connected";
        ControllerName = Device.DisplayName;
        Layout = Device.Kind switch
        {
            ControllerKind.DualSense => ButtonLayout.PlayStation5,
            ControllerKind.Xbox or ControllerKind.Nintendo => ButtonLayout.OffsetSticks,
            _ => ButtonLayout.Generic,
        };
        IsBluetooth = Device.Connection == ConnectionType.Bluetooth;
        IsConnected = true;
        IsExperimental = Device.IsExperimental;
        HasBattery = false; // until its first report
        AdaptTo(Device.Kind, Device.Features, Device.AvailableButtons);
        Connection = Device.Connection == ConnectionType.Usb ? "USB" : "Bluetooth";
        UpdateTexts();
    }

    /// <summary>Button names, pages and rows that fit the controller.</summary>
    private void AdaptTo(ControllerKind kind, ControllerFeatures features, Buttons buttons)
    {
        Features = features;
        AvailableButtons = buttons;
        Mapping.SetAvailable(buttons);
        Loc.Instance.Controller = kind;
        OnPropertyChanged(nameof(CanTurnOff));
    }

    /// <summary>Rebuilds texts that are composed in code; called on connect changes and language switches.</summary>
    private void UpdateTexts()
    {
        OnPropertyChanged(nameof(LightsTitle));
        Status = _statusKey.StartsWith("Status_Connected", StringComparison.Ordinal) ? Loc.Format(_statusKey, ControllerName) : Loc.Get(_statusKey);
        if (Device != null && Device.TryGetLatest(out var state, out _))
            ShowBattery(state!);
        UpdateTrayText();
    }

    private void UpdateTrayText() =>
        TrayText = "PadTuner · " + (Controllers.Count == 0 ? Status
            : string.Join(" · ", Controllers.Select(c => $"{(HasSeveral ? c.Label : Status)} {c.BatteryText}".TrimEnd())));

    private void ShowBattery(ControllerState state)
    {
        Battery = FormatBattery(state);
        HasBattery = state.Charge != ChargeStatus.Unknown;
        // Segoe icons: Battery0–9 at E850–E859 and BatteryCharging0–9 at E85A–E863;
        // the full ones sit elsewhere (Battery10 E83F, BatteryCharging10 EA93).
        int level = Math.Clamp((int)Math.Round(state.BatteryPercent / 10.0), 0, 10);
        bool charging = state.Charge is ChargeStatus.Charging or ChargeStatus.Full;
        int glyph = (charging, level) switch
        {
            (false, 10) => 0xE83F,
            (true, 10) => 0xEA93,
            (false, _) => 0xE850 + level,
            (true, _) => 0xE85A + level,
        };
        BatteryGlyph = ((char)glyph).ToString();
    }

    private static string FormatBattery(ControllerState state) => state.Charge switch
    {
        ChargeStatus.Charging => Loc.Format("Battery_Charging", state.BatteryPercent),
        ChargeStatus.Full => Loc.Get("Battery_Full"),
        ChargeStatus.Unknown => "\u2013",
        _ => $"{state.BatteryPercent} %",
    };

    private void Tick()
    {
        if (_edited)
        {
            _edited = false;
            Profiles.Push();
            UpdateHidHide();
        }
        _selected.RumbleTest = ((byte)Output.RumbleLeft, (byte)Output.RumbleRight);
        foreach (var session in Controllers)
            session.Tick();
        if (Device == null)
            return;

        var (large, small) = _selected.GameRumble;
        Emulation.GameRumbleLarge = large / 255.0 * 100;
        Emulation.GameRumbleSmall = small / 255.0 * 100;
        bool hasState = Device.TryGetLatest(out var state, out var raw);

        bool refreshView = IsUiVisible || DateTime.UtcNow - _lastHiddenRefresh >= TimeSpan.FromMilliseconds(500);
        if (refreshView && hasState && !ReferenceEquals(state, _lastState))
        {
            _lastHiddenRefresh = DateTime.UtcNow;
            _lastState = state;
            State = state!;
            Deadzones.Update(state!);
            ShowBattery(state!);
            Output.LeftTrigger.Live = state!.L2;
            Output.RightTrigger.Live = state.R2;
            RawHex = Convert.ToHexString(raw.AsSpan(0, Math.Min(raw.Length, 48)));
        }

        var now = DateTime.UtcNow;
        if (now - _rateTime >= TimeSpan.FromSeconds(1))
        {
            long count = Device.ReportCount;
            ReportRate = Loc.Format("Report_Rate", ((count - _rateCount) / (now - _rateTime).TotalSeconds).ToString("0"));
            UpdateModStatus();
            UpdateTrayText();
            _rateCount = count;
            _rateTime = now;
        }
    }

    public void Dispose()
    {
        // Save the profile first, while emulation and everything else still show the user's settings
        // (shutting the emulation down switches its mode to Off).
        Profiles.SaveActive();
        _uiTimer.Stop();
        _finder.Changed -= OnDeviceListChanged;
        foreach (var session in Controllers)
            session.Dispose();
        _finder.Dispose();

        // Never leave the controller hidden after PadTuner is gone.
        _hidHideWork.Wait(TimeSpan.FromSeconds(10));
        _hidHide.Release();
        AppSettings.Current.HidHideHiddenInstances = [.. _hidHide.HiddenInstances];
        AppSettings.Current.HidHideCloakSetByUs = _hidHide.CloakSetByUs;
        _modUdp.Dispose();
        _modFile.Dispose();
        Deadzones.SaveTo(AppSettings.Current);
        Mouse.SaveTo(AppSettings.Current);
        Emulation.SaveTo(AppSettings.Current);
        AppSettings.Current.Save();
    }
}
