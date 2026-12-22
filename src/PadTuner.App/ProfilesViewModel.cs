using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using PadTuner.Core.Games;

namespace PadTuner.App;

/// <summary>What the profiles work with: the connected controllers and the pages that edit a profile.</summary>
public interface IProfileHost
{
    /// <summary>The controllers in use; without one, the session that stands in for it.</summary>
    IReadOnlyList<ControllerSession> Sessions { get; }

    /// <summary>The one whose profile is shown and edited.</summary>
    ControllerSession Selected { get; }

    /// <summary>The settings on the pages as a profile (without linked games).</summary>
    Profile Capture();

    /// <summary>Fills the pages from a profile.</summary>
    void Show(Profile profile);
}

/// <summary>
/// Named profiles. Every controller uses one; several can share it. The pages edit the profile of the
/// selected controller ("active"). Changes reach all controllers with that profile right away and are written
/// to its file when switching profiles or controllers and when PadTuner closes. Profiles can be linked
/// to games; all controllers then switch while the game runs.
/// </summary>
public sealed class ProfilesViewModel : ObservableObject
{
    public const string DefaultName = "Standard";

    private readonly IProfileHost _host;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _gameTimer;
    private Dictionary<string, string> _links = new(StringComparer.OrdinalIgnoreCase);
    private string _newName = "";
    private string _message = "";
    private string _gameMessage = "";
    private string _gameStatus = "";
    private IReadOnlyList<RunningApp> _runningApps = [];
    private RunningApp? _selectedApp;

    /// <summary>Raised when the list or the active profile changed (e.g. to update the tray menu).</summary>
    public event Action? ProfilesChanged;

    /// <summary>A profile got another name (old, new), so everything that remembers it can follow.</summary>
    public event Action<string, string>? Renamed;

    /// <summary>A controller now uses another profile; true if the user chose it, false if a game did.</summary>
    public event Action<ControllerSession, bool>? Assigned;

