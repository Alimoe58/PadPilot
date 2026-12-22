using System.IO;

namespace PadTuner.App;

/// <summary>Where settings, profiles and the crash log are kept.</summary>
public static class AppFolder
{
    /// <summary>%AppData%\PadTuner. Only tests point it somewhere else, before anything is read.</summary>
    public static string Path { get; set; } = InAppData("PadTuner");

    /// <summary>%AppData%\PadPilot: the app's name before 2.0. Only read, never changed.</summary>
    public static string OldPath { get; set; } = InAppData("PadPilot");

    /// <summary>
    /// First start under the new name: copies settings and profiles of PadPilot. Returns true if there
    /// were any. The old folder stays as it is, so going back to an older version loses nothing.
    /// </summary>
    public static bool TakeOver()
    {
        string settings = System.IO.Path.Combine(Path, "settings.json");
        string oldSettings = System.IO.Path.Combine(OldPath, "settings.json");
        if (File.Exists(settings) || !File.Exists(oldSettings))
            return false;

        string profiles = System.IO.Path.Combine(Path, "profiles");
        string oldProfiles = System.IO.Path.Combine(OldPath, "profiles");
        Directory.CreateDirectory(profiles);
        if (Directory.Exists(oldProfiles))
        {
            foreach (string file in Directory.GetFiles(oldProfiles, "*.json"))
                File.Copy(file, System.IO.Path.Combine(profiles, System.IO.Path.GetFileName(file)), overwrite: true);
        }
        // Last, because its presence means "done": if copying is interrupted, the next start repeats it.
        File.Copy(oldSettings, settings);
        return true;
    }

    private static string InAppData(string name) => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name);
}
