using HidSharp;

namespace PadPilot.Core.Controllers;

/// <summary>
/// Xbox-style controllers are read through XInput, which only knows numbered slots ("XInput#0"). This finds
/// the Windows device behind a slot, to tell real controllers from virtual ones.
/// (SDL can also read them as raw input, with a device path, but then loses inputs.)
/// </summary>
public static class XInputPads
{
    public sealed record Pad(string Path, int VendorId, int ProductId, bool IsVirtual);

    public enum Match
    {
        /// <summary>Not decidable (yet): Windows is still setting the device up, or a virtual twin is connected.</summary>
        Unclear,
        Virtual,
        Real,
    }

    public static bool IsSlot(string path) => path.StartsWith("XInput#", StringComparison.Ordinal);

    /// <summary>All connected Xbox-style controllers. Their device paths contain "IG_", which Microsoft documents as the way to tell.</summary>
    public static List<Pad> FindAll() =>
        [.. DeviceList.Local.GetHidDevices()
            .Where(d => d.DevicePath.Contains("&ig_", StringComparison.OrdinalIgnoreCase))
            .Select(d => new Pad(d.DevicePath, d.VendorID, d.ProductID, VirtualPadCheck.IsVirtual(d.DevicePath)))];

    /// <param name="path">The device path; null unless exactly one real controller fits.</param>
    public static Match Find(IReadOnlyList<Pad> pads, int vendorId, int productId, out string? path)
    {
        path = null;
        var fitting = pads.Where(p => p.VendorId == vendorId && p.ProductId == productId).ToList();
        if (fitting.Count == 0)
            fitting = [.. pads]; // XInput didn't tell the real IDs
        int virtualPads = fitting.Count(p => p.IsVirtual);
        if (fitting.Count == 0 || (virtualPads > 0 && virtualPads < fitting.Count))
            return Match.Unclear;
        if (virtualPads > 0)
            return Match.Virtual;
        if (fitting.Count == 1)
            path = fitting[0].Path;
        return Match.Real;
    }
}
