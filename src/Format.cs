using System.Globalization;

namespace MHCommander;

internal static class Format
{
    /// <summary>Human readable size for the UI - so the user locale decides the decimal mark.</summary>
    public static string Bytes(long value)
    {
        if (value < 1024) return value.ToString("N0", CultureInfo.CurrentCulture) + " B";
        double d = value;
        string[] units = { "kB", "MB", "GB", "TB", "PB" };
        var unit = -1;
        while (d >= 1024 && unit < units.Length - 1) { d /= 1024; unit++; }
        return d.ToString(d >= 100 ? "N0" : "N1", CultureInfo.CurrentCulture) + " " + units[unit];
    }
}
