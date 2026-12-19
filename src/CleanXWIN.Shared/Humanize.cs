namespace CleanXWIN.Shared;

using System.Globalization;

/// <summary>Byte and duration formatting helpers shared by the UI and reports.</summary>
public static class Humanize
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB" };

    /// <summary>Formats a byte count using binary units, e.g. <c>1.5 GB</c>.</summary>
    public static string Bytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? string.Format(CultureInfo.InvariantCulture, "{0:0} {1}", value, Units[unit])
            : string.Format(CultureInfo.InvariantCulture, "{0:0.##} {1}", value, Units[unit]);
    }

    /// <summary>Formats a byte count without a thousands separator suffix, used for CSV exports.</summary>
    public static string RawBytes(long bytes) => bytes.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formats a duration such as <c>2m 12s</c>.</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration.TotalSeconds < 1)
        {
            return duration.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms";
        }

        if (duration.TotalMinutes < 1)
        {
            return duration.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
        }

        if (duration.TotalHours < 1)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}m {1}s", (int)duration.TotalMinutes, duration.Seconds);
        }

        return string.Format(CultureInfo.InvariantCulture, "{0}h {1}m", (int)duration.TotalHours, duration.Minutes);
    }

    /// <summary>Formats a count with a thousand separators.</summary>
    public static string Count(long count) => count.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>Relative description such as <c>3 days ago</c>; returns <c>Never</c> for null.</summary>
    public static string Relative(DateTime? utc)
    {
        if (utc is null)
        {
            return "Never";
        }

        var delta = DateTime.UtcNow - utc.Value;
        if (delta.TotalSeconds < 0)
        {
            return "Just now";
        }

        if (delta.TotalMinutes < 1)
        {
            return "Just now";
        }

        if (delta.TotalMinutes < 60)
        {
            return $"{(int)delta.TotalMinutes} minutes ago";
        }

        if (delta.TotalHours < 24)
        {
            return $"{(int)delta.TotalHours} hours ago";
        }

        if (delta.TotalDays < 30)
        {
            return $"{(int)delta.TotalDays} days ago";
        }

        return utc.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.CurrentCulture);
    }
}