    public ProfilesViewModel(IProfileHost host, AppSettings settings)
    {
        _host = host;
        _settings = settings;

        // First start with profiles: the current settings become the "Standard" profile.
        if (ProfileStore.Names().Count == 0)
            ProfileStore.Save(DefaultName, host.Capture());

        Names = new ObservableCollection<string>(ProfileStore.Names());
        string active = settings.ActiveProfile is string saved && Names.Contains(saved) ? saved : Names[0];
        host.Selected.ProfileName = active;
        host.Selected.Use(ProfileStore.Load(active) ?? host.Capture());
        ShowSelected();
        RebuildLinks();

        _gameTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => CheckGames(), Dispatcher.CurrentDispatcher);
        _gameTimer.Start();
    }

    public ObservableCollection<string> Names { get; }

    /// <summary>Games linked to the active profile.</summary>
    public ObservableCollection<string> Games { get; } = [];

    public string Active
    {
        get => _host.Selected.ProfileName;
        set => Switch(value);
    }

    /// <summary>Tells when other controllers use the active profile too, since changes then apply to them as well.</summary>
    public string SharedText
    {
        get
        {
            var others = _host.Sessions.Where(s => s != _host.Selected && s.ProfileName == Active).Select(s => s.Label).ToList();
            return others.Count == 0 ? "" : Loc.Format("Profiles_Shared", string.Join(", ", others));
        }
    }
    public bool IsShared => SharedText != "";

    public string NewName { get => _newName; set => Set(ref _newName, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string GameMessage { get => _gameMessage; private set => Set(ref _gameMessage, value); }

    /// <summary>Which game currently decides the profile, shown under the game list.</summary>
    public string GameStatus { get => _gameStatus; private set => Set(ref _gameStatus, value); }

    public bool AutoSwitch
    {
        get => _settings.AutoSwitchProfiles;
        set
        {
            if (_settings.AutoSwitchProfiles == value) return;
            _settings.AutoSwitchProfiles = value;
            _settings.Save();
            OnPropertyChanged(nameof(AutoSwitch));
            UpdateGameStatus();
        }
    }

    /// <summary>Programs with a window, offered for linking; refreshed when the list is opened.</summary>
    public IReadOnlyList<RunningApp> RunningApps { get => _runningApps; private set => Set(ref _runningApps, value); }
    public RunningApp? SelectedApp { get => _selectedApp; set => Set(ref _selectedApp, value); }

    /// <summary>Switch chosen by the user for the selected controller (window or tray menu).</summary>
    public void Switch(string? name) => Switch(_host.Selected, name);

    /// <summary>Switch chosen by the user for one controller, e.g. with one of its buttons.</summary>
    public void Switch(ControllerSession session, string? name)
    {
        if (name == null || name == session.ProfileName || !Names.Contains(name))
            return;
        session.Games.UserSwitched();
        if (SwitchTo(session, name) && session == _host.Selected)
            Message = "";
        UpdateGameStatus();
    }

    /// <summary>The profile after the one a controller uses now, starting over at the end of the list.</summary>
    public void SwitchToNext(ControllerSession session) =>
        Switch(session, Names[(Names.IndexOf(session.ProfileName) + 1) % Names.Count]);

    /// <summary>Passes the settings on the pages on to every controller with the active profile.</summary>
    public void Push()
    {
        var profile = Current();
        foreach (var session in _host.Sessions.Append(_host.Selected).Distinct().ToList())
            if (session.ProfileName == Active)
                session.Use(profile);
    }

    /// <summary>Writes the current settings into the active profile.</summary>
    public void SaveActive()
    {
        Push();
        ProfileStore.Save(Active, _host.Selected.Profile);
    }

    /// <summary>Gives a controller that just connected its profile. Unknown names get the active one.</summary>
    public void Start(ControllerSession session, string? name)
    {
        name = name != null && Names.Contains(name) ? name : _host.Selected.HomeProfile;
        session.ProfileName = name;
        session.Use(Latest(name) ?? Current());
    }

    /// <summary>Fills the pages with the profile of the controller that was just selected.</summary>
    public void ShowSelected()
    {
        var profile = _host.Selected.Profile;
        GameMessage = "";
        Message = "";
        Games.Clear();
        foreach (string game in profile.Games)
            Games.Add(game);
        _host.Show(profile);
        UpdateGameStatus();
        ActiveChanged();
    }

    /// <summary>Controllers came or went.</summary>
    public void SessionsChanged()
    {
        OnPropertyChanged(nameof(SharedText));
        OnPropertyChanged(nameof(IsShared));
    }

    private Profile Current() => _host.Capture() with { Games = Games.ToArray() };

    /// <summary>A profile with changes that aren't in its file yet.</summary>
    private Profile? Latest(string name) =>
        name == Active ? Current()
        : _host.Sessions.FirstOrDefault(s => s.ProfileName == name)?.Profile ?? ProfileStore.Load(name);

    private void Assign(ControllerSession session, string name, Profile profile, bool byUser = true)
    {
        session.ProfileName = name;
        session.Use(profile);
        if (session == _host.Selected)
            ShowSelected();
        else
            SessionsChanged();
        Assigned?.Invoke(session, byUser);
    }

    /// <summary>Saves the current settings as a new profile and switches to it. Linked games stay with the old profile.</summary>
    public void CreateNew()
    {
        if (CheckNewName() is not string name)
            return;
        SaveActive();
        var profile = _host.Capture();
        ProfileStore.Save(name, profile);
        Names.Add(name);
        _host.Selected.Games.UserSwitched();
        Assign(_host.Selected, name, profile);
        NewName = "";
        Message = Loc.Format("Profiles_Created", name);
    }

    public void RenameActive()
    {
        if (CheckNewName() is not string name)
            return;
        SaveActive();
        string old = Active;
        ProfileStore.Rename(old, name);
        Names[Names.IndexOf(old)] = name;
        Renamed?.Invoke(old, name);
        NewName = "";
        Message = Loc.Format("Profiles_Renamed", name);
        RebuildLinks();
        ActiveChanged();
    }

    public void DeleteActive()
    {
        if (Names.Count <= 1)
        {
            Message = Loc.Get("Profiles_LastOne");
            return;
        }
        string deleted = Active;
        string next = Names.First(n => n != deleted);
        var profile = Latest(next) ?? _host.Capture();
        ProfileStore.Delete(deleted);
        foreach (var session in _host.Sessions.Where(s => s.ProfileName == deleted).ToList())
        {
            session.Games.UserSwitched();
            Assign(session, next, profile);
        }
        Names.Remove(deleted); // last: the list in the header must not lose its selected entry
        ActiveChanged();
        Message = Loc.Format("Profiles_Deleted", deleted);
        RebuildLinks();
    }

    public void RefreshRunningApps() => RunningApps = PadTuner.Core.Games.RunningApps.WithWindows();

    /// <summary>
    /// Links a game (file name or full path of its .exe) to the active profile.
    /// A game belongs to one profile only, so it is taken away from any other profile.
    /// </summary>
    public void AddGame(string? exe)
    {
        exe = Path.GetFileName(exe?.Trim() ?? "");
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            GameMessage = Loc.Get("Games_PickFirst");
            return;
        }
        if (Games.Contains(exe, StringComparer.OrdinalIgnoreCase))
        {
            GameMessage = Loc.Format("Games_AlreadyLinked", exe, Active);
            return;
        }

        GameMessage = Loc.Format("Games_Linked", exe, Active);
        if (_links.TryGetValue(exe, out string? other))
        {
            RemoveGameFrom(other, exe);
            GameMessage = Loc.Format("Games_Moved", exe, other, Active);
        }

        Games.Add(exe);
        SaveActive();
        RebuildLinks();
        SelectedApp = null;
    }

    public void RemoveGame(string exe)
    {
        if (!Games.Remove(exe))
            return;
        SaveActive();
        RebuildLinks();
        GameMessage = Loc.Format("Games_Removed", exe);
    }

    /// <summary>Suggested file name when exporting the active profile.</summary>
    public string ExportFileName => Active + ".json";

    /// <summary>Saves the active profile (with its linked games) to a file to share.</summary>
    public void Export(string path)
    {
        try
        {
            ProfileStore.Export(path, Current());
            Message = Loc.Format("Profiles_Exported", Active, Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = Loc.Format("Profiles_ExportFailed", ex.Message);
        }
    }

    /// <summary>
    /// Adds a shared profile file as a new profile (named after the file) and switches to it.
    /// Its games are taken away from other profiles, since a game can only have one.
    /// </summary>
    public void Import(string path)
    {
        if (ProfileStore.ReadShared(path) is not Profile profile)
        {
            Message = Loc.Get("Profiles_ImportFailed");
            return;
        }
        string name = ProfileStore.UniqueName(
            ProfileStore.CleanName(Path.GetFileNameWithoutExtension(path)) ?? Loc.Get("Profiles_ImportedName"), Names);

        SaveActive();
        var moved = profile.Games.Where(g => _links.ContainsKey(g)).ToList();
        foreach (string game in moved)
            RemoveGameFrom(_links[game], game);

        ProfileStore.Save(name, profile);
        Names.Add(name);
        _host.Selected.Games.UserSwitched();
        Assign(_host.Selected, name, profile);
        RebuildLinks();
        Message = Loc.Format("Profiles_Imported", name)
                  + (moved.Count > 0 ? " " + Loc.Format("Profiles_ImportGamesMoved", string.Join(", ", moved)) : "");
    }

    private void RemoveGameFrom(string profileName, string exe)
    {
        if (profileName == Active)
        {
            if (Games.FirstOrDefault(g => g.Equals(exe, StringComparison.OrdinalIgnoreCase)) is string linked)
                Games.Remove(linked);
            SaveActive();
        }
        else if (Latest(profileName) is Profile other)
        {
            other = other with { Games = other.Games.Where(g => !g.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToArray() };
            ProfileStore.Save(profileName, other);
            foreach (var session in _host.Sessions)
                if (session.ProfileName == profileName)
                    session.Use(other);
        }
    }

    public static void OpenFolder()
    {
        Directory.CreateDirectory(ProfileStore.Folder);
        Process.Start(new ProcessStartInfo(ProfileStore.Folder) { UseShellExecute = true });
    }

    private bool SwitchTo(ControllerSession session, string name, bool byUser = true)
    {
        SaveActive();
        if (Latest(name) is not Profile profile)
        {
            Message = Loc.Format("Profiles_LoadFailed", name);
            OnPropertyChanged(nameof(Active));
            return false;
        }
        Assign(session, name, profile, byUser);
        return true;
    }

    /// <summary>How running games are found; only replaced in tests.</summary>
    public Func<string?> ForegroundExe { get; set; } = PadTuner.Core.Games.RunningApps.ForegroundExe;
    public Func<string, bool> IsRunning { get; set; } = PadTuner.Core.Games.RunningApps.IsRunning;

    private void CheckGames()
    {
        if (!_settings.AutoSwitchProfiles || _links.Count == 0)
        {
            GameStatus = "";
            return;
        }
        string? foreground = ForegroundExe();
        foreach (var session in _host.Sessions.ToList())
        {
            string? target = session.Games.Update(foreground, session.ProfileName, _links, IsRunning);
            if (target != null && Names.Contains(target))
                SwitchTo(session, target, byUser: false);
        }
        UpdateGameStatus();
    }

    private void UpdateGameStatus()
    {
        string? active = _settings.AutoSwitchProfiles ? _host.Selected.Games.CurrentGame : null;
        GameStatus = active != null ? Loc.Format("Games_Running", active, Active) : "";
        if (active != ActiveGame)
        {
            ActiveGame = active;
            OnPropertyChanged(nameof(ActiveGame));
            OnPropertyChanged(nameof(HasActiveGame));
        }
    }

    /// <summary>The game that switched the profile (shown next to the profile in the header), or null.</summary>
    public string? ActiveGame { get; private set; }
    public bool HasActiveGame => ActiveGame != null;

    /// <summary>Game → profile for all profiles; the active profile's games come from the UI.</summary>
    private void RebuildLinks()
    {
        var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Names)
        {
            var games = name == Active ? Games.ToArray() : ProfileStore.Load(name)?.Games ?? [];
            foreach (string game in games)
                links[game] = name;
        }
        _links = links;
    }

    private string? CheckNewName()
    {
        string? name = ProfileStore.CleanName(NewName);
        if (name == null)
        {
            Message = Loc.Get("Profiles_NameMissing");
            return null;
        }
        if (Names.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            Message = Loc.Format("Profiles_NameTaken", name);
            return null;
        }
        return name;
    }

    private void ActiveChanged()
    {
        OnPropertyChanged(nameof(Active));
        SessionsChanged();
        ProfilesChanged?.Invoke();
    }
}
