using HidSharp;

namespace PadPilot.Core.Controllers;

/// <summary>DualSense and DualSense Edge through PadPilot's own HID driver.</summary>
public sealed class DualSenseSource : IControllerSource
{
    public DualSenseSource() => DeviceList.Local.Changed += (_, _) => Changed?.Invoke();

    public event Action? Changed;

    public IController? OpenFirst() => DualSenseDevice.OpenFirst();

    public bool IsPresent(IController controller) =>
        DualSenseDevice.FindAll().Any(d => d.DevicePath == controller.DevicePath);
}
