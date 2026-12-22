using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PadTuner.Core;

namespace PadTuner.App;

/// <summary>What PadTuner remembers about one controller.</summary>
public sealed class KnownController
{
    /// <summary>Name of the profile it gets when it connects.</summary>
    public string? Profile { get; set; }

    /// <summary>Resting value of its gyro, from the calibration.</summary>
    public Vector3S GyroBias { get; set; }
}

/// <summary>Small per-user settings file in %AppData%\PadTuner\settings.json.</summary>
public sealed class AppSettings
{
    private static string FilePath => Path.Combine(AppFolder.Path, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Current { get; private set; } = Load();

    /// <summary>
    /// First start under the new name: takes over PadPilot's settings and profiles (see <see cref="AppFolder.TakeOver"/>).
    /// Must run before anything holds on to <see cref="Current"/>.
    /// </summary>
    public static bool TakeOverFromPadPilot()
    {
        if (!AppFolder.TakeOver())
            return false;
        Current = Load();
        // Mods that write to the text file know the old folder; keep reading it there.
        if (Current.ModFileEnabled && Current.ModFilePath == null)
        {
            Current.ModFilePath = Path.Combine(AppFolder.OldPath, "mod-commands.json");
            Current.Save();
        }
        return true;
    }

    /// <summary>"de" or "en"; null means English (the default).</summary>
    public string? Language { get; set; }

    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; }
    public bool StartMinimized { get; set; }

    /// <summary>Name of the profile last used (see ProfileStore); new controllers start with it.</summary>
    public string? ActiveProfile { get; set; }

    /// <summary>Controllers by serial number, or by model for those that don't tell theirs.</summary>
    public Dictionary<string, KnownController> Controllers { get; set; } = [];

    /// <summary>Switch to a game's profile while it runs (see Profile.Games).</summary>
    public bool AutoSwitchProfiles { get; set; } = true;

    /// <summary>Gyro and accelerometer switched off in the controller.</summary>
    public bool GyroDisabled { get; set; }

    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Version the user chose to skip ("1.2.0"); not offered again at startup.</summary>
    public string? SkippedUpdate { get; set; }

    public bool LowBatteryWarning { get; set; } = true;
    public int LowBatteryLevel { get; set; } = 20;
    public bool LowBatteryBlink { get; set; } = true;

    /// <summary>Turn a Bluetooth controller off after this long without input.</summary>
    public PadTuner.Core.Power.IdleTimeout IdleTurnOff { get; set; } = PadTuner.Core.Power.IdleTimeout.Never;

    public PadTuner.Core.Emulation.EmulationMode EmulationMode { get; set; } = PadTuner.Core.Emulation.EmulationMode.Off;
    public bool RumblePassthrough { get; set; } = true;

    /// <summary>Hide the real DualSense via HidHide while the emulation is active.</summary>
    public bool HideControllerWithHidHide { get; set; } = true;

    // What PadTuner changed in HidHide, so a crash can be undone on the next start.
    public List<string> HidHideHiddenInstances { get; set; } = [];

    /// <summary>Only read: PadPilot up to 1.4 could hide one controller.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HidHideHiddenInstance { get; set; }
    public bool HidHideCloakSetByUs { get; set; }

    public bool ModUdpEnabled { get; set; } = true;
    public int ModUdpPort { get; set; } = PadTuner.Core.Mods.UdpModServer.DefaultPort;
    public bool ModFileEnabled { get; set; }

    /// <summary>File for the text-file method; null means the default next to the settings.</summary>
    public string? ModFilePath { get; set; }

    public static string DefaultModFilePath => Path.Combine(Path.GetDirectoryName(FilePath)!, "mod-commands.json");

    public PadTuner.Core.Mouse.TouchpadMouseSettings TouchpadMouse { get; set; } = new();
    public PadTuner.Core.Mouse.GyroMouseSettings GyroMouse { get; set; } = new();

    public DeadzoneSettings LeftStick { get; set; } = new();
    public DeadzoneSettings RightStick { get; set; } = new();
    public DeadzoneSettings L2 { get; set; } = new() { Inner = 0 };
    public DeadzoneSettings R2 { get; set; } = new() { Inner = 0 };

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (IOException)
        {
            // Settings are a convenience; the app works without them.
        }
    }

    /// <summary>Reads a settings file's text, also of older versions.</summary>
    public static AppSettings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        settings.Controllers ??= [];
        settings.HidHideHiddenInstances ??= [];
        if (settings.HidHideHiddenInstance is string old)
        {
            settings.HidHideHiddenInstances.Add(old);
            settings.HidHideHiddenInstance = null;
        }
        return settings;
    }

    private static AppSettings Load()
    {
        try
        {
            // Before PadPilot's settings are taken over they are already read, e.g. for the language.
            foreach (string file in new[] { FilePath, Path.Combine(AppFolder.OldPath, "settings.json") })
            {
                if (File.Exists(file))
                    return Parse(File.ReadAllText(file));
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }
        return new AppSettings();
    }
}
