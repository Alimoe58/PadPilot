using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PadTuner.Core;
using PadTuner.Core.Emulation;
using PadTuner.Core.Mapping;
using PadTuner.Core.Mouse;

namespace PadTuner.App;

/// <summary>One adaptive trigger as set on the Outputs tab.</summary>
public sealed record TriggerProfile
{
    public TriggerMode Mode { get; init; }
    public int Start { get; init; } = 2;
    public int End { get; init; } = 6;
    public int Strength { get; init; } = 5;

    /// <summary>End strength (slope), snap force (bow) or the weaker pulse (machine).</summary>
    public int Strength2 { get; init; } = 8;
    public int Frequency { get; init; } = 20;

    /// <summary>Machine mode: tenths of a second per strength.</summary>
    public int Period { get; init; } = 4;

    private const int GallopFirstFoot = 2, GallopSecondFoot = 5;

    public TriggerEffect ToEffect() => Mode switch
    {
        TriggerMode.Resistance => TriggerEffect.Resistance(Start, Strength),
        TriggerMode.Section => TriggerEffect.Section(Start, End, Strength),
        TriggerMode.Weapon => TriggerEffect.Weapon(Start, End, Strength),
        TriggerMode.Vibration => TriggerEffect.Vibration(Start, Strength, Frequency),
        TriggerMode.Slope => TriggerEffect.Slope(Start, End, Strength, Strength2),
        TriggerMode.Bow => TriggerEffect.Bow(Start, End, Strength, Strength2),
        TriggerMode.Galloping => TriggerEffect.Galloping(Start, End, GallopFirstFoot, GallopSecondFoot, Frequency),
        TriggerMode.Machine => TriggerEffect.Machine(Start, End, Strength, Strength2, Frequency, Period),
        _ => TriggerEffect.Off,
    };
}

/// <summary>Everything on the Outputs tab except the rumble test sliders.</summary>
public sealed record OutputProfile
{
    public string Lightbar { get; init; } = "#3B82F6";
    public bool[] PlayerLeds { get; init; } = [false, false, true, false, false];
    public LedBrightness LedBrightness { get; init; } = LedBrightness.High;
    public MicLed MicLed { get; init; } = MicLed.Off;
    public TriggerProfile LeftTrigger { get; init; } = new();
    public TriggerProfile RightTrigger { get; init; } = new();

    public LightbarEffect LightbarEffect { get; init; }

    /// <summary>Speed of breathing and rainbow, 1–10.</summary>
    public int EffectSpeed { get; init; } = 5;

    /// <summary>Written for PadPilot 1.2, which only knew this switch; <see cref="LightbarEffect"/> wins when set.</summary>
    public bool LightbarShowsBattery { get; init; }

    /// <summary>The effect in use; profiles from PadPilot 1.2 only have the battery switch.</summary>
    public LightbarEffect Effect() =>
        LightbarEffect != LightbarEffect.Static ? LightbarEffect
        : LightbarShowsBattery ? LightbarEffect.Battery : LightbarEffect.Static;

    /// <summary>What the controller gets, without the effect, rumble and anything mods add.</summary>
    public OutputState ToState()
    {
        if (!TryParseColor(Lightbar, out int rgb))
            TryParseColor(new OutputProfile().Lightbar, out rgb);
        var leds = PadTuner.Core.PlayerLeds.None;
        for (int i = 0; i < Math.Min(PlayerLeds.Length, 5); i++)
            if (PlayerLeds[i])
                leds |= (PadTuner.Core.PlayerLeds)((int)PadTuner.Core.PlayerLeds.Led1 << i);

        return new OutputState
        {
            LightbarRed = (byte)(rgb >> 16),
            LightbarGreen = (byte)(rgb >> 8),
            LightbarBlue = (byte)rgb,
            PlayerLeds = leds,
            PlayerLedBrightness = LedBrightness,
            MicLed = MicLed,
            LeftTrigger = LeftTrigger.ToEffect(),
            RightTrigger = RightTrigger.ToEffect(),
        };
    }

    /// <summary>"#RRGGBB" or "RRGGBB".</summary>
    public static bool TryParseColor(string? text, out int rgb)
    {
        string s = (text ?? "").Trim().TrimStart('#');
        rgb = 0;
        return s.Length == 6 && int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out rgb);
    }
}

/// <summary>
/// A named set of controller settings. Device-specific values (gyro calibration) and app options
/// (language, window, mods) are not part of a profile.
/// </summary>
public sealed record Profile
{
    public int Version { get; init; } = 1;
    public OutputProfile Outputs { get; init; } = new();

    public DeadzoneSettings LeftStick { get; init; } = new();
    public DeadzoneSettings RightStick { get; init; } = new();
    public DeadzoneSettings L2 { get; init; } = new() { Inner = 0 };
    public DeadzoneSettings R2 { get; init; } = new() { Inner = 0 };

    public EmulationMode EmulationMode { get; init; }
    public bool HideControllerWithHidHide { get; init; } = true;
    public bool RumblePassthrough { get; init; } = true;

    public TouchpadMouseSettings TouchpadMouse { get; init; } = new();
    public GyroMouseSettings GyroMouse { get; init; } = new();

