using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using PadTuner.Core;
using PadTuner.Core.Mapping;
using MouseAction = PadTuner.Core.Mapping.MouseAction;

namespace PadTuner.App;

/// <summary>Something that can be chosen for a button or combination on the "Buttons" tab.</summary>
public abstract class ActionRow : ObservableObject
{
    private ActionKind _kind;
    private Buttons _target;
    private int _key;
    private KeyModifiers _modifiers;
    private MouseAction _mouse;
    private SpecialAction _special;
    private bool _isCapturing;

    protected ActionRow(Buttons target) => _target = target;

    /// <summary>Raised when the row's action changed.</summary>
    public event Action? Changed;

    protected void OnChanged() => Changed?.Invoke();

    public ActionKind Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            OnPropertyChanged(nameof(UsesTarget));
            OnPropertyChanged(nameof(UsesKey));
            OnPropertyChanged(nameof(UsesMouse));
            OnPropertyChanged(nameof(UsesSpecial));
            OnPropertyChanged(nameof(IsChanged));
            Changed?.Invoke();
        }
    }

    public Buttons Target { get => _target; set { if (Set(ref _target, value)) Changed?.Invoke(); } }
    public MouseAction Mouse { get => _mouse; set { if (Set(ref _mouse, value)) Changed?.Invoke(); } }
    public SpecialAction Special { get => _special; set { if (Set(ref _special, value)) Changed?.Invoke(); } }

    public bool UsesTarget => Kind == ActionKind.Button;
    public bool UsesKey => Kind == ActionKind.Key;
    public bool UsesMouse => Kind == ActionKind.Mouse;
    public bool UsesSpecial => Kind == ActionKind.Special;
    public bool IsChanged => Kind != ActionKind.Default;

    public bool IsCapturing
    {
        get => _isCapturing;
        set { if (Set(ref _isCapturing, value)) OnPropertyChanged(nameof(KeyText)); }
    }

    public string KeyText => IsCapturing ? Loc.Get("Mapping_PressKey")
        : _key == 0 ? Loc.Get("Mapping_ChooseKey")
        : KeyNames.Format(_key, _modifiers);

    public void SetKey(int key, KeyModifiers modifiers)
    {
        _key = key;
        _modifiers = modifiers;
        IsCapturing = false;
        OnPropertyChanged(nameof(KeyText));
        Changed?.Invoke();
    }

    public void RefreshTexts() => OnPropertyChanged(nameof(KeyText));

    /// <summary>The action, or null when nothing (complete) is chosen.</summary>
    public virtual ButtonAction? ToAction() => Kind switch
    {
        ActionKind.Default => null,
        ActionKind.Key when _key == 0 => null, // no key chosen yet
        _ => new ButtonAction { Kind = Kind, Target = Target, Key = _key, Modifiers = _modifiers, Mouse = Mouse, Special = Special },
    };

    protected void Apply(ButtonAction? a, Buttons defaultTarget)
    {
        _target = a?.Kind == ActionKind.Button ? a.Target : defaultTarget;
        _key = a?.Key ?? 0;
        _modifiers = a?.Modifiers ?? KeyModifiers.None;
        _mouse = a?.Mouse ?? MouseAction.LeftClick;
        _special = a?.Special ?? SpecialAction.ToggleMicMute;
        _isCapturing = false;
        _kind = a?.Kind ?? ActionKind.Default;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>One controller button on the "Buttons" tab.</summary>
public sealed class ButtonMappingRow(Buttons button) : ActionRow(button)
{
    private bool _isAvailable = true;

    public Buttons Button { get; } = button;

    /// <summary>False when the connected controller doesn't have this button; its action is kept.</summary>
    public bool IsAvailable { get => _isAvailable; set => Set(ref _isAvailable, value); }

    public override ButtonAction? ToAction() => Kind == ActionKind.Button && Target == Button ? null : base.ToAction();

    public void Apply(ButtonAction? a) => Apply(a, Button);
}

/// <summary>
/// One combination on the "Buttons" tab. What to hold and what triggers it are single lists of buttons
/// and touchpad gestures, so both are kept as enum values of either type.
/// </summary>
public sealed class ComboRow : ActionRow
{
    private Enum _hold;
    private Enum _trigger;
    private Taps _taps;
    private bool _turbo;

    public ComboRow(Combo combo) : base(Buttons.Cross)
    {
        _hold = combo.HoldFinger ? TouchGesture.Finger : combo.Hold;
        _trigger = combo.IsSwipe ? combo.Swipe : combo.Button;
        _taps = combo.Taps;
        _turbo = combo.Turbo;
        Apply(combo.Action, combo.IsSwipe ? Buttons.Cross : combo.Button);
    }

    public Enum Hold { get => _hold; set { if (value != null && Set(ref _hold, value)) Refresh(); } }
    public Enum Trigger { get => _trigger; set { if (value != null && Set(ref _trigger, value)) Refresh(); } }
    public Taps Taps { get => _taps; set { if (Set(ref _taps, value)) OnChanged(); } }
    public bool Turbo { get => _turbo; set { if (Set(ref _turbo, value)) OnChanged(); } }

    /// <summary>Taps and turbo only exist for buttons.</summary>
    public bool IsButton => Trigger is Buttons;

    /// <summary>The chosen parts can't work together, e.g. holding and pressing the same button.</summary>
    public bool IsImpossible => Trigger.Equals(Hold) || (Trigger is TouchGesture && Hold is TouchGesture);

    /// <summary>The combination, or null while something is missing or impossible.</summary>
    public Combo? ToCombo()
    {
        if (IsImpossible || ToAction() is not ButtonAction action)
            return null;
        return new Combo
        {
            Hold = Hold is Buttons hold ? hold : Buttons.None,
            HoldFinger = Hold is TouchGesture.Finger,
            Button = Trigger is Buttons button ? button : Buttons.None,
            Swipe = Trigger is TouchGesture swipe ? swipe : TouchGesture.None,
            Taps = IsButton ? Taps : Taps.Single,
            Turbo = IsButton && Turbo,
            Action = action,
        };
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsButton));
        OnPropertyChanged(nameof(IsImpossible));
        OnChanged();
    }
}

