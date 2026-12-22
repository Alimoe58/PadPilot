using System.Text.Json;
using System.Text.Json.Serialization;
using PadTuner.Core.Mapping;
using PadTuner.Core.Mouse;

namespace PadTuner.Core.Tests;

/// <summary>Combinations: held button + button, taps, turbo and touchpad swipes.</summary>
public class ComboTests
{
    private sealed class Recorder : IKeyboardOutput, IMouseOutput
    {
        public List<string> Events { get; } = [];
        public int X;
        public void Key(int virtualKey, bool down) => Events.Add($"{(down ? "+" : "-")}{virtualKey:X2}");
        public void Move(int dx, int dy) => X += dx;
        public void Button(MouseButton button, bool down) => Events.Add($"{(down ? "+" : "-")}{button}");
        public void Wheel(int delta) => Events.Add($"wheel{delta}");
    }

    private const double Step = 0.004;
    private static readonly ButtonAction Num5 = new() { Kind = ActionKind.Key, Key = 0x65 };
    private static readonly ButtonAction Num1 = new() { Kind = ActionKind.Key, Key = 0x61 };

    private readonly Recorder _out = new();
    private readonly MappingEngine _engine;
    private MappingSettings _m = new();
    private ControllerState _state = new();

    public ComboTests() => _engine = new MappingEngine(_out, _out);

    private static MappingSettings With(params Combo[] combos) => new() { Combos = combos };

    /// <summary>Sends reports with this input for a while; returns what the virtual controller saw last.</summary>
    private ControllerState Run(ControllerState s, double seconds = Step)
    {
        _state = s;
        for (double t = 0; t < seconds - 1e-9; t += Step)
            _engine.Process(s, _m, Step);
        return Virtual();
    }

    private ControllerState Run(Buttons b, double seconds = Step) => Run(new ControllerState { Buttons = b }, seconds);
    private ControllerState Virtual() => MappingEngine.Transform(_state, _m, _engine.Taken, _engine.Added);

    /// <summary>Moves a finger in a straight line; it stays on the pad.</summary>
    private void Drag(int x0, int y0, int x1, int y1, double seconds, Buttons held = Buttons.None, byte id = 1)
    {
        int n = (int)Math.Round(seconds / Step);
        for (int i = 0; i <= n; i++)
            Run(new ControllerState { Buttons = held, Touch1 = new TouchPoint(true, id, x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * i / n) });
    }

    [Fact]
    public void HeldButtonPlusButtonSendsTheKey()
    {
        _m = With(new Combo { Hold = Buttons.L1, Button = Buttons.Square, Action = Num5 });
        Run(Buttons.L1);
        Assert.Empty(_out.Events);
        var game = Run(Buttons.L1 | Buttons.Square, 0.1);
        Assert.Equal(["+65"], _out.Events);
        Assert.Equal(Buttons.L1, game.Buttons); // the game doesn't get Square, L1 keeps its function
        game = Run(Buttons.Square, 0.1);        // letting go of L1 first changes nothing
        Assert.Equal(["+65"], _out.Events);
        Assert.Equal(Buttons.None, game.Buttons);
        Run(Buttons.None);
        Assert.Equal(["+65", "-65"], _out.Events);
    }

    [Fact]
    public void WithoutTheHeldButtonEverythingIsAsUsual()
    {
        _m = With(new Combo { Hold = Buttons.L1, Button = Buttons.Square, Action = Num5 }) with { Buttons = new() { [Buttons.Square] = Num1 } };
        Run(Buttons.Square);
        Run(Buttons.Square | Buttons.L1); // too late: Square is already doing its own job
        Run(Buttons.None);
        Assert.Equal(["+61", "-61"], _out.Events);
        Run(Buttons.L1);
        Run(Buttons.Square | Buttons.L1);
        Run(Buttons.None);
        Assert.Equal(["+61", "-61", "+65", "-65"], _out.Events);
    }

    [Fact]
    public void FingerOnTheTouchpadCountsAsHeld()
    {
        _m = With(new Combo { HoldFinger = true, Button = Buttons.Circle, Action = Num1 });
        Run(Buttons.Circle);
        Run(Buttons.None);
        Assert.Empty(_out.Events);
        var finger = new ControllerState { Touch1 = new TouchPoint(true, 3, 500, 500) };
        Run(finger, 0.5);
        Run(finger with { Buttons = Buttons.Circle });
        Run(finger);
        Assert.Equal(["+61", "-61"], _out.Events);
    }