    public MappingSettings Mapping { get; init; } = new();

    /// <summary>Games (file names like "game.exe") that switch to this profile when they are in the foreground.</summary>
    public string[] Games { get; init; } = [];
}

/// <summary>Profiles as one JSON file each in %AppData%\PadTuner\profiles.</summary>
public static class ProfileStore
{
    public static string Folder => Path.Combine(AppFolder.Path, "profiles");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static IReadOnlyList<string> Names()
    {
        if (!Directory.Exists(Folder))
            return [];
        return Directory.GetFiles(Folder, "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static bool Exists(string name) => File.Exists(PathOf(name));

    public static Profile? Load(string name)
    {
        try
        {
            return JsonSerializer.Deserialize<Profile>(File.ReadAllText(PathOf(name)), Json);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    public static void Save(string name, Profile profile)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(PathOf(name), JsonSerializer.Serialize(profile, Json));
    }

    /// <summary>Writes a profile to a file of the user's choice, for sharing.</summary>
    public static void Export(string path, Profile profile) => File.WriteAllText(path, JsonSerializer.Serialize(profile, Json));

    /// <summary>
    /// Reads a profile someone shared. Returns null if the file isn't a PadTuner profile; values that
    /// make no sense (missing parts, impossible keys, extreme speeds, odd game names) are cleaned up.
    /// </summary>
    public static Profile? ReadShared(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 1_000_000)
                return null;
            string text = File.ReadAllText(path);
            using (var doc = JsonDocument.Parse(text))
            {
                // Any JSON object would deserialize into default settings; require at least one part of a profile.
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !(doc.RootElement.TryGetProperty("Outputs", out _) || doc.RootElement.TryGetProperty("Mapping", out _)))
                    return null;
            }
            return JsonSerializer.Deserialize<Profile>(text, Json) is Profile p ? Sanitize(p) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>"Name", or "Name (2)", "Name (3)" … if that is taken.</summary>
    public static string UniqueName(string name, IEnumerable<string> taken)
    {
        var used = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        string candidate = name;
        for (int i = 2; used.Contains(candidate); i++)
            candidate = $"{name} ({i})";
        return candidate;
    }

    private static Profile Sanitize(Profile p)
    {
        var outputs = p.Outputs ?? new OutputProfile();
        var touch = p.TouchpadMouse ?? new TouchpadMouseSettings();
        var gyro = p.GyroMouse ?? new GyroMouseSettings();
        return p with
        {
            Outputs = outputs with
            {
                Lightbar = outputs.Lightbar ?? "#3B82F6",
                LedBrightness = Enum.IsDefined(outputs.LedBrightness) ? outputs.LedBrightness : LedBrightness.High,
                MicLed = Enum.IsDefined(outputs.MicLed) ? outputs.MicLed : MicLed.Off,
                LightbarEffect = Enum.IsDefined(outputs.LightbarEffect) ? outputs.LightbarEffect : LightbarEffect.Static,
                EffectSpeed = Math.Clamp(outputs.EffectSpeed, 1, 10),
                PlayerLeds = outputs.PlayerLeds ?? [],
                LeftTrigger = outputs.LeftTrigger ?? new TriggerProfile(),
                RightTrigger = outputs.RightTrigger ?? new TriggerProfile(),
            },
            LeftStick = p.LeftStick ?? new DeadzoneSettings(),
            RightStick = p.RightStick ?? new DeadzoneSettings(),
            L2 = p.L2 ?? new DeadzoneSettings { Inner = 0 },
            R2 = p.R2 ?? new DeadzoneSettings { Inner = 0 },
            EmulationMode = Enum.IsDefined(p.EmulationMode) ? p.EmulationMode : EmulationMode.Off,
            TouchpadMouse = touch with
            {
                Sensitivity = Limit(touch.Sensitivity, 0.02, 2),
                Acceleration = Limit(touch.Acceleration, 0, 1),
                ScrollSpeed = Limit(touch.ScrollSpeed, 0.04, 4),
            },
            GyroMouse = gyro with { PixelsPerDegree = Limit(gyro.PixelsPerDegree, 0.2, 20), Bias = default },
            Mapping = (p.Mapping ?? new MappingSettings()).Sanitized(),
            Games = (p.Games ?? [])
                .Where(g => g != null && g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            && g.Length <= 260 && g.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
        };
    }

    private static double Limit(double value, double min, double max) => double.IsFinite(value) ? Math.Clamp(value, min, max) : min;

    public static void Delete(string name) => File.Delete(PathOf(name));

    public static void Rename(string oldName, string newName) => File.Move(PathOf(oldName), PathOf(newName));

    /// <summary>Turns user input into a usable file name, or null if nothing usable is left.</summary>
    public static string? CleanName(string? input)
    {
        if (input == null)
            return null;
        var invalid = Path.GetInvalidFileNameChars();
        string name = new string(input.Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimEnd('.');
        return name.Length == 0 ? null : name.Length > 40 ? name[..40] : name;
    }

    private static string PathOf(string name) => Path.Combine(Folder, name + ".json");
}
