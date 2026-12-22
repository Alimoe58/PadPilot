using PadTuner.App;
using PadTuner.Core;
using PadTuner.Core.Mapping;

namespace PadTuner.App.Tests;

public class AppLogicTests
{
    [Fact]
    public void EveryPresetIsRecognisedAsItself()
    {
        foreach (var preset in TriggerPresets.All.Where(p => p != TriggerPreset.Custom))
            Assert.Equal(preset, TriggerPresets.Match(TriggerPresets.Get(preset)!));
    }

    [Fact]
    public void ValuesAModeDoesNotUseDoNotBreakThePresetMatch()
    {
        var pistol = TriggerPresets.Get(TriggerPreset.Pistol)! with { Frequency = 55, Strength2 = 1, Period = 9 };
        Assert.Equal(TriggerPreset.Pistol, TriggerPresets.Match(pistol));
        Assert.Equal(TriggerPreset.Custom, TriggerPresets.Match(pistol with { Strength = 1 }));
    }

    [Fact]
    public void ProfilesFrom12KeepTheirBatteryLightbar()
    {
        var output = new OutputViewModel();
        output.Apply(new OutputProfile { LightbarShowsBattery = true });
        Assert.Equal(LightbarEffect.Battery, output.LightbarEffect);

        var saved = output.ToProfile();
        Assert.Equal(LightbarEffect.Battery, saved.LightbarEffect);
        Assert.True(saved.LightbarShowsBattery); // 1.2 still understands it
    }

    [Theory]
    [InlineData(0x4D, KeyModifiers.Ctrl | KeyModifiers.Shift, "Ctrl+Shift+M")]
    [InlineData(0x31, KeyModifiers.None, "1")]
    [InlineData(0x20, KeyModifiers.None, "Space")]
    [InlineData(0x1B, KeyModifiers.Alt, "Alt+Esc")]
    [InlineData(0xA0, KeyModifiers.None, "Shift")]
    public void KeyNamesAreReadable(int key, KeyModifiers modifiers, string expected) =>
        Assert.Equal(expected, KeyNames.Format(key, modifiers));

    [Fact]
    public void MappingRowsOnlyStoreRealChanges()
    {
        var vm = new MappingViewModel();
        var cross = vm.Rows.First(r => r.Button == Buttons.Cross);
        var circle = vm.Rows.First(r => r.Button == Buttons.Circle);

        cross.Kind = ActionKind.Key;               // no key chosen yet → nothing stored
        circle.Kind = ActionKind.Button;           // still points at itself → nothing stored
        Assert.Empty(vm.Settings.Buttons);

        cross.SetKey(0x20, KeyModifiers.None);
        circle.Target = Buttons.Square;
        Assert.Equal(2, vm.Settings.Buttons.Count);
        Assert.Equal(Buttons.Square, vm.Settings.Buttons[Buttons.Circle].Target);

        vm.ResetAll();
        Assert.True(vm.Settings.IsEmpty);
    }

    [Fact]
    public void CombinationsCountOnceTheyAreComplete()
    {
        var vm = new MappingViewModel();
        vm.AddCombo();
        var row = vm.Combos.Single();
        Assert.Empty(vm.Settings.Combos);            // no key chosen yet
        row.SetKey(0x65, KeyModifiers.None);
        Assert.Equal((Buttons.L1, Buttons.Square, 0x65), (vm.Settings.Combos[0].Hold, vm.Settings.Combos[0].Button, vm.Settings.Combos[0].Action.Key));

        row.Hold = Buttons.Square;                   // hold and press the same button
        Assert.True(row.IsImpossible);
        Assert.Empty(vm.Settings.Combos);

        row.Hold = TouchGesture.Finger;
        row.Taps = Taps.Triple;
        row.Turbo = true;
        Assert.Equal((true, Taps.Triple, true), (vm.Settings.Combos[0].HoldFinger, vm.Settings.Combos[0].Taps, vm.Settings.Combos[0].Turbo));

        row.Hold = Buttons.None;
        row.Trigger = TouchGesture.SwipeUp;          // a swipe has neither taps nor turbo
        Assert.Equal(new Combo { Swipe = TouchGesture.SwipeUp, Action = vm.Settings.Combos[0].Action }, vm.Settings.Combos[0]);

        var saved = vm.Settings;
        var other = new MappingViewModel();
        other.Apply(saved);
        Assert.Equal(TouchGesture.SwipeUp, other.Combos.Single().Trigger);
        other.TurboRate = 15;
        Assert.Equal((TouchGesture.SwipeUp, 0x65), (other.Settings.Combos.Single().Swipe, other.Settings.Combos.Single().Action.Key));

        vm.RemoveCombo(row);
        Assert.True(vm.Settings.IsEmpty);
    }

    [Fact]
    public void CrashLogHidesTheUserFolder()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string text = CrashLog.Sanitize($@"at Foo() in {profile}\source\x.cs; user {Environment.UserName}");
        Assert.DoesNotContain(profile, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("%USERPROFILE%", text);
        if (Environment.UserName.Length >= 3)
            Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class NoKeyboard : IKeyboardOutput
    {
        public void Key(int virtualKey, bool down) { }
    }

    private sealed class NoMouse : PadTuner.Core.Mouse.IMouseOutput
    {
        public void Move(int dx, int dy) { }
        public void Button(PadTuner.Core.Mouse.MouseButton button, bool down) { }
        public void Wheel(int delta) { }
    }
}
