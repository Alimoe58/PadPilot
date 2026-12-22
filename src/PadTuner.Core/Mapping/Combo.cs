namespace PadTuner.Core.Mapping;

public enum TouchGesture
{
    None,
    /// <summary>A finger rests on the touchpad; only something to hold, not a trigger.</summary>
    Finger,
    SwipeUp,
    SwipeDown,
    SwipeLeft,
    SwipeRight,
}

/// <summary>How often a button has to be pressed quickly in a row; the last press may be held.</summary>
public enum Taps
{
    Single = 1,
    Double = 2,
    Triple = 3,
}

/// <summary>
/// A combination: optionally hold something, then press a button (once or several times) or swipe over
/// the touchpad. While it runs, the trigger button does nothing else; the held button keeps its own function.
/// </summary>
public sealed record Combo
{
    /// <summary>Button to hold, or None.</summary>
    public Buttons Hold { get; init; }

    /// <summary>A finger has to rest on the touchpad (instead of <see cref="Hold"/>).</summary>
    public bool HoldFinger { get; init; }

    /// <summary>The button that triggers it; None for a swipe.</summary>
    public Buttons Button { get; init; }
    public TouchGesture Swipe { get; init; }

    public Taps Taps { get; init; } = Taps.Single;

    /// <summary>Repeats the action quickly while the trigger is held.</summary>
    public bool Turbo { get; init; }

    public ButtonAction Action { get; init; } = new();

    public bool IsSwipe => Swipe >= TouchGesture.SwipeUp;
}

/// <summary>Recognises a quick swipe with one finger. One swipe per touch.</summary>
public sealed class SwipeDetector
{
    // In touchpad units (1920 × 1080): about 11 mm sideways or 6 mm up/down on a DualSense, within a quarter of a second.
    private const double MinX = 420, MinY = 280;
    private const double Window = 0.25;
    private const double Straightness = 1.5;

    private readonly Queue<(double Time, int X, int Y)> _trail = new();
    private byte _id;
    private bool _touching;
    private bool _done;

    public TouchGesture Update(ControllerState s, double now)
    {
        // The finger that came first may be in either slot after the other one was lifted.
        var finger = s.Touch1.Active ? s.Touch1 : s.Touch2;
        if (!finger.Active)
        {
            _touching = false;
            _trail.Clear();
            return TouchGesture.None;
        }
        if (!_touching)
        {
            _touching = true;
            _done = false;
            _id = finger.Id;
        }
        if ((s.Touch1.Active && s.Touch2.Active) || finger.Id != _id)
            _done = true; // two fingers scroll or pinch; wait until both are gone
        if (_done)
            return TouchGesture.None;

        while (_trail.Count > 0 && now - _trail.Peek().Time > Window)
            _trail.Dequeue();
        _trail.Enqueue((now, finger.X, finger.Y));
        var start = _trail.Peek();
        double dx = finger.X - start.X, dy = finger.Y - start.Y;
        var gesture =
            Math.Abs(dx) >= MinX && Math.Abs(dx) >= Straightness * Math.Abs(dy) ? (dx > 0 ? TouchGesture.SwipeRight : TouchGesture.SwipeLeft) :
            Math.Abs(dy) >= MinY && Math.Abs(dy) >= Straightness * Math.Abs(dx) ? (dy > 0 ? TouchGesture.SwipeDown : TouchGesture.SwipeUp) :
            TouchGesture.None;
        _done = gesture != TouchGesture.None;
        return gesture;
    }

    public void Reset()
    {
        _touching = false;
        _trail.Clear();
    }
}
