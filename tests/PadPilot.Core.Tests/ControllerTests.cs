using PadPilot.Core.Controllers;
using PadPilot.Core.Emulation;
using PadPilot.Core.Mapping;
using PadPilot.Core.Mouse;

namespace PadPilot.Core.Tests;

/// <summary>The services work with any <see cref="IController"/>, shown with a simulated one that isn't a DualSense.</summary>
public class ControllerTests
{
    private sealed class FakeController(string path = "fake") : IController
    {
        private ControllerState? _latest;

        public string DisplayName => "Fake pad";
        public ControllerKind Kind => ControllerKind.Generic;
        public ControllerFeatures Features => ControllerFeatures.Rumble;
        public Buttons AvailableButtons => ~Buttons.None;
        public bool IsExperimental => true;
        public ConnectionType Connection => ConnectionType.Usb;
        public int VendorId => 0x1234;
        public int ProductId => 0x5678;
        public string DevicePath => path;
        public string? SerialNumber => null;
        public long ReportCount { get; private set; }
        public bool MotionDisabled { get; set; }
        public event Action<ControllerState>? StateReceived;
        public event Action<IController>? Disconnected;

        public bool HasListeners => StateReceived != null;

        public void Report(ControllerState state)
        {
            _latest = state;
            ReportCount++;
            StateReceived?.Invoke(state);
        }

        public void Unplug() => Disconnected?.Invoke(this);

        public bool TryGetLatest(out ControllerState? state, out byte[] raw)
        {
            state = _latest;
            raw = [];
            return state != null;
        }

        public bool Send(OutputState state) => true;
        public bool TurnOff() => false;
        public bool IsClosed { get; private set; }
        public void Dispose() => IsClosed = true;
    }

    private sealed class FakeSource(params IController[] controllers) : IControllerSource
    {
        public List<IController> Plugged { get; } = [.. controllers];
        public event Action? Changed;
        public IReadOnlyList<IController> OpenNew(IReadOnlyCollection<IController> open) => [.. Plugged.Except(open)];
        public bool IsPresent(IController controller) => Plugged.Contains(controller);
        public void RaiseChanged() => Changed?.Invoke();
    }

    private sealed class Recorder : IKeyboardOutput, IMouseOutput
    {
        public List<string> Events { get; } = [];
        public int X;
        public void Key(int virtualKey, bool down) => Events.Add($"{(down ? "+" : "-")}{virtualKey:X2}");
        public void Move(int dx, int dy) => X += dx;
        public void Button(MouseButton button, bool down) => Events.Add($"{(down ? "+" : "-")}{button}");
        public void Wheel(int delta) { }
    }

    [Fact]
    public void MappingWorksWithAnyControllerAndReleasesKeysOnDetach()
    {
        var output = new Recorder();
        var pad = new FakeController();
        using var mapping = new MappingService(output, output)
        {
            Settings = new MappingSettings { Buttons = new() { [Buttons.Cross] = new ButtonAction { Kind = ActionKind.Key, Key = 0x20 } } },
        };

        mapping.Attach(pad);
        pad.Report(new ControllerState { Buttons = Buttons.Cross });
        Assert.Equal(["+20"], output.Events);

        mapping.Detach();
        Assert.Equal(["+20", "-20"], output.Events);
        Assert.False(pad.HasListeners);
    }

    [Fact]
    public void TouchpadMouseWorksWithAnyController()
    {
        var output = new Recorder();
        var pad = new FakeController();
        using var mouse = new MouseService(output) { Touchpad = new TouchpadMouseSettings { Enabled = true, Sensitivity = 1, Acceleration = 0 } };

        mouse.Attach(pad);
        pad.Report(new ControllerState { Touch1 = new TouchPoint(true, 1, 500, 500) });
        pad.Report(new ControllerState { Touch1 = new TouchPoint(true, 1, 600, 500) });
        Assert.True(output.X > 0);

        mouse.Detach();
        Assert.False(pad.HasListeners);
    }

    [Fact]
    public void EmulationFollowsAnyController()
    {
        var pad = new FakeController();
        using var emulation = new EmulationService(); // mode Off: no driver needed
        emulation.Attach(pad);
        Assert.True(pad.HasListeners);
        pad.Report(new ControllerState { Buttons = Buttons.Cross });
        emulation.Detach();
        Assert.False(pad.HasListeners);
    }

    [Fact]
    public void FinderOpensAllControllersOnceAndInOrder()
    {
        FakeController special = new("special"), general = new("general"), late = new("late");
        var first = new FakeSource(special);
        var second = new FakeSource(general);
        var finder = new ControllerFinder(first, second);

        Assert.Equal([special, general], finder.OpenNew());
        Assert.Empty(finder.OpenNew());
        first.Plugged.Add(late);
        Assert.Equal([late], finder.OpenNew());

        first.Plugged.Remove(special);
        Assert.False(finder.IsPresent(special));
        Assert.True(finder.IsPresent(general));
        finder.Close(special);
        Assert.True(special.IsClosed);

        // Closed but still plugged in: opened again. Everything left is closed at the end.
        finder.Close(general);
        Assert.False(finder.IsPresent(general));
        Assert.Equal([general], finder.OpenNew());
        finder.Dispose();
        Assert.True(late.IsClosed);
    }

    [Fact]
    public void EveryControllerHasItsOwnMappingAndLetsGoOfItsOwnKeys()
    {
        var output = new Recorder();
        FakeController one = new("one"), two = new("two");
        MappingSettings Key(int key) => new() { Buttons = new() { [Buttons.Cross] = new ButtonAction { Kind = ActionKind.Key, Key = key } } };
        using var first = new MappingService(output, output) { Settings = Key(0x20) };
        using var second = new MappingService(output, output) { Settings = Key(0x41) };
        first.Attach(one);
        second.Attach(two);

        one.Report(new ControllerState { Buttons = Buttons.Cross });
        two.Report(new ControllerState { Buttons = Buttons.Cross });
        first.Detach();
        Assert.Equal(["+20", "+41", "-20"], output.Events);
        Assert.True(two.HasListeners);
    }

    [Fact]
    public void FinderForwardsChangesFromEverySource()
    {
        FakeSource first = new(), second = new();
        var finder = new ControllerFinder(first, second);
        int changes = 0;
        finder.Changed += () => changes++;
        first.RaiseChanged();
        second.RaiseChanged();
        Assert.Equal(2, changes);
    }
}
