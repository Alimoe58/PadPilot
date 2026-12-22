using HidSharp;

namespace PadPilot.Core.Controllers;

/// <summary>DualSense and DualSense Edge through PadPilot's own HID driver.</summary>
public sealed class DualSenseSource : IControllerSource
{
    public DualSenseSource() => DeviceList.Local.Changed += (_, _) => Changed?.Invoke();

    public event Action? Changed;

    public IReadOnlyList<IController> OpenNew(IReadOnlyCollection<IController> open)
    {
        var opened = new List<IController>();
        foreach (var device in DualSenseDevice.FindAll())
        {
            if (open.Any(c => c.DevicePath == device.DevicePath) || DualSenseDevice.TryOpen(device) is not { } controller)
                continue;
            // Plugged in while still connected over Bluetooth: Windows shows the same controller twice for a moment.
            if (controller.SerialNumber != null && open.Concat(opened).Any(c => c is DualSenseDevice && c.SerialNumber == controller.SerialNumber))
                controller.Dispose();
            else
                opened.Add(controller);
        }
        return opened;
    }

    public bool IsPresent(IController controller) =>
        DualSenseDevice.FindAll().Any(d => d.DevicePath == controller.DevicePath);
}
