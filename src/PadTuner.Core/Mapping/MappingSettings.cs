using System.Text.Json.Serialization;

namespace PadTuner.Core.Mapping;

/// <summary>What a controller button does.</summary>
public enum ActionKind
{
    /// <summary>Unchanged: the virtual controller gets the button as usual.</summary>
    Default,
    /// <summary>The virtual controller doesn't get the button.</summary>
    Disabled,
    /// <summary>The virtual controller gets another button instead.</summary>
    Button,
    Key,
    Mouse,
    Special,
}

public enum MouseAction
{
    LeftClick,
    RightClick,
    MiddleClick,
    WheelUp,
    WheelDown,
}

public enum SpecialAction
{
    ToggleMicMute,
    NextProfile,
    TurnOffController,
}

[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
    Win = 8,
}

public enum StickMode
{
    Default,
    Mouse,
    Wasd,
    ArrowKeys,
}

public sealed record ButtonAction
{
    public ActionKind Kind { get; init; }

    /// <summary>For <see cref="ActionKind.Button"/>: the button the virtual controller gets.</summary>
    public Buttons Target { get; init; }

    /// <summary>For <see cref="ActionKind.Key"/>: virtual-key code plus the modifiers held with it.</summary>
    public int Key { get; init; }
    public KeyModifiers Modifiers { get; init; }

    public MouseAction Mouse { get; init; }
    public SpecialAction Special { get; init; }

    /// <summary>True when the virtual controller should not see the original button.</summary>
    [JsonIgnore]
    public bool TakesButton => Kind != ActionKind.Default;
}

/// <summary>Button and stick mapping, part of a profile.</summary>
public sealed record MappingSettings
{
    /// <summary>Only buttons that do something other than <see cref="ActionKind.Default"/> are listed.</summary>
    public Dictionary<Buttons, ButtonAction> Buttons { get; init; } = [];

    public const int MaxCombos = 50;
    public const int MinTurboRate = 2, MaxTurboRate = 25;

    public IReadOnlyList<Combo> Combos { get; init; } = [];

    /// <summary>Presses per second of combinations with turbo.</summary>
    public int TurboRate { get; init; } = 10;

    public StickMode LeftStick { get; init; }
    public StickMode RightStick { get; init; }

    /// <summary>Mouse speed of a stick in mouse mode, in pixels per second at full deflection.</summary>
    public double StickMouseSpeed { get; init; } = 1200;

    [JsonIgnore]
    public bool IsEmpty => Buttons.Count == 0 && Combos.Count == 0 && LeftStick == StickMode.Default && RightStick == StickMode.Default;

    public ButtonAction For(Buttons button) =>
        Buttons.TryGetValue(button, out var action) ? action : Default;

    /// <summary>
    /// A copy that is safe to use when the settings come from a file someone shared: unknown buttons,
    /// impossible key codes and missing values are dropped, the mouse speed is limited.
    /// </summary>
    public MappingSettings Sanitized()
    {
        var buttons = new Dictionary<Buttons, ButtonAction>();
        foreach (var (button, action) in Buttons ?? [])
        {
            if (IsSingleButton(button) && Clean(action) is ButtonAction clean)
                buttons[button] = clean;
        }
        var combos = new List<Combo>();
        foreach (var c in Combos ?? [])
        {
            if (combos.Count == MaxCombos)
                break;
            if (c == null || Clean(c.Action) is not ButtonAction action || action.Kind == ActionKind.Default)
                continue;
            if (c.Hold != Core.Buttons.None && !IsSingleButton(c.Hold))
                continue;
            if (Enum.IsDefined(c.Swipe) && c.IsSwipe)
                combos.Add(new Combo { Hold = c.Hold, Swipe = c.Swipe, Action = action });
            else if (IsSingleButton(c.Button) && c.Button != c.Hold)
                combos.Add(c with
                {
                    HoldFinger = c.HoldFinger && c.Hold == Core.Buttons.None,
                    Swipe = TouchGesture.None,
                    Taps = Enum.IsDefined(c.Taps) ? c.Taps : Taps.Single,
                    Action = action,
                });
        }
        return this with
        {
            Buttons = buttons,
            Combos = combos,
            TurboRate = Math.Clamp(TurboRate, MinTurboRate, MaxTurboRate),
            LeftStick = Enum.IsDefined(LeftStick) ? LeftStick : StickMode.Default,
            RightStick = Enum.IsDefined(RightStick) ? RightStick : StickMode.Default,
            StickMouseSpeed = double.IsFinite(StickMouseSpeed) ? Math.Clamp(StickMouseSpeed, 30, 3000) : 1200,
        };
    }

    /// <summary>The action if it makes sense, otherwise null.</summary>
    private static ButtonAction? Clean(ButtonAction? action)
    {
        if (action == null || !Enum.IsDefined(action.Kind))
            return null;
        if (action.Kind == ActionKind.Key && action.Key is < 1 or > 254)
            return null;
        if (action.Kind == ActionKind.Button && !IsSingleButton(action.Target))
            return null;
        return action with { Modifiers = action.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Win) };
    }

    private static bool IsSingleButton(Buttons b) =>
        b != Core.Buttons.None && ((uint)b & ((uint)b - 1)) == 0 && (uint)b <= (uint)Core.Buttons.DPadLeft;

    public bool Uses(SpecialAction special) =>
        Buttons.Values.Concat(Combos.Select(c => c.Action)).Any(a => a.Kind == ActionKind.Special && a.Special == special);

    /// <summary>Buttons that turn touchpad movement into swipes while they are held.</summary>
    [JsonIgnore]
    public Buttons SwipeHolds => Combos.Where(c => c.IsSwipe).Aggregate(Core.Buttons.None, (all, c) => all | c.Hold);

    private static readonly ButtonAction Default = new();
}
