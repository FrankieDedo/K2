using System;

namespace K2.App.Services;

/// <summary>
/// Cheap pre-check on a HID interface path, done BEFORE opening it. The hotplug polls
/// walk every HID interface on the PC every few seconds; opening each one just to read
/// its VID/PID (CreateFile + HidD_GetAttributes) showed up as a very high
/// "I/O other" count in Task Manager. USB paths carry "vid_XXXX&amp;pid_XXXX", so
/// foreign devices can be skipped from the string alone.
/// </summary>
internal static class HidPathFilter
{
    /// <summary>False only when the path clearly names another vendor (or, with
    /// <paramref name="pid"/>, another product). Paths without a "vid_" token
    /// (e.g. Bluetooth) return true, so the caller still checks them the old way.</summary>
    public static bool MaybeMatches(string path, ushort vid, ushort? pid = null)
    {
        if (path.IndexOf("vid_", StringComparison.OrdinalIgnoreCase) < 0) return true;
        if (path.IndexOf($"vid_{vid:x4}", StringComparison.OrdinalIgnoreCase) < 0) return false;
        if (pid is ushort p && path.IndexOf("pid_", StringComparison.OrdinalIgnoreCase) >= 0
            && path.IndexOf($"pid_{p:x4}", StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }
}
