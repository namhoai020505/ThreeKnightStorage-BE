using System;
using System.Collections.Generic;

namespace ThreeKnightStorage.Infrastructure.Common;

public static class TimeZoneHelper
{
    private static readonly string[] VietnamTimeZones =
    {
        "SE Asia Standard Time",
        "Asia/Ho_Chi_Minh",
        "Asia/Bangkok",
        "Asia/Saigon"
    };

    /// <summary>
    /// Resolves a TimeZoneInfo cross-platform supporting both Windows ("SE Asia Standard Time")
    /// and IANA ("Asia/Ho_Chi_Minh") identifiers. Guaranteed to never fall back to UTC for Vietnam facilities.
    /// </summary>
    public static TimeZoneInfo ResolveTimeZone(string? tzId, string? fallbackTz = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(tzId)) candidates.Add(tzId.Trim());
        if (!string.IsNullOrWhiteSpace(fallbackTz)) candidates.Add(fallbackTz.Trim());
        candidates.AddRange(VietnamTimeZones);

        foreach (var id in candidates)
        {
            if (TryGetTimeZone(id, out var tz))
            {
                return tz;
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("UTC+07", TimeSpan.FromHours(7), "SE Asia (UTC+7)", "SE Asia (UTC+7)");
    }

    /// <summary>
    /// Converts a wall-clock local DateTime in the given TimeZoneInfo to UTC safely across DST gaps and overlaps.
    /// </summary>
    public static DateTimeOffset LocalToUtcSafe(DateTime localDateTime, TimeZoneInfo tz, bool preferLaterOnAmbiguous = false)
    {
        var unspecified = DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified);

        if (tz.IsInvalidTime(unspecified))
        {
            // Spring-forward DST gap: advance minute-by-minute until the first valid instant (typically +60m).
            var adjusted = unspecified;
            for (var step = 0; step < 180 && tz.IsInvalidTime(adjusted); step++)
            {
                adjusted = adjusted.AddMinutes(1);
            }
            var offset = tz.GetUtcOffset(adjusted);
            return new DateTimeOffset(adjusted, offset).ToUniversalTime();
        }

        if (tz.IsAmbiguousTime(unspecified))
        {
            // Fall-back DST overlap: larger offset is the earlier UTC instant; smaller offset is the later UTC instant.
            var offsets = tz.GetAmbiguousTimeOffsets(unspecified);
            var chosenOffset = preferLaterOnAmbiguous ? offsets.Min() : offsets.Max();
            return new DateTimeOffset(unspecified, chosenOffset).ToUniversalTime();
        }

        return new DateTimeOffset(unspecified, tz.GetUtcOffset(unspecified)).ToUniversalTime();
    }

    private static bool TryGetTimeZone(string id, out TimeZoneInfo timeZone)
    {
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windowsId))
            {
                try
                {
                    timeZone = TimeZoneInfo.FindSystemTimeZoneById(windowsId);
                    return true;
                }
                catch { }
            }

            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var ianaId))
            {
                try
                {
                    timeZone = TimeZoneInfo.FindSystemTimeZoneById(ianaId);
                    return true;
                }
                catch { }
            }

            timeZone = null!;
            return false;
        }
    }
}