/// <summary>The "Buttons" tab: what each button and stick does. Part of a profile.</summary>
public sealed class MappingViewModel : ObservableObject
{
    private MappingSettings _settings = new();
    private StickMode _leftStick;
    private StickMode _rightStick;
    private int _stickSpeed = 40;
    private int _turboRate = 10;
    private bool _applying;
    private ActionRow? _capturing;

    // Order on the tab: face buttons, shoulders, sticks, d-pad, centre buttons.
    private static readonly Buttons[] Order =
    [
        Buttons.Cross, Buttons.Circle, Buttons.Square, Buttons.Triangle,
        Buttons.L1, Buttons.R1, Buttons.L2, Buttons.R2, Buttons.L3, Buttons.R3,
        Buttons.DPadUp, Buttons.DPadDown, Buttons.DPadLeft, Buttons.DPadRight,
        Buttons.Options, Buttons.Create, Buttons.PS, Buttons.TouchpadClick, Buttons.Mute,
    ];

    public MappingViewModel()
    {
        Rows = new ObservableCollection<ButtonMappingRow>(Order.Select(b => new ButtonMappingRow(b)));
        foreach (var row in Rows)
            row.Changed += Push;
        Loc.Instance.PropertyChanged += (_, _) =>
        {
            foreach (var row in Rows.Concat<ActionRow>(Combos))
                row.RefreshTexts();
        };
    }

    public ObservableCollection<ButtonMappingRow> Rows { get; }

    public ObservableCollection<ComboRow> Combos { get; } = [];
    public bool HasCombos => Combos.Count > 0;
    public bool CanAddCombo => Combos.Count < MappingSettings.MaxCombos;

    public static IReadOnlyList<ActionKind> Kinds { get; } = Enum.GetValues<ActionKind>();
    public static IReadOnlyList<ActionKind> ComboKinds { get; } = Kinds.Where(k => k != ActionKind.Default).ToList();
    public static IReadOnlyList<Enum> Holds { get; } = [Buttons.None, .. Order.Cast<Enum>(), TouchGesture.Finger];
    public static IReadOnlyList<Enum> Triggers { get; } =
        [.. Order.Cast<Enum>(), TouchGesture.SwipeUp, TouchGesture.SwipeDown, TouchGesture.SwipeLeft, TouchGesture.SwipeRight];
    public static IReadOnlyList<Taps> TapCounts { get; } = Enum.GetValues<Taps>();
    public static IReadOnlyList<Buttons> Targets { get; } = Order.Where(b => b != Buttons.Mute).ToList();
    public static IReadOnlyList<MouseAction> MouseActions { get; } = Enum.GetValues<MouseAction>();
    public static IReadOnlyList<SpecialAction> SpecialActions { get; } = Enum.GetValues<SpecialAction>();
    public static IReadOnlyList<StickMode> StickModes { get; } = Enum.GetValues<StickMode>();

    public void SetAvailable(Buttons buttons)
    {
        foreach (var row in Rows)
            row.IsAvailable = (buttons & row.Button) != 0;
    }

    public StickMode LeftStick { get => _leftStick; set { if (Set(ref _leftStick, value)) Push(); } }
    public StickMode RightStick { get => _rightStick; set { if (Set(ref _rightStick, value)) Push(); } }

    /// <summary>Stick-as-mouse speed, 1–100 (× 30 pixels per second at full deflection).</summary>
    public int StickSpeed { get => _stickSpeed; set { if (Set(ref _stickSpeed, Math.Clamp(value, 1, 100))) Push(); } }

    /// <summary>Presses per second of combinations with turbo.</summary>
    public int TurboRate { get => _turboRate; set { if (Set(ref _turboRate, Math.Clamp(value, MappingSettings.MinTurboRate, MappingSettings.MaxTurboRate))) Push(); } }

