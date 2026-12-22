using PadPilot.Core.Emulation;

namespace PadPilot.App;

/// <summary>The "Emulation" tab: virtual controller mode, status, game rumble and hiding the real controller (HidHide).</summary>
public sealed class EmulationViewModel : ObservableObject
{
    private EmulationService? _service;
    private EmulationMode _mode;
    private bool _rumblePassthrough;
    private bool _hideController;
    private string _statusText = "";
    private EmulationStatus _status;
    private double _gameRumbleLarge;
    private double _gameRumbleSmall;

    public EmulationViewModel(AppSettings settings)
    {
        _mode = settings.EmulationMode;
        _rumblePassthrough = settings.RumblePassthrough;
        _hideController = settings.HideControllerWithHidHide;
        if (_mode != EmulationMode.Off)
            _lastMode = _mode;
        CheckDrivers();
        Loc.Instance.PropertyChanged += (_, _) =>
        {
            UpdateStatus();
            UpdateHidHideText();
            OnPropertyChanged(nameof(ViGEmText));
            OnPropertyChanged(nameof(HidHideDriverText));
        };
        UpdateStatus();
        UpdateHidHideText();

        RefreshSteam();
        _steamTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(5),
            System.Windows.Threading.DispatcherPriority.Background, (_, _) => RefreshSteam(),
            System.Windows.Threading.Dispatcher.CurrentDispatcher);
        _steamTimer.Start();
    }

    /// <summary>Raised when the user changed something that belongs to the profile.</summary>
    public event Action? Changed;

    /// <summary>Raised when a missing driver may be there now, so every controller should try again.</summary>
    public event Action? DriversChecked;

    /// <summary>Shows the state of one controller's emulation from now on.</summary>
    public void Show(EmulationService service)
    {
        _service = service;
        UpdateStatus();
    }

    public void SaveTo(AppSettings settings)
    {
        settings.EmulationMode = Mode;
        settings.RumblePassthrough = RumblePassthrough;
        settings.HideControllerWithHidHide = HideController;
    }

    private readonly System.Windows.Threading.DispatcherTimer _steamTimer;
    private bool _steamRunning;

    /// <summary>
    /// Steam is running. With "PlayStation Controller Support" (Steam Input) on, Steam reads the DualSense
    /// or the virtual controller itself, and games can see inputs twice – the Emulation tab explains how to avoid that.
    /// </summary>
    public bool SteamRunning { get => _steamRunning; private set => Set(ref _steamRunning, value); }

    private void RefreshSteam() => SteamRunning = PadPilot.Core.Games.RunningApps.IsRunning("steam.exe");

    private EmulationMode _lastMode = EmulationMode.Xbox360;

    /// <summary>Quick switch on the overview: on brings back the last virtual controller (Xbox 360 the first time).</summary>
    public bool IsOn
    {
        get => Mode != EmulationMode.Off;
        set => Mode = value ? _lastMode : EmulationMode.Off;
    }

    public static IReadOnlyList<EmulationMode> Modes { get; } = Enum.GetValues<EmulationMode>();

    public EmulationMode Mode
    {
        get => _mode;
        set
        {
            if (value == _mode)
            {
                if (_status == EmulationStatus.Error)
                    _service?.Retry();
                return;
            }
            if (value != EmulationMode.Off)
                _lastMode = value;
            _mode = value;
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(IsOn));
            Changed?.Invoke();
        }
    }

    public bool RumblePassthrough
    {
        get => _rumblePassthrough;
        set
        {
            if (Set(ref _rumblePassthrough, value))
                Changed?.Invoke();
        }
    }

    public EmulationStatus Status { get => _status; private set => Set(ref _status, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public bool IsActive => Status == EmulationStatus.Active;
    public bool HasProblem => Status is EmulationStatus.DriverMissing or EmulationStatus.Error;

    /// <summary>Last rumble requested by a game, in percent (shown as bars).</summary>
    public double GameRumbleLarge { get => _gameRumbleLarge; set => Set(ref _gameRumbleLarge, value); }
    public double GameRumbleSmall { get => _gameRumbleSmall; set => Set(ref _gameRumbleSmall, value); }

    // Drivers: ViGEmBus is required for emulation, HidHide is optional.
    private DriverInfo _vigem = null!;
    private DriverInfo _hidHide = null!;
    private bool _bannerDismissed;

    public DriverInfo ViGEm => _vigem;
    public DriverInfo HidHideDriver => _hidHide;
    public bool ViGEmInstalled => _vigem.Installed;
    public bool ViGEmMissing => !_vigem.Installed;

    /// <summary>HidHide usable: driver installed and its command line tool found.</summary>
    public bool HidHideInstalled => _hidHide.Installed && HidHideController.IsInstalled;
    public bool HidHideMissing => !HidHideInstalled;

    public string ViGEmText => _vigem.Installed
        ? Loc.Format("Driver_Installed", _vigem.Version ?? "?")
        : Loc.Get("Driver_ViGEmMissing");

    public string HidHideDriverText => HidHideInstalled
        ? Loc.Format("Driver_Installed", _hidHide.Version ?? "?")
        : Loc.Get("Driver_HidHideMissing");

    /// <summary>The banner under the status bar: shown at startup when ViGEmBus is missing, until dismissed.</summary>
    public bool ShowDriverBanner => ViGEmMissing && !_bannerDismissed;

    /// <summary>Reads the driver state again, e.g. after the user installed one.</summary>
    public void CheckDrivers()
    {
        _vigem = DriverCheck.ViGEmBus();
        _hidHide = DriverCheck.HidHide();
        OnPropertyChanged(string.Empty); // refresh every binding
        // A driver installed while PadPilot runs: let the emulation try again.
        if (_vigem.Installed)
            DriversChecked?.Invoke();
    }

    public void DismissBanner()
    {
        _bannerDismissed = true;
        OnPropertyChanged(nameof(ShowDriverBanner));
    }

    public void InstallViGEm() => DriverCheck.Install(_vigem);
    public void InstallHidHide() => DriverCheck.Install(_hidHide);
    public void OpenViGEmPage() => DriverCheck.OpenDownloadPage(_vigem);
    public void OpenHidHidePage() => DriverCheck.OpenDownloadPage(_hidHide);

    private string _hidHideStatusText = "";
    private bool _hidHideHidden;

    public bool HideController
    {
        get => _hideController;
        set
        {
            if (Set(ref _hideController, value))
                Changed?.Invoke();
        }
    }

    public string HidHideStatusText { get => _hidHideStatusText; private set => Set(ref _hidHideStatusText, value); }
    public bool HidHideHidden { get => _hidHideHidden; private set => Set(ref _hidHideHidden, value); }

    private string? _hidHideError;

    /// <summary>Called on the UI thread after PadPilot hid or released the controller.</summary>
    public void SetHidHideState(bool hidden, string? error)
    {
        HidHideHidden = hidden;
        _hidHideError = error;
        UpdateHidHideText();
    }

    private void UpdateHidHideText() =>
        HidHideStatusText = _hidHideError != null
            ? Loc.Format("HidHideState_Error", _hidHideError)
            : Loc.Get(HidHideHidden ? "HidHideState_Hidden" : "HidHideState_Visible");

    /// <summary>Called on the UI thread when the service reports a change.</summary>
    public void UpdateStatus()
    {
        Status = _service?.Status ?? EmulationStatus.Off;
        StatusText = Status == EmulationStatus.Error
            ? Loc.Format("EmulationStatus_Error", _service?.ErrorMessage ?? "")
            : Loc.Get($"EmulationStatus_{Status}");
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(HasProblem));
    }
}
