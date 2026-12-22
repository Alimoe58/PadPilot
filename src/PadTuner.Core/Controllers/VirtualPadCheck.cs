using System.Runtime.InteropServices;

namespace PadTuner.Core.Controllers;

/// <summary>
/// Recognises virtual controllers made by ViGEmBus (PadTuner's own and other tools'), so PadTuner never
/// reads the controller it is feeding. Every device knows its parent; a virtual pad's chain leads to that driver.
/// </summary>
public static class VirtualPadCheck
{
    private const string Driver = "ViGEmBus";
    private const uint PropertyService = 5; // CM_DRP_SERVICE

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint device, string instanceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint device, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_DevNode_Registry_PropertyW(uint device, uint property, IntPtr type, [Out] char[] buffer, ref uint bytes, uint flags);

    public static bool IsVirtual(string? devicePath)
    {
        if (InstanceId(devicePath) is not string id || CM_Locate_DevNodeW(out uint device, id, 0) != 0)
            return false;
        do
        {
            if (ServiceOf(device).Equals(Driver, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        while (CM_Get_Parent(out device, device, 0) == 0);
        return false;
    }

    /// <summary>"\\?\HID#VID_045E&amp;PID_028E#3&amp;1#{guid}" → "HID\VID_045E&amp;PID_028E\3&amp;1"; null if it isn't a device path.</summary>
    public static string? InstanceId(string? devicePath)
    {
        if (devicePath == null || !devicePath.StartsWith(@"\\?\", StringComparison.Ordinal))
            return null;
        int end = devicePath.LastIndexOf("#{", StringComparison.Ordinal);
        return end <= 4 ? null : devicePath[4..end].Replace('#', '\\');
    }

    private static string ServiceOf(uint device)
    {
        var buffer = new char[256];
        uint bytes = (uint)(buffer.Length * sizeof(char));
        return CM_Get_DevNode_Registry_PropertyW(device, PropertyService, IntPtr.Zero, buffer, ref bytes, 0) == 0
            ? new string(buffer, 0, (int)bytes / sizeof(char)).TrimEnd('\0')
            : "";
    }
}
