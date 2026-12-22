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

    private const string SlotPrefix = "XInput#";

    public static bool IsSlot(string path) => path.StartsWith(SlotPrefix, StringComparison.Ordinal);

    /// <summary>Slot number (0–3) from SDL's name for it; −1 if there is none.</summary>
    public static int Slot(string path) => IsSlot(path) && int.TryParse(path.AsSpan(SlotPrefix.Length), out int slot) ? slot : -1;

    /// <summary>All connected Xbox-style controllers. Their device paths contain "IG_", which Microsoft documents as the way to tell.</summary>
    public static List<Pad> FindAll() =>
        [.. DeviceList.Local.GetHidDevices()
            .Where(d => d.DevicePath.Contains("&ig_", StringComparison.OrdinalIgnoreCase))
            .Select(d => new Pad(d.DevicePath, d.VendorID, d.ProductID, VirtualPadCheck.IsVirtual(d.DevicePath)))];

    /// <summary>
    /// Leaves out PadPilot's own virtual controllers. Which of the virtual ones are its own doesn't matter:
    /// they all look the same, and their slots are known anyway.
    /// </summary>
    public static List<Pad> WithoutOwn(IReadOnlyList<Pad> pads, int own)
    {
        var rest = new List<Pad>();
        foreach (var pad in pads)
        {
            if (own > 0 && pad is { IsVirtual: true, VendorId: 0x045E, ProductId: 0x028E })
                own--;
            else
                rest.Add(pad);
        }
        return rest;
    }

    /// <param name="alike">How many slots report these IDs. With fewer devices than that, Windows is still setting one up.</param>
    /// <param name="path">The device path; null unless exactly one real controller fits.</param>
    public static Match Find(IReadOnlyList<Pad> pads, int vendorId, int productId, int alike, out string? path)
    {
        path = null;
        var fitting = pads.Where(p => p.VendorId == vendorId && p.ProductId == productId).ToList();
        if (fitting.Count == 0)
            fitting = [.. pads]; // XInput didn't tell the real IDs
        int virtualPads = fitting.Count(p => p.IsVirtual);
        if (fitting.Count == 0 || fitting.Count < alike || (virtualPads > 0 && virtualPads < fitting.Count))
            return Match.Unclear;
        if (virtualPads > 0)
            return Match.Virtual;
        if (fitting.Count == 1)
            path = fitting[0].Path;
        return Match.Real;
    }
}
