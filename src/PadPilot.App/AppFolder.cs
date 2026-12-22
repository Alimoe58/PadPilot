namespace PadPilot.App;

/// <summary>Where settings, profiles and the crash log are kept.</summary>
public static class AppFolder
{
    /// <summary>%AppData%\PadPilot. Only tests point it somewhere else, before anything is read.</summary>
    public static string Path { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PadPilot");
}
