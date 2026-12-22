using PadTuner.Core.Controllers;
using SDL;

namespace PadTuner.Core.Tests;

public class SdlTests
{
    [Theory]
    [InlineData(-32768, 0)]
    [InlineData(0, 128)]
    [InlineData(-1, 128)]
    [InlineData(32767, 255)]
    public void SticksAreCentredAt128(short sdl, byte expected) => Assert.Equal(expected, SdlConvert.Stick(sdl));

    [Theory]
    [InlineData(-100, 0)]
    [InlineData(0, 0)]
    [InlineData(32767, 255)]
    public void TriggersUseTheFullRange(short sdl, byte expected) => Assert.Equal(expected, SdlConvert.Trigger(sdl));

    [Fact]
    public void MotionUsesDualSenseUnits()
    {
        // 90 °/s and 1 g
        Assert.Equal(1476, SdlConvert.ToShort(Math.PI / 2 * SdlConvert.GyroUnits));
        Assert.Equal(8192, SdlConvert.ToShort(9.80665 * SdlConvert.AccelUnits));
        Assert.Equal(short.MaxValue, SdlConvert.ToShort(1e9));
    }

    [Fact]
    public void BatteryIsUnknownWithoutAPercentage()
    {
        Assert.Equal((0, ChargeStatus.Unknown), SdlConvert.Battery(SDL_PowerState.SDL_POWERSTATE_ON_BATTERY, -1, xinput: false));
        Assert.Equal((40, ChargeStatus.Discharging), SdlConvert.Battery(SDL_PowerState.SDL_POWERSTATE_ON_BATTERY, 40, xinput: false));
        Assert.Equal((100, ChargeStatus.Full), SdlConvert.Battery(SDL_PowerState.SDL_POWERSTATE_CHARGED, 100, xinput: false));
    }

    [Fact]
    public void WiredXboxControllersHaveNoBattery()
    {
        Assert.Equal((0, ChargeStatus.Unknown), SdlConvert.Battery(SDL_PowerState.SDL_POWERSTATE_CHARGING, 100, xinput: true));
        Assert.Equal((70, ChargeStatus.Discharging), SdlConvert.Battery(SDL_PowerState.SDL_POWERSTATE_ON_BATTERY, 70, xinput: true));
        Assert.Equal((100, ChargeStatus.Charging), SdlConvert.Battery(SDL_PowerState.SDL_POWERSTATE_CHARGING, 100, xinput: false));
    }

    [Fact]
    public void XInputSlotsAreMatchedToDevices()
    {
        var real = new XInputPads.Pad("real", 0x045E, 0x028E, false);
        var ours = new XInputPads.Pad("ours", 0x045E, 0x028E, true);
        var series = new XInputPads.Pad("series", 0x045E, 0x0B12, false);
        XInputPads.Match Find(int product, out string? path, params XInputPads.Pad[] pads) => XInputPads.Find(pads, 0x045E, product, 1, out path);

        Assert.Equal(XInputPads.Match.Real, Find(0x028E, out var path, real, series));
        Assert.Equal("real", path);
        Assert.Equal(XInputPads.Match.Virtual, Find(0x028E, out path, ours, series));
        Assert.Null(path);
        Assert.Equal(XInputPads.Match.Real, Find(0x0B12, out path, ours, series));
        Assert.Equal("series", path);
        // Twins can't be told apart: never risk reading our own output.
        Assert.Equal(XInputPads.Match.Unclear, Find(0x028E, out _, ours, real));
        Assert.Equal(XInputPads.Match.Unclear, Find(0x028E, out _));
        // Two real ones: usable, but which device it is stays unknown.
        Assert.Equal(XInputPads.Match.Real, Find(0x028E, out path, real, real));
        Assert.Null(path);
        // IDs not told by XInput
        Assert.Equal(XInputPads.Match.Real, Find(0, out path, series));
        Assert.Equal("series", path);
        Assert.Equal(XInputPads.Match.Virtual, Find(0, out _, ours));
        // Two slots but only one device so far: Windows is still setting up the other one, which may be virtual.
        Assert.Equal(XInputPads.Match.Unclear, XInputPads.Find([real], 0x045E, 0x028E, 2, out _));
    }