    /// <summary>A new entry to fill in; it counts once an action is chosen.</summary>
    public void AddCombo()
    {
        if (CanAddCombo)
            Add(new Combo { Hold = Buttons.L1, Button = Buttons.Square, Action = new ButtonAction { Kind = ActionKind.Key } });
    }

    public void RemoveCombo(ComboRow row)
    {
        if (_capturing == row)
            StopCapture();
        row.Changed -= Push;
        Combos.Remove(row);
        CombosChanged();
        Push();
    }

    private void Add(Combo combo)
    {
        var row = new ComboRow(combo);
        row.Changed += Push;
        Combos.Add(row);
        CombosChanged();
    }

    private void CombosChanged()
    {
        OnPropertyChanged(nameof(HasCombos));
        OnPropertyChanged(nameof(CanAddCombo));
    }

    public MappingSettings Settings => _settings;

    /// <summary>Raised when the user changed something.</summary>
    public event Action? Changed;

    public bool IsCapturing => _capturing != null;

    /// <summary>The next key pressed in the window goes to this row; clicking the row again cancels.</summary>
    public void StartCapture(ActionRow row)
    {
        bool cancel = _capturing == row;
        StopCapture();
        if (cancel)
            return;
        _capturing = row;
        row.IsCapturing = true;
    }

    public void CaptureKey(int virtualKey, KeyModifiers modifiers)
    {
        var row = _capturing;
        _capturing = null;
        row?.SetKey(virtualKey, modifiers);
    }

    public void StopCapture()
    {
        if (_capturing != null)
            _capturing.IsCapturing = false;
        _capturing = null;
    }

    /// <summary>Quick setup: the Mic button mutes the Windows microphone, the mic LED shows the state.</summary>
    public void UseMicButtonForMute()
    {
        var row = Rows.First(r => r.Button == Buttons.Mute);
        row.Special = SpecialAction.ToggleMicMute;
        row.Kind = ActionKind.Special;
    }

    public void ResetAll() => Apply(new MappingSettings());

    public void Apply(MappingSettings settings)
    {
        settings = settings.Sanitized(); // profile files can be edited by hand
        _applying = true;
        StopCapture();
        foreach (var row in Rows)
            row.Apply(settings.Buttons.TryGetValue(row.Button, out var action) ? action : null);
        foreach (var row in Combos)
            row.Changed -= Push;
        Combos.Clear();
        foreach (var combo in settings.Combos)
            Add(combo);
        _turboRate = settings.TurboRate;
        _leftStick = settings.LeftStick;
        _rightStick = settings.RightStick;
        _stickSpeed = (int)Math.Clamp(Math.Round(settings.StickMouseSpeed / 30), 1, 100);
        _applying = false;
        _settings = settings;
        OnPropertyChanged(string.Empty);
        Changed?.Invoke();
    }

    private void Push()
    {
        if (_applying)
            return;
        var buttons = new Dictionary<Buttons, ButtonAction>();
        foreach (var row in Rows)
            if (row.ToAction() is ButtonAction action)
                buttons[row.Button] = action;
        _settings = new MappingSettings
        {
            Buttons = buttons,
            Combos = Combos.Select(c => c.ToCombo()).OfType<Combo>().ToList(),
            TurboRate = TurboRate,
            LeftStick = LeftStick,
            RightStick = RightStick,
            StickMouseSpeed = StickSpeed * 30,
        };
        OnPropertyChanged(nameof(Settings));
        Changed?.Invoke();
    }
}

/// <summary>Readable names for keys, e.g. "Ctrl+Shift+M" or "Space".</summary>
public static class KeyNames
{
    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    public static string Format(int virtualKey, KeyModifiers modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(KeyModifiers.Win)) parts.Add("Win");
        parts.Add(Name(virtualKey));
        return string.Join("+", parts);
    }

    private static string Name(int virtualKey)
    {
        var key = KeyInterop.KeyFromVirtualKey(virtualKey);
        string name = key.ToString();
        if (name.StartsWith("Oem", StringComparison.Ordinal) || name.StartsWith("Abnt", StringComparison.Ordinal))
        {
            // Punctuation keys: show the character printed on the key in the current layout.
            char c = (char)(MapVirtualKey((uint)virtualKey, 2) & 0x7FFF);
            if (c > ' ')
                return c.ToString().ToUpperInvariant();
        }
        return key switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            Key.Return => "Enter",
            Key.Escape => "Esc",
            Key.Back => "Backspace",
            Key.Capital => "Caps Lock",
            Key.Prior => "Page Up",
            Key.Next => "Page Down",
            Key.LeftCtrl or Key.RightCtrl => "Ctrl",
            Key.LeftShift or Key.RightShift => "Shift",
            Key.LeftAlt or Key.RightAlt => "Alt",
            Key.LWin or Key.RWin => "Win",
            _ => name,
        };
    }
}