    [Fact]
    public void ComboWithSomethingHeldWinsOverOneWithout()
    {
        _m = With(new Combo { Button = Buttons.Square, Action = Num1 }, new Combo { Hold = Buttons.L1, Button = Buttons.Square, Action = Num5 });
        Run(Buttons.L1);
        Run(Buttons.L1 | Buttons.Square);
        Run(Buttons.None);
        Run(Buttons.Square);
        Assert.Equal(["+65", "-65", "+61"], _out.Events);
    }

    [Fact]
    public void TripleTapAndHoldRepeatsTheButton()
    {
        _m = With(new Combo { Button = Buttons.Triangle, Taps = Taps.Triple, Turbo = true, Action = new ButtonAction { Kind = ActionKind.Button, Target = Buttons.Triangle } });
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(Buttons.Triangle, Run(Buttons.Triangle, 0.08).Buttons); // the first two work as usual
            Assert.Equal(Buttons.None, Run(Buttons.None, 0.08).Buttons);
        }
        int presses = 0;
        bool before = false;
        for (int i = 0; i < 250; i++) // hold for a second
        {
            bool now = Run(Buttons.Triangle).Buttons == Buttons.Triangle;
            if (now && !before) presses++;
            before = now;
        }
        Assert.InRange(presses, 9, 11); // 10 per second
        Assert.Equal(Buttons.None, Run(Buttons.None).Buttons);
        Assert.Equal(Buttons.None, Run(Buttons.None, 0.5).Buttons);
    }

    [Fact]
    public void SlowPressesAreNoTripleTap()
    {
        _m = With(new Combo { Button = Buttons.Triangle, Taps = Taps.Triple, Action = Num5 });
        for (int i = 0; i < 5; i++)
        {
            Run(Buttons.Triangle, 0.2);
            Run(Buttons.None, 0.3);
        }
        Assert.Empty(_out.Events);
    }

    [Fact]
    public void AnotherButtonInBetweenStartsOver()
    {
        _m = With(new Combo { Button = Buttons.Triangle, Taps = Taps.Double, Action = Num5 });
        foreach (var b in new[] { Buttons.Triangle, Buttons.Cross, Buttons.Triangle })
        {
            Run(b, 0.04);
            Run(Buttons.None, 0.04);
        }
        Assert.Empty(_out.Events);
    }

    [Fact]
    public void DoubleAndTripleTapWorkSideBySide()
    {
        _m = With(new Combo { Button = Buttons.Cross, Taps = Taps.Double, Action = Num1 }, new Combo { Button = Buttons.Cross, Taps = Taps.Triple, Action = Num5 });
        for (int i = 0; i < 3; i++)
        {
            Run(Buttons.Cross, 0.04);
            Run(Buttons.None, 0.04);
        }
        Assert.Equal(["+61", "-61", "+65", "-65"], _out.Events);
    }

    [Fact]
    public void TurboKeyIsNeverLeftPressed()
    {
        _m = With(new Combo { Button = Buttons.R1, Turbo = true, Action = Num5 }) with { TurboRate = 20 };
        Run(Buttons.R1, 0.51);
        Run(Buttons.None);
        Assert.InRange(_out.Events.Count(e => e == "+65"), 10, 11);
        Assert.Equal(_out.Events.Count(e => e == "+65"), _out.Events.Count(e => e == "-65"));
    }

    [Fact]
    public void SpecialActionHappensOnceEvenWithTurbo()
    {
        int fired = 0;
        _engine.Special += _ => fired++;
        _m = With(new Combo { Hold = Buttons.PS, Button = Buttons.Cross, Turbo = true, Action = new ButtonAction { Kind = ActionKind.Special, Special = SpecialAction.NextProfile } });
        Run(Buttons.PS);
        Run(Buttons.PS | Buttons.Cross, 1);
        Assert.Equal(1, fired);
    }

    [Fact]
    public void SwitchingTheProfileLetsGoAndKeepsTheHeldButtonQuiet()
    {
        _m = With(new Combo { Hold = Buttons.L1, Button = Buttons.Square, Action = Num5 });
        Run(Buttons.L1);
        Run(Buttons.L1 | Buttons.Square);
        _m = new MappingSettings { Buttons = new() { [Buttons.Square] = Num1 } };
        Assert.Equal(Buttons.L1, Run(Buttons.L1 | Buttons.Square, 0.1).Buttons);
        Assert.Equal(["+65", "-65"], _out.Events);
        _m = new MappingSettings(); // also with a profile that changes nothing
        Assert.Equal(Buttons.L1, Run(Buttons.L1 | Buttons.Square, 0.1).Buttons);
        Run(Buttons.None);
        Assert.Equal(Buttons.Square, Run(Buttons.Square).Buttons);
        Assert.Equal(["+65", "-65"], _out.Events);
    }

    [Fact]
    public void ResetLetsGoOfEverything()
    {
        _m = With(new Combo { Button = Buttons.L2, Action = Num5 });
        Run(Buttons.L2);
        _engine.Reset();
        Assert.Equal(["+65", "-65"], _out.Events);
        Assert.Equal(Buttons.None, _engine.Taken | _engine.Added);
    }

    [Fact]
    public void AnalogTriggersAreTakenAndAddedToo()
    {
        _m = With(new Combo { Hold = Buttons.L1, Button = Buttons.L2, Action = new ButtonAction { Kind = ActionKind.Button, Target = Buttons.R2 } });
        Run(Buttons.L1);
        var game = Run(new ControllerState { Buttons = Buttons.L1 | Buttons.L2, L2 = 180 });
        Assert.Equal((0, 255, Buttons.L1 | Buttons.R2), (game.L2, game.R2, game.Buttons));
    }

    [Theory]
    [InlineData(600, 500, 1300, 560, TouchGesture.SwipeRight)]
    [InlineData(1300, 500, 600, 450, TouchGesture.SwipeLeft)]
    [InlineData(900, 800, 950, 300, TouchGesture.SwipeUp)]
    [InlineData(900, 200, 900, 700, TouchGesture.SwipeDown)]
    public void SwipePressesBriefly(int x0, int y0, int x1, int y1, TouchGesture direction)
    {
        _m = With(Enum.GetValues<TouchGesture>().Where(g => g >= TouchGesture.SwipeUp)
            .Select(g => new Combo { Swipe = g, Action = new ButtonAction { Kind = ActionKind.Key, Key = 0x70 + (int)g } }).ToArray());
        Drag(x0, y0, x1, y1, 0.12);
        Run(Buttons.None, 0.2);
        string key = $"{0x70 + (int)direction:X2}";
        Assert.Equal([$"+{key}", $"-{key}"], _out.Events);
    }

    [Fact]
    public void SwipeCanAlsoPressAControllerButton()
    {
        _m = With(new Combo { Swipe = TouchGesture.SwipeUp, Action = new ButtonAction { Kind = ActionKind.Button, Target = Buttons.DPadUp } });
        Drag(900, 900, 900, 400, 0.1);
        Assert.Equal(Buttons.DPadUp, Virtual().Buttons);
        Assert.Equal(Buttons.None, Run(Buttons.None, 0.1).Buttons);
    }

    [Fact]
    public void SlowOrSlantedOrTwoFingerMovementIsNoSwipe()
    {
        _m = With(Enum.GetValues<TouchGesture>().Where(g => g >= TouchGesture.SwipeUp).Select(g => new Combo { Swipe = g, Action = Num5 }).ToArray());
        Drag(100, 500, 1800, 500, 1.5);
        Run(Buttons.None);
        Drag(400, 200, 1000, 800, 0.12);
        Run(Buttons.None);
        for (int i = 0; i <= 30; i++)
            Run(new ControllerState { Touch1 = new TouchPoint(true, 5, 400 + i * 30, 500), Touch2 = new TouchPoint(true, 6, 900 + i * 30, 500) });
        Drag(400, 500, 1300, 500, 0.12, id: 5); // one of the two stays and moves on
        Assert.Empty(_out.Events);
    }

    [Fact]
    public void AFingerThatRestedFirstCanStillSwipeButOnlyOncePerTouch()
    {
        _m = With(new Combo { Swipe = TouchGesture.SwipeRight, Action = Num5 });
        Drag(300, 500, 320, 500, 1);
        Drag(320, 500, 1000, 500, 0.1);
        Drag(1000, 500, 1800, 500, 0.1);
        Run(Buttons.None, 0.1);
        Assert.Equal(["+65", "-65"], _out.Events);
    }

    [Fact]
    public void SwipeWithAHeldButton()
    {
        _m = With(new Combo { Swipe = TouchGesture.SwipeUp, Action = Num1 }, new Combo { Hold = Buttons.L1, Swipe = TouchGesture.SwipeUp, Action = Num5 });
        Drag(900, 900, 900, 400, 0.1, Buttons.L1);
        Run(Buttons.None, 0.1);
        Drag(900, 900, 900, 400, 0.1);
        Run(Buttons.None, 0.1);
        Assert.Equal(["+65", "-65", "+61", "-61"], _out.Events);
    }

    [Fact]
    public void TouchpadMouseOnlyLeavesSwipesWithAHeldButton()
    {
        _engine.TouchpadIsMouse = true;
        _m = With(new Combo { Swipe = TouchGesture.SwipeRight, Action = Num1 }, new Combo { Hold = Buttons.L1, Swipe = TouchGesture.SwipeRight, Action = Num5 });
        Drag(300, 500, 1000, 500, 0.1);              // moves the mouse
        Drag(1000, 500, 1010, 500, 0.1, Buttons.L1); // that movement doesn't count when L1 follows
        Assert.Empty(_out.Events);
        Drag(1010, 500, 1700, 500, 0.1, Buttons.L1);
        Run(Buttons.None, 0.1);
        Assert.Equal(["+65", "-65"], _out.Events);
    }

    [Fact]
    public void SharedCombosAreCleanedUp()
    {
        var clean = new MappingSettings
        {
            TurboRate = 5000,
            Combos =
            [
                null!,
                new Combo { Button = Buttons.Cross },                                              // no action
                new Combo { Button = Buttons.Cross, Action = null! },
                new Combo { Button = Buttons.Cross | Buttons.Circle, Action = Num5 },
                new Combo { Hold = Buttons.Cross, Button = Buttons.Cross, Action = Num5 },          // holds itself
                new Combo { Swipe = TouchGesture.Finger, Action = Num5 },                           // not a trigger
                new Combo { Swipe = (TouchGesture)99, Action = Num5 },
                new Combo { Button = Buttons.Cross, Action = Num5 with { Key = 9999 } },
                new Combo { Button = Buttons.Cross, Taps = (Taps)8, Action = Num5 },                // kept, as a single press
                new Combo { Swipe = TouchGesture.SwipeUp, Button = Buttons.Cross, Turbo = true, Taps = Taps.Triple, Action = Num5 },
            ],
        }.Sanitized();
        Assert.Equal(25, clean.TurboRate);
        Assert.Equal([new Combo { Button = Buttons.Cross, Action = Num5 }, new Combo { Swipe = TouchGesture.SwipeUp, Action = Num5 }], clean.Combos);
        Assert.Equal(MappingSettings.MaxCombos, new MappingSettings { Combos = Enumerable.Repeat(clean.Combos[0], 500).ToList() }.Sanitized().Combos.Count);
        Assert.Empty((new MappingSettings { Combos = null! }).Sanitized().Combos);
    }

    [Fact]
    public void SurvivesTheProfileFile()
    {
        var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var m = With(new Combo { HoldFinger = true, Button = Buttons.Circle, Taps = Taps.Double, Turbo = true, Action = Num1 }, new Combo { Hold = Buttons.L1, Swipe = TouchGesture.SwipeUp, Action = Num5 });
        string text = JsonSerializer.Serialize(m, json);
        Assert.Contains("SwipeUp", text);
        Assert.Equal(m.Combos, JsonSerializer.Deserialize<MappingSettings>(text, json)!.Sanitized().Combos);
        Assert.Empty(JsonSerializer.Deserialize<MappingSettings>("""{ "LeftStick": "Wasd" }""", json)!.Sanitized().Combos); // profiles up to 2.0
    }
}
