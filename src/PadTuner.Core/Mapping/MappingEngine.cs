using PadTuner.Core.Mouse;

namespace PadTuner.Core.Mapping;

/// <summary>
/// Applies a <see cref="MappingSettings"/>: <see cref="Transform"/> rewrites the input for the virtual
/// controller, <see cref="Process"/> turns button presses and stick movement into keys, mouse input and
/// special actions. Several sources can hold the same key; it is released when the last one lets go.
/// Combinations are recognised in <see cref="Process"/>, so call it before <see cref="Transform"/> for each report.
/// </summary>
public sealed class MappingEngine
{
    private const double StickKeyPress = 0.5;    // stick → keys: press beyond half way ...
    private const double StickKeyRelease = 0.4;  // ... release a little earlier, so it doesn't flicker
    private const double StickMouseDeadzone = 0.15;
    private const double StickAxisSnap = 0.05;
    private const double MaxStickStep = 0.05;    // seconds; no mouse jump after a pause in the reports
    private const int ButtonCount = 19;
    private const double TapTime = 0.35;         // from one press to the next of a double or triple tap
    private const double SwipePress = 0.06;      // a swipe presses its key or button this long, so games notice it

    private readonly IKeyboardOutput _keyboard;
    private readonly IMouseOutput _mouse;
    private readonly Dictionary<int, int> _keyHolds = [];
    private readonly Dictionary<MouseButton, int> _mouseHolds = [];
    private readonly bool[] _stickKeys = new bool[8]; // left stick up/down/left/right, then the right stick
    private readonly double[] _fraction = new double[4];
    private Buttons _lastButtons;
    private MappingSettings? _settings;

    /// <summary>A combination that is active right now.</summary>
    private sealed class Running(Combo combo, double start)
    {
        public readonly Combo Combo = combo;
        public readonly double Start = start;
        public bool On;
    }

    private readonly List<Running> _running = [];
    private readonly SwipeDetector _swipes = new();
    private double _now;
    private Buttons _down;       // physically pressed in the last report
    private Buttons _swipeHolds;
    private Buttons _tapButton;
    private double _tapStart;
    private int _taps;

    public MappingEngine(IKeyboardOutput keyboard, IMouseOutput mouse)
    {
        _keyboard = keyboard;
        _mouse = mouse;
    }

    /// <summary>Raised when a button mapped to a special action is pressed (on the calling thread).</summary>
    public event Action<SpecialAction>? Special;

    /// <summary>The touchpad moves the mouse: then only swipes with a held button count, or every movement would be one.</summary>
    public bool TouchpadIsMouse { get; set; }

    /// <summary>Buttons that triggered a combination and do nothing else until they are released.</summary>
    public Buttons Taken { get; private set; }

    /// <summary>Buttons the virtual controller gets from combinations.</summary>
    public Buttons Added { get; private set; }

    /// <summary>The input as the virtual controller should see it.</summary>
    /// <param name="taken">See <see cref="Taken"/>.</param>
    /// <param name="added">See <see cref="Added"/>.</param>
    public static ControllerState Transform(ControllerState s, MappingSettings m, Buttons taken = Buttons.None, Buttons added = Buttons.None)
    {
        if (m.IsEmpty && taken == Buttons.None && added == Buttons.None)
            return s;

        byte l2 = m.For(Buttons.L2).TakesButton || (taken & Buttons.L2) != 0 ? (byte)0 : s.L2;
        byte r2 = m.For(Buttons.R2).TakesButton || (taken & Buttons.R2) != 0 ? (byte)0 : s.R2;
        var buttons = added;
        if ((added & Buttons.L2) != 0) l2 = 255;
        if ((added & Buttons.R2) != 0) r2 = 255;
        for (int i = 0; i < ButtonCount; i++)
        {
            var button = (Buttons)(1u << i);
            if ((s.Buttons & ~taken & button) == 0)
                continue;
            var action = m.For(button);
            if (action.Kind == ActionKind.Default)
            {
                buttons |= button;
            }
            else if (action.Kind == ActionKind.Button)
            {
                buttons |= action.Target;
                if (action.Target == Buttons.L2) l2 = 255;
                if (action.Target == Buttons.R2) r2 = 255;
            }
        }

        bool leftFree = m.LeftStick == StickMode.Default, rightFree = m.RightStick == StickMode.Default;
        return s with
        {
            Buttons = buttons,
            L2 = l2,
            R2 = r2,
            LeftX = leftFree ? s.LeftX : (byte)128,
            LeftY = leftFree ? s.LeftY : (byte)128,
            RightX = rightFree ? s.RightX : (byte)128,
            RightY = rightFree ? s.RightY : (byte)128,
        };
    }