    [Fact]
    public void OwnVirtualPadsDoNotHideARealTwin()
    {
        var real = new XInputPads.Pad("real", 0x045E, 0x028E, false);
        var ours = new XInputPads.Pad("virtual", 0x045E, 0x028E, true);

        var rest = XInputPads.WithoutOwn([ours, real, ours], 2);
        Assert.Equal([real], rest);
        Assert.Equal(XInputPads.Match.Real, XInputPads.Find(rest, 0x045E, 0x028E, 1, out var path));
        Assert.Equal("real", path);
        // A virtual pad of another program stays a reason for doubt.
        Assert.Equal(XInputPads.Match.Unclear, XInputPads.Find(XInputPads.WithoutOwn([ours, real, ours], 1), 0x045E, 0x028E, 1, out _));
    }

    [Theory]
    [InlineData("XInput#0", 0)]
    [InlineData("XInput#3", 3)]
    [InlineData("XInput#", -1)]
    [InlineData(@"\\?\HID#VID_057E", -1)]
    public void XInputSlotNumbersAreRead(string path, int slot) => Assert.Equal(slot, XInputPads.Slot(path));

    [Theory]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360, 0x045E, SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_A, ControllerKind.Xbox)]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4, 0x054C, SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_CROSS, ControllerKind.DualShock)]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO, 0x057E, SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_B, ControllerKind.Nintendo)]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_STANDARD, 0x28DE, SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_A, ControllerKind.Steam)]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_STANDARD, 0x2DC8, SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_B, ControllerKind.Nintendo)]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_UNKNOWN, 0, SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_UNKNOWN, ControllerKind.Xbox)]
    public void ButtonNamesFollowTheController(SDL_GamepadType type, int vendor, SDL_GamepadButtonLabel south, ControllerKind expected) =>
        Assert.Equal(expected, SdlConvert.Kind(type, vendor, south));

    [Fact]
    public void EveryButtonIsMappedOnce()
    {
        var targets = SdlConvert.ButtonMap.Select(m => m.Button).ToList();
        Assert.Equal(targets.Count, targets.Distinct().Count());
        // L2 and R2 come from the trigger axes.
        Assert.Equal(Enum.GetValues<Buttons>().Except([Buttons.None, Buttons.L2, Buttons.R2]).Order(), targets.Order());
    }

    [Fact]
    public void EveryTouchGetsItsOwnNumber()
    {
        var ids = new TouchIds();
        var first = ids.Next(0, true, 0.5f, 1);
        Assert.Equal((true, 959, 1079), (first.Active, first.X, first.Y));
        Assert.Equal(first.Id, ids.Next(0, true, 0.6f, 1).Id);       // same touch
        Assert.NotEqual(first.Id, ids.Next(1, true, 0, 0).Id);       // second finger
        Assert.False(ids.Next(0, false, 0, 0).Active);
        Assert.NotEqual(first.Id, ids.Next(0, true, 0.5f, 1).Id);    // lifted and put down again
    }

    [Theory]
    [InlineData(@"\\?\HID#VID_045E&PID_028E&IG_00#3&339dc461&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", @"HID\VID_045E&PID_028E&IG_00\3&339dc461&0&0000")]
    [InlineData("XInput#0", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void DevicePathsBecomeInstanceIds(string? path, string? expected) => Assert.Equal(expected, VirtualPadCheck.InstanceId(path));

    [Fact]
    public void UnknownDevicesAreNotVirtual() =>
        Assert.False(VirtualPadCheck.IsVirtual(@"\\?\HID#VID_0000&PID_0000#nothing#{4d1e55b2-f16f-11cf-88cb-001111000030}"));
}
