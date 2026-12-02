using System.Globalization;

namespace Ricochet.Mp3Tag.Design;

/// <summary>Turning values into the words a person would use for them.</summary>
public static class Humanise
{
    /// <summary>How long ago, coarse past an hour: "3 hr ago" is all a list
    /// of servers needs.</summary>
    public static string Ago(DateTimeOffset? at, DateTimeOffset? now = null)
    {
        if (at is null) return "Never";

        var span = (now ?? DateTimeOffset.Now) - at.Value;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;

        if (span.TotalSeconds < 45) return "Just now";
        if (span.TotalMinutes < 60) return $"{Math.Max(1, (int)span.TotalMinutes)} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} hr ago";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} days ago";
        return at.Value.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture);
    }

    public static string Clock(DateTimeOffset? at) =>
        at is null ? string.Empty : at.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);

    public static string FullStamp(DateTimeOffset? at) =>
        at is null ? string.Empty : at.Value.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

    /// <summary>A file size in binary units, one decimal past bytes.</summary>
    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value.ToString("0.0", CultureInfo.CurrentCulture)} {units[unit]}";
    }
}