    /// <param name="seconds">Time since the previous report.</param>
    public void Process(ControllerState s, MappingSettings m, double seconds)
    {
        _now += seconds;
        if (!ReferenceEquals(m, _settings))
        {
            // New mapping (e.g. a profile switch): let go of everything the old one held. Buttons that
            // are still down stay "known", so they only act under the new mapping after being pressed
            // again – otherwise a button mapped to "next profile" would switch again on every report.
            ReleaseAll();
            _settings = m;
            _swipeHolds = m.SwipeHolds;
        }

        var pressed = s.Buttons & ~_down;
        _down = s.Buttons;
        Taken &= s.Buttons;
        if (m.Combos.Count > 0)
            ProcessCombos(s, m, pressed);
        var buttons = s.Buttons & ~Taken;

        foreach (var (button, action) in m.Buttons)
        {
            bool down = (buttons & button) != 0;
            if (down == ((_lastButtons & button) != 0))
                continue;
            if (action.Kind == ActionKind.Special && down)
                Special?.Invoke(action.Special);
            else
                Act(action, down);
        }
        _lastButtons = buttons;

        seconds = Math.Min(seconds, MaxStickStep);
        Stick(Deadzones.NormalizeStick(s.LeftX, s.LeftY), m.LeftStick, 0, m.StickMouseSpeed, seconds);
        Stick(Deadzones.NormalizeStick(s.RightX, s.RightY), m.RightStick, 1, m.StickMouseSpeed, seconds);
    }

    private void ProcessCombos(ControllerState s, MappingSettings m, Buttons pressed)
    {
        // Running ones: end or repeat.
        for (int i = _running.Count - 1; i >= 0; i--)
        {
            var r = _running[i];
            double time = _now - r.Start;
            if (r.Combo.IsSwipe ? time >= SwipePress : (s.Buttons & r.Combo.Button) == 0)
            {
                Switch(r, false);
                _running.RemoveAt(i);
            }
            else if (r.Combo.Turbo)
            {
                Switch(r, time * m.TurboRate % 1 < 0.5);
            }
        }

        // New ones by button. Earlier taps of a double or triple tap work as usual, so nothing is delayed.
        for (int i = 0; pressed != 0 && i < ButtonCount; i++)
        {
            var button = (Buttons)(1u << i);
            if ((pressed & button) == 0)
                continue;
            _taps = button == _tapButton && _now - _tapStart <= TapTime ? _taps + 1 : 1;
            _tapButton = button;
            _tapStart = _now;

            if (Best(m, s, c => c.Button == button && !c.IsSwipe && (int)c.Taps == _taps) is Combo combo)
            {
                Taken |= button;
                Start(combo);
                if (Best(m, s, c => c.Button == button && !c.IsSwipe && (int)c.Taps > _taps) == null)
                    _tapButton = Buttons.None; // the next press starts counting again
            }
        }

        // New ones by swipe
        // The touchpad mouse needs the touchpad for itself until a button for swipes is held; what the
        // finger did before that doesn't count.
        var swipe = TouchGesture.None;
        if (TouchpadIsMouse && (s.Buttons & _swipeHolds) == 0)
            _swipes.Reset();
        else
            swipe = _swipes.Update(s, _now);
        if (swipe != TouchGesture.None
            && Best(m, s, c => c.Swipe == swipe && (c.Hold != Buttons.None || !TouchpadIsMouse)) is Combo swiped)
            Start(swiped);

        Added = Buttons.None;
        foreach (var r in _running)
            if (r.On && r.Combo.Action.Kind == ActionKind.Button)
                Added |= r.Combo.Action.Target;
    }

    /// <summary>The first match whose held button or finger is there; one without anything to hold only counts if there is no other.</summary>
    private static Combo? Best(MappingSettings m, ControllerState s, Func<Combo, bool> matches)
    {
        Combo? plain = null;
        foreach (var c in m.Combos)
        {
            if (!matches(c))
                continue;
            if (c.Hold == Buttons.None && !c.HoldFinger)
                plain ??= c;
            else if (c.HoldFinger ? s.Touch1.Active || s.Touch2.Active : (s.Buttons & c.Hold) != 0)
                return c;
        }
        return plain;
    }

    private void Start(Combo combo)
    {
        if (combo.Action.Kind == ActionKind.Special)
        {
            Special?.Invoke(combo.Action.Special); // once, also with turbo
            return;
        }
        var running = new Running(combo, _now);
        _running.Add(running);
        Switch(running, true);
    }

    private void Switch(Running r, bool on)
    {
        if (r.On == on)
            return;
        r.On = on;
        Act(r.Combo.Action, on);
    }

    private void Act(ButtonAction action, bool down)
    {
        if (action.Kind == ActionKind.Key)
            PressKey(action, down);
        else if (action.Kind == ActionKind.Mouse)
            MouseAct(action.Mouse, down);
    }

    /// <summary>Lets go of every key and mouse button and forgets the controller state (e.g. on disconnect).</summary>
    public void Reset()
    {
        ReleaseAll();
        _lastButtons = _down = Taken = Buttons.None;
        _settings = null;
    }

