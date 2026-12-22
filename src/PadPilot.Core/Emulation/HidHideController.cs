using System.Diagnostics;
using System.Text.Json;

namespace PadPilot.Core.Emulation;

/// <summary>
/// Hides real controllers from games through the HidHide driver (via its official command line tool),
/// so games only see the virtual ones. PadPilot registers itself as allowed first, otherwise it
/// would lose the controllers too. Everything it changes is undone by <see cref="Release"/>.
/// </summary>
public sealed class HidHideController
{
    public static string CliPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Nefarius Software Solutions", "HidHide", "x64", "HidHideCLI.exe");

    private readonly object _lock = new();
    private readonly Func<string[], string> _run;

    // Hidden by PadPilot: device instance path → HID device path ("" if it was hidden in an earlier run).
    private readonly Dictionary<string, string> _hidden = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="hiddenInstances">Devices PadPilot hid in an earlier run that may not have been released (crash).</param>
    /// <param name="cloakSetByUs">Whether that earlier run switched hiding on.</param>
    /// <param name="run">Runs the command line tool and returns its output; only replaced in tests.</param>
    public HidHideController(IEnumerable<string>? hiddenInstances = null, bool cloakSetByUs = false, Func<string[], string>? run = null)
    {
        foreach (string instance in hiddenInstances ?? [])
            _hidden[instance] = "";
        CloakSetByUs = cloakSetByUs;
        _run = run ?? Run;
    }

    public static bool IsInstalled => File.Exists(CliPath);

    /// <summary>Device instance paths currently hidden by PadPilot.</summary>
    public IReadOnlyList<string> HiddenInstances
    {
        get
        {
            lock (_lock)
                return [.. _hidden.Keys];
        }
    }

    /// <summary>True if PadPilot switched HidHide's hiding on (and should switch it off again).</summary>
    public bool CloakSetByUs { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Whether PadPilot hides the controller with this HID device path.</summary>
    public bool IsHidden(string devicePath)
    {
        lock (_lock)
            return _hidden.ContainsValue(devicePath);
    }

    /// <summary>
    /// Hides exactly the controllers with these HID device paths from every app except <paramref name="allowedApp"/>;
    /// others hidden before are given back. With none left, HidHide's previous on/off state is restored.
    /// </summary>
    /// <returns>False if something didn't work, see <see cref="LastError"/>; the rest is done anyway.</returns>
    public bool Update(IReadOnlyCollection<string> devicePaths, string allowedApp)
    {
        lock (_lock)
        {
            LastError = null;
            try
            {
                foreach (string instance in _hidden.Where(h => !devicePaths.Contains(h.Value)).Select(h => h.Key).ToList())
                {
                    _run(["--dev-unhide", instance]);
                    _hidden.Remove(instance);
                }

                var missing = devicePaths.Where(p => !_hidden.ContainsValue(p)).ToList();
                if (missing.Count > 0)
                    HideLocked(missing, allowedApp);

                // Only switch hiding off if we switched it on and nothing else (set up by the user) is hidden.
                if (_hidden.Count == 0 && CloakSetByUs)
                {
                    if (!_run(["--dev-list"]).Contains("--dev-hide", StringComparison.Ordinal))
                        _run(["--cloak-off"]);
                    CloakSetByUs = false;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception)
            {
                LastError = ex.Message;
            }
            return LastError == null;
        }
    }

    /// <summary>Gives all controllers back to all apps and restores HidHide's previous on/off state.</summary>
    public bool Release() => Update([], "");

    private void HideLocked(List<string> devicePaths, string allowedApp)
    {
        var instances = FindInstancePaths();
        bool prepared = false;
        foreach (string path in devicePaths)
        {
            if (!instances.TryGetValue(path, out string? instance))
            {
                LastError = "Controller not found in HidHide's device list.";
                continue;
            }
            bool cloakOn = prepared || _run(["--cloak-state"]).Trim() == "--cloak-on";
            // Register first, then hide: PadPilot must never lose access to its own controllers.
            _run(["--app-reg", allowedApp, "--dev-hide", instance, "--cloak-on"]);
            _hidden[instance] = path;
            CloakSetByUs |= !cloakOn;
            prepared = true;
        }
    }

    /// <summary>Maps HidSharp's device paths (symbolic links) to the device instance paths HidHide works with.</summary>
    private Dictionary<string, string> FindInstancePaths()
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(_run(["--dev-all"]).Trim());
        foreach (var group in doc.RootElement.EnumerateArray())
            foreach (var device in group.GetProperty("devices").EnumerateArray())
                if (device.GetProperty("symbolicLink").GetString() is string link && device.GetProperty("deviceInstancePath").GetString() is string instance)
                    found[link] = instance;
        return found;
    }

    private static string Run(string[] args)
    {
        var info = new ProcessStartInfo(CliPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info) ?? throw new InvalidOperationException("HidHideCLI could not be started.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(10_000))
        {
            process.Kill();
            throw new InvalidOperationException("HidHideCLI did not respond.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"HidHideCLI failed ({process.ExitCode}): {error.Trim()}");
        return output;
    }
}
