using System.IO;

namespace PadTuner.App.Tests;

/// <summary>First start after PadPilot became PadTuner.</summary>
public sealed class RenameTests : IDisposable
{
    private readonly string _path = AppFolder.Path, _oldPath = AppFolder.OldPath;
    private readonly string _dir = Directory.CreateTempSubdirectory("padtuner-rename-").FullName;

    public RenameTests()
    {
        AppFolder.Path = Path.Combine(_dir, "PadTuner");
        AppFolder.OldPath = Path.Combine(_dir, "PadPilot");
    }

    public void Dispose()
    {
        (AppFolder.Path, AppFolder.OldPath) = (_path, _oldPath);
        Directory.Delete(_dir, recursive: true);
    }

    private void WriteOld(string settings)
    {
        Directory.CreateDirectory(Path.Combine(AppFolder.OldPath, "profiles"));
        File.WriteAllText(Path.Combine(AppFolder.OldPath, "settings.json"), settings);
        File.WriteAllText(Path.Combine(AppFolder.OldPath, "profiles", "Shooter.json"), "{}");
    }

    [Fact]
    public void SettingsAndProfilesAreCopiedAndTheOldOnesStay()
    {
        WriteOld("""{ "Language": "de", "ActiveProfile": "Shooter" }""");
        Assert.True(AppFolder.TakeOver());
        Assert.Contains("Shooter", File.ReadAllText(Path.Combine(AppFolder.Path, "settings.json")));
        Assert.True(File.Exists(Path.Combine(AppFolder.Path, "profiles", "Shooter.json")));
        Assert.True(File.Exists(Path.Combine(AppFolder.OldPath, "settings.json")));
        Assert.True(File.Exists(Path.Combine(AppFolder.OldPath, "profiles", "Shooter.json")));
    }

    [Fact]
    public void HappensOnlyOnce()
    {
        WriteOld("""{ "ActiveProfile": "Shooter" }""");
        Assert.True(AppFolder.TakeOver());
        File.WriteAllText(Path.Combine(AppFolder.Path, "settings.json"), """{ "ActiveProfile": "Racing" }""");
        Assert.False(AppFolder.TakeOver());
        Assert.Contains("Racing", File.ReadAllText(Path.Combine(AppFolder.Path, "settings.json")));
    }

    [Fact]
    public void AnInterruptedCopyIsRepeated()
    {
        WriteOld("{}");
        Directory.CreateDirectory(Path.Combine(AppFolder.Path, "profiles"));
        File.WriteAllText(Path.Combine(AppFolder.Path, "profiles", "Shooter.json"), "half");
        Assert.True(AppFolder.TakeOver());
        Assert.Equal("{}", File.ReadAllText(Path.Combine(AppFolder.Path, "profiles", "Shooter.json")));
    }

    [Fact]
    public void NothingHappensWithoutPadPilot()
    {
        Assert.False(AppFolder.TakeOver());
        Assert.False(Directory.Exists(AppFolder.Path));
    }
}
