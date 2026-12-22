using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using PadTuner.App;
using PadTuner.Core;
using PadTuner.Core.Controllers;
using PadTuner.Core.Mapping;

// The language and the connected kind of controller are shared by the whole app.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace PadTuner.App.Tests;

internal static class TestFolder
{
    /// <summary>Tests must never touch the real settings and profiles.</summary>
    [ModuleInitializer]
    internal static void Use()
    {
        AppFolder.Path = Path.Combine(Path.GetTempPath(), "PadTunerTests-" + Guid.NewGuid().ToString("N"));
        AppFolder.OldPath = AppFolder.Path + "-old";
    }
}

/// <summary>The whole app logic with simulated controllers.</summary>
public class SeveralControllersTests
{
    private sealed class FakePad(string name, string? serial, ControllerKind kind = ControllerKind.Xbox) : IController
    {
        public OutputState? Sent { get; private set; }
        public byte MaxRumble { get; private set; }
        public bool IsClosed { get; private set; }

        public string DisplayName => name;
        public ControllerKind Kind => kind;
        public ControllerFeatures Features => ControllerFeatures.Rumble | ControllerFeatures.Lightbar;
        public Buttons AvailableButtons => ~Buttons.None;
        public bool IsExperimental => true;
        public ConnectionType Connection => ConnectionType.Usb;
        public int VendorId => 0x1234;
        public int ProductId => 0x5678;
        public string DevicePath => $"fake-{name}";
        public string? SerialNumber => serial;
        public long ReportCount => 1;
        public bool MotionDisabled { get; set; }
        public event Action<ControllerState>? StateReceived;
        public event Action<IController>? Disconnected;

        public void Report(ControllerState state) => StateReceived?.Invoke(state);
        public void Unplug() => Disconnected?.Invoke(this);
        public bool TryGetLatest(out ControllerState? state, out byte[] raw) { state = new ControllerState { BatteryPercent = 50, Charge = ChargeStatus.Discharging }; raw = []; return true; }
        public bool Send(OutputState state) { Sent = state; MaxRumble = Math.Max(MaxRumble, state.RumbleLeft); return true; }
        public bool TurnOff() => false;
        public void Dispose() => IsClosed = true;

        public string Colour => $"#{Sent!.LightbarRed:X2}{Sent.LightbarGreen:X2}{Sent.LightbarBlue:X2}";
    }

    private sealed class FakeSource : IControllerSource
    {
        public List<IController> Plugged { get; } = [];
        public event Action? Changed;
        public IReadOnlyList<IController> OpenNew(IReadOnlyCollection<IController> open) => [.. Plugged.Except(open)];
        public bool IsPresent(IController controller) => Plugged.Contains(controller);
        public void Plug(params IController[] pads) { Plugged.AddRange(pads); Changed?.Invoke(); }
        public void Unplug(IController pad) { Plugged.Remove(pad); Changed?.Invoke(); }
    }

    /// <summary>Starts the app logic with fresh settings and one profile, "Standard" (red).</summary>
    private static void Run(Action<MainViewModel, FakeSource> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Directory.Exists(AppFolder.Path))
                    Directory.Delete(AppFolder.Path, recursive: true);
                var settings = AppSettings.Current;
                (settings.CheckForUpdates, settings.ModUdpEnabled, settings.ActiveProfile) = (false, false, null);
                settings.Controllers.Clear();