    private void ReleaseAll()
    {
        foreach (int key in _keyHolds.Keys.ToList())
            _keyboard.Key(key, false);
        foreach (var button in _mouseHolds.Keys.ToList())
            _mouse.Button(button, false);
        _keyHolds.Clear();
        _mouseHolds.Clear();
        _running.Clear();
        _swipes.Reset();
        _tapButton = Added = Buttons.None;
        Array.Clear(_stickKeys);
        Array.Clear(_fraction);
    }

    private void PressKey(ButtonAction a, bool down)
    {
        (KeyModifiers Flag, int Key)[] modifiers =
            [(KeyModifiers.Ctrl, VirtualKeys.Ctrl), (KeyModifiers.Shift, VirtualKeys.Shift), (KeyModifiers.Alt, VirtualKeys.Alt), (KeyModifiers.Win, VirtualKeys.LeftWin)];
        if (down)
        {
            foreach (var (flag, key) in modifiers)
                if (a.Modifiers.HasFlag(flag))
                    Hold(key, true);
            Hold(a.Key, true);
        }
        else
        {
            Hold(a.Key, false);
            foreach (var (flag, key) in modifiers.Reverse())
                if (a.Modifiers.HasFlag(flag))
                    Hold(key, false);
        }
    }

    private void Hold(int key, bool down)
    {
        if (key == 0)
            return;
        _keyHolds.TryGetValue(key, out int count);
        if (down)
        {
            _keyHolds[key] = count + 1;
            if (count == 0)
                _keyboard.Key(key, true);
        }
        else if (count > 0)
        {
            if (count == 1)
            {
                _keyHolds.Remove(key);
                _keyboard.Key(key, false);
            }
            else
            {
                _keyHolds[key] = count - 1;
            }
        }
    }

    private void MouseAct(MouseAction action, bool down)
    {
        if (action is MouseAction.WheelUp or MouseAction.WheelDown)
        {
            if (down)
                _mouse.Wheel(action == MouseAction.WheelUp ? 120 : -120);
            return;
        }
        var button = action switch
        {
            MouseAction.RightClick => MouseButton.Right,
            MouseAction.MiddleClick => MouseButton.Middle,
            _ => MouseButton.Left,
        };
        _mouseHolds.TryGetValue(button, out int count);
        if (down)
        {
            _mouseHolds[button] = count + 1;
            if (count == 0)
                _mouse.Button(button, true);
        }
        else if (count == 1)
        {
            _mouseHolds.Remove(button);
            _mouse.Button(button, false);
        }
        else if (count > 1)
        {
            _mouseHolds[button] = count - 1;
        }
    }

    private void Stick(StickVector v, StickMode mode, int index, double speed, double seconds)
    {
        switch (mode)
        {
            case StickMode.Wasd:
                StickKeys(v, index, VirtualKeys.W, VirtualKeys.S, VirtualKeys.A, VirtualKeys.D);
                break;
            case StickMode.ArrowKeys:
                StickKeys(v, index, VirtualKeys.Up, VirtualKeys.Down, VirtualKeys.Left, VirtualKeys.Right);
                break;
            case StickMode.Mouse:
                StickMouse(v, index, speed, seconds);
                break;
        }
    }

    private void StickKeys(StickVector v, int index, int up, int down, int left, int right)
    {
        // Stick Y grows downwards, like on the DualSense.
        (double Value, int Key)[] directions = [(-v.Y, up), (v.Y, down), (-v.X, left), (v.X, right)];
        for (int i = 0; i < 4; i++)
        {
            ref bool held = ref _stickKeys[index * 4 + i];
            bool press = directions[i].Value > (held ? StickKeyRelease : StickKeyPress);
            if (press != held)
            {
                held = press;
                Hold(directions[i].Key, press);
            }
        }
    }

    private void StickMouse(StickVector v, int index, double speed, double seconds)
    {
        double length = v.Length;
        if (length < StickMouseDeadzone)
            return;
        double amount = Math.Min(1, (length - StickMouseDeadzone) / (1 - StickMouseDeadzone));
        double pixels = speed * amount * amount * seconds;   // squared: fine aiming near the centre

        // An axis that barely moves (the resting value 128 isn't exactly centre) is treated as 0,
        // so pushing straight sideways doesn't creep up or down.
        double x = Math.Abs(v.X) < StickAxisSnap ? 0 : v.X;
        double y = Math.Abs(v.Y) < StickAxisSnap ? 0 : v.Y;
        ref double fx = ref _fraction[index * 2];
        ref double fy = ref _fraction[index * 2 + 1];
        fx += x / length * pixels;
        fy += y / length * pixels;
        int dx = (int)fx, dy = (int)fy;
        fx -= dx;
        fy -= dy;
        _mouse.Move(dx, dy);
    }
}