                var source = new FakeSource();
                var vm = new MainViewModel(Dispatcher.CurrentDispatcher, new ControllerFinder(source));
                vm.Start();
                vm.Output.Hex = "#FF0000";
                Wait();
                test(vm, source);
                vm.Dispose();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                if (Directory.Exists(AppFolder.Path))
                    Directory.Delete(AppFolder.Path, recursive: true);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            throw new Xunit.Sdk.XunitException(error.ToString());
    }

    /// <summary>Lets the app's timers run for a few frames.</summary>
    private static void Wait(int milliseconds = 120)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static void CreateProfile(MainViewModel vm, string name, string colour)
    {
        vm.Profiles.NewName = name;
        vm.Profiles.CreateNew();
        vm.Output.Hex = colour;
        Wait();
    }

    [Fact]
    public void EveryControllerRunsItsOwnProfile() => Run((vm, source) =>
    {
        FakePad one = new("One", "A"), two = new("Two", "B");
        source.Plug(one, two);
        Wait();
        Assert.Equal(["1 · One", "2 · Two"], vm.Controllers.Select(c => c.Label));
        Assert.True(vm.HasSeveral);
        Assert.Equal("One", vm.ControllerName);
        Assert.Equal(("#FF0000", "#FF0000"), (one.Colour, two.Colour));

        // Same profile: a change reaches both, and the page says so.
        Assert.Contains("2 · Two", vm.Profiles.SharedText);
        vm.Output.Hex = "#00FF00";
        Wait();
        Assert.Equal(("#00FF00", "#00FF00"), (one.Colour, two.Colour));

        // The second one gets its own profile.
        vm.SelectedController = vm.Controllers[1];
        CreateProfile(vm, "Blue", "#0000FF");
        Assert.Equal(("#00FF00", "#0000FF"), (one.Colour, two.Colour));
        Assert.False(vm.Profiles.IsShared);

        // Selecting shows the profile of that controller; nothing gets mixed up.
        vm.SelectedController = vm.Controllers[0];
        Wait();
        Assert.Equal(("Standard", "#00FF00"), (vm.Profiles.Active, vm.Output.Hex));
        vm.Output.Hex = "#112233";
        Wait();
        Assert.Equal(("#112233", "#0000FF"), (one.Colour, two.Colour));
        vm.SelectedController = vm.Controllers[1];
        Wait();
        Assert.Equal(("Blue", "#0000FF"), (vm.Profiles.Active, vm.Output.Hex));
        Assert.Equal("#112233", ProfileStore.Load("Standard")!.Outputs.Lightbar);
        Assert.Equal("#0000FF", ProfileStore.Load("Blue")!.Outputs.Lightbar);
    });

    [Fact]
    public void ProfilesAreRememberedPerController() => Run((vm, source) =>
    {
        FakePad one = new("One", "A"), two = new("Two", "B");
        source.Plug(one, two);
        Wait();
        vm.SelectedController = vm.Controllers[1];
        CreateProfile(vm, "Blue", "#0000FF");

        // The shown controller goes away: the other one is shown, with its own profile.
        source.Unplug(two);
        Wait();
        Assert.True(two.IsClosed);
        Assert.Equal(("One", "Standard", false), (vm.ControllerName, vm.Profiles.Active, vm.HasSeveral));
        two.Report(new ControllerState { Buttons = Buttons.Cross }); // must not reach anything any more

        source.Unplug(one);
        Wait();
        Assert.Equal(("", false, "Standard"), (vm.ControllerName, vm.IsConnected, vm.Profiles.Active));

        // Each one comes back with its profile, whatever the order.
        FakePad twoAgain = new("Two", "B"), oneAgain = new("One", "A");
        source.Plug(twoAgain);
        Wait();
        Assert.Equal(("Blue", "#0000FF"), (vm.Profiles.Active, twoAgain.Colour));
        source.Plug(oneAgain);
        Wait();
        Assert.Equal("#FF0000", oneAgain.Colour);
        Assert.Equal(("Blue", "Two"), (vm.Profiles.Active, vm.ControllerName)); // the shown one stays

        // It is in the settings file too.
        var saved = AppSettings.Parse(File.ReadAllText(Path.Combine(AppFolder.Path, "settings.json")));
        Assert.Equal(["Blue", "Standard"], saved.Controllers.Values.Select(c => c.Profile).Order());
    });

    [Fact]
    public void AProfileChosenWithoutControllerGoesToTheNextOne() => Run((vm, source) =>
    {
        FakePad pad = new("One", "A");
        source.Plug(pad);
        Wait();
        CreateProfile(vm, "Blue", "#0000FF");
        source.Unplug(pad);
        Wait();
        vm.Profiles.Active = "Standard";
        var again = new FakePad("One", "A");
        source.Plug(again);
        Wait();
        Assert.Equal(("Standard", "#FF0000"), (vm.Profiles.Active, again.Colour));
    });

    [Fact]
    public void RenamingAndDeletingReachesAllControllers() => Run((vm, source) =>
    {
        FakePad one = new("One", "A"), two = new("Two", "B"), three = new("Three", "C");
        source.Plug(one, two, three);
        Wait();
        CreateProfile(vm, "Blue", "#0000FF");
        vm.SelectedController = vm.Controllers[1];
        vm.Profiles.Active = "Blue";
        Wait();
        Assert.Equal(["Blue", "Blue", "Standard"], vm.Controllers.Select(c => c.ProfileName));

        vm.Profiles.NewName = "Navy";
        vm.Profiles.RenameActive();
        Assert.Equal(["Navy", "Navy", "Standard"], vm.Controllers.Select(c => c.ProfileName));
        Assert.Equal("Navy", vm.Profiles.Active);

        vm.Profiles.DeleteActive();
        Wait();
        Assert.Equal(["Standard", "Standard", "Standard"], vm.Controllers.Select(c => c.ProfileName));
        Assert.Equal(("#FF0000", "#FF0000"), (one.Colour, two.Colour));
        Assert.Equal(["Standard"], vm.Profiles.Names);
        Assert.Equal(["Standard"], ProfileStore.Names());
    });

    [Fact]
    public void AButtonSwitchesOnlyItsOwnController() => Run((vm, source) =>
    {
        FakePad one = new("One", "A"), two = new("Two", "B");
        source.Plug(one, two);
        Wait();
        CreateProfile(vm, "Blue", "#0000FF");
        vm.SelectedController = vm.Controllers[1];
        vm.Mapping.Rows.First(r => r.Button == Buttons.PS).Special = SpecialAction.NextProfile;
        vm.Mapping.Rows.First(r => r.Button == Buttons.PS).Kind = ActionKind.Special;
        vm.SelectedController = vm.Controllers[0];
        Wait();
        Assert.Equal(("Blue", "#FF0000"), (vm.Profiles.Active, two.Colour));

        two.Report(new ControllerState { Buttons = Buttons.PS });
        Wait();
        Assert.Equal(["Blue", "Blue"], vm.Controllers.Select(c => c.ProfileName));
        Assert.Equal(("One", "#0000FF"), (vm.ControllerName, two.Colour));
    });

    [Fact]
    public void RumbleTestAndIdentifyGoToTheRightController() => Run((vm, source) =>
    {
        FakePad one = new("One", "A"), two = new("Two", "B");
        source.Plug(one, two);
        Wait();
        vm.Output.RumbleLeft = 200;
        Wait();
        Assert.Equal((200, 0), (one.Sent!.RumbleLeft, two.MaxRumble));

        vm.SelectedController = vm.Controllers[1];
        Wait(500);
        Assert.Equal((0, 0), (one.Sent!.RumbleLeft, two.Sent!.RumbleLeft)); // the test stops, the greeting ends
        Assert.True(two.MaxRumble > 0);
    });

    [Fact]
    public void AGameSwitchesAllControllersAndBack() => Run((vm, source) =>
    {
        string? foreground = null;
        bool running = false;
        vm.Profiles.ForegroundExe = () => foreground;
        vm.Profiles.IsRunning = exe => running && exe == "race.exe";

        FakePad one = new("One", "A"), two = new("Two", "B");
        source.Plug(one, two);
        Wait();
        CreateProfile(vm, "Racing", "#FFFF00");
        vm.Profiles.AddGame("race.exe");
        CreateProfile(vm, "Blue", "#0000FF"); // one: Blue, two: Standard
        Assert.Equal(["Blue", "Standard"], vm.Controllers.Select(c => c.ProfileName));

        (foreground, running) = ("race.exe", true);
        Wait(1300);
        Assert.Equal(["Racing", "Racing"], vm.Controllers.Select(c => c.ProfileName));
        Assert.Equal(("#FFFF00", "#FFFF00", "race.exe"), (one.Colour, two.Colour, vm.Profiles.ActiveGame));
        // What is remembered for the next start is the user's choice, not the game's.
        Assert.Equal(["Blue", "Standard"], AppSettings.Current.Controllers.Values.Select(c => c.Profile));

        // One runs out of battery mid-game and comes back; the user takes the other one off the game's profile.
        source.Unplug(two);
        Wait();
        two = new FakePad("Two", "B");
        source.Plug(two);
        vm.Profiles.Active = "Blue";
        Wait(1300);
        Assert.Equal(["Blue", "Racing"], vm.Controllers.Select(c => c.ProfileName));

        // All of them gone and back again, then the game ends.
        source.Unplug(two);
        source.Unplug(one);
        Wait(1300);
        source.Plug(one = new FakePad("One", "A"), two = new FakePad("Two", "B"));
        Wait(1300);
        Assert.Equal(["Blue", "Racing"], vm.Controllers.Select(c => c.ProfileName));
        (foreground, running) = (null, false);
        Wait(1300);
        Assert.Equal(["Blue", "Standard"], vm.Controllers.Select(c => c.ProfileName));
        Assert.Equal(("#0000FF", "#FF0000"), (one.Colour, two.Colour));
        Assert.False(vm.Profiles.HasActiveGame);
        Assert.Equal(["race.exe"], ProfileStore.Load("Racing")!.Games);
    });

    [Fact]
    public void ControllersWithoutSerialNumberAreCounted() => Run((vm, source) =>
    {
        source.Plug(new FakePad("Pad", null), new FakePad("Pad ", null));
        Wait();
        Assert.Equal(["1234:5678", "1234:5678#2"], vm.Controllers.Select(c => c.Key));
        // A bug report must not tell serial numbers.
        source.Plug(new FakePad("Third", "SECRET-SERIAL"));
        Wait();
        Assert.Contains("Third", vm.BuildDiagnostics());
        Assert.DoesNotContain("SECRET-SERIAL", vm.BuildDiagnostics());
    });

    [Fact]
    public void SettingsFrom14AreUnderstood()
    {
        var settings = AppSettings.Parse("""{ "ActiveProfile": "Racing", "HidHideHiddenInstance": "HID\\X", "HidHideCloakSetByUs": true }""");
        Assert.Equal(["HID\\X"], settings.HidHideHiddenInstances);
        Assert.Null(settings.HidHideHiddenInstance);
        Assert.Empty(settings.Controllers);
    }

    [Fact]
    public void ProfilesBecomeOutputWithoutThePages()
    {
        var profile = new OutputProfile
        {
            Lightbar = "#102030",
            PlayerLeds = [true, false, false, false, true],
            RightTrigger = new TriggerProfile { Mode = TriggerMode.Weapon, Start = 2, End = 5, Strength = 7 },
        };
        var state = profile.ToState();
        Assert.Equal((0x10, 0x20, 0x30), (state.LightbarRed, state.LightbarGreen, state.LightbarBlue));
        Assert.Equal(PlayerLeds.Led1 | PlayerLeds.Led5, state.PlayerLeds);
        Assert.Equal(TriggerEffect.Weapon(2, 5, 7).Bytes.ToArray(), state.RightTrigger.Bytes.ToArray());

        // What the pages make of a profile gives the same output; a broken colour doesn't break anything.
        var page = new OutputViewModel();
        page.Apply(profile);
        Assert.Equal(state.LightbarRed, page.ToProfile().ToState().LightbarRed);
        Assert.Equal(0x3B, (profile with { Lightbar = "nonsense" }).ToState().LightbarRed);
    }
}
