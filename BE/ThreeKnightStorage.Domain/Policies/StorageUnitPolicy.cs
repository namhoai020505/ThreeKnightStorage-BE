using System.Text.RegularExpressions;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Domain.Policies;

/// <summary>
/// Pure domain policy encapsulating storage-unit lifecycle transitions,
/// structural immutability guards, input format rules, and 2D floor-map collision invariants.
/// Zero external or persistence dependencies.
/// </summary>
public static partial class StorageUnitPolicy
{
    private static readonly HashSet<string> AllKnownStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        StorageUnitStatusConstants.Available,
        StorageUnitStatusConstants.Reserved,
        StorageUnitStatusConstants.Occupied,
        StorageUnitStatusConstants.PendingInspection,
        StorageUnitStatusConstants.Cleaning,
        StorageUnitStatusConstants.Maintenance,
        StorageUnitStatusConstants.Damaged,
        StorageUnitStatusConstants.OutOfService
    };

    private static readonly HashSet<string> AllowedCreateStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        StorageUnitStatusConstants.Available,
        StorageUnitStatusConstants.Cleaning,
        StorageUnitStatusConstants.Maintenance,
        StorageUnitStatusConstants.OutOfService
    };

    private static readonly Dictionary<string, HashSet<string>> AllowedManagerTransitions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [StorageUnitStatusConstants.Available] = new(StringComparer.OrdinalIgnoreCase)
            {
                StorageUnitStatusConstants.Cleaning,
                StorageUnitStatusConstants.Maintenance,
                StorageUnitStatusConstants.Damaged,
                StorageUnitStatusConstants.PendingInspection,
                StorageUnitStatusConstants.OutOfService
            },
            [StorageUnitStatusConstants.Cleaning] = new(StringComparer.OrdinalIgnoreCase)
            {
                StorageUnitStatusConstants.Available,
                StorageUnitStatusConstants.Maintenance,
                StorageUnitStatusConstants.Damaged,
                StorageUnitStatusConstants.PendingInspection,
                StorageUnitStatusConstants.OutOfService
            },
            [StorageUnitStatusConstants.PendingInspection] = new(StringComparer.OrdinalIgnoreCase)
            {
                StorageUnitStatusConstants.Available,
                StorageUnitStatusConstants.Cleaning,
                StorageUnitStatusConstants.Maintenance,
                StorageUnitStatusConstants.Damaged,
                StorageUnitStatusConstants.OutOfService
            },
            [StorageUnitStatusConstants.Maintenance] = new(StringComparer.OrdinalIgnoreCase)
            {
                StorageUnitStatusConstants.Available,
                StorageUnitStatusConstants.Cleaning,
                StorageUnitStatusConstants.Damaged,
                StorageUnitStatusConstants.PendingInspection,
                StorageUnitStatusConstants.OutOfService
            },
            [StorageUnitStatusConstants.Damaged] = new(StringComparer.OrdinalIgnoreCase)
            {
                StorageUnitStatusConstants.Available,
                StorageUnitStatusConstants.Cleaning,
                StorageUnitStatusConstants.Maintenance,
                StorageUnitStatusConstants.PendingInspection,
                StorageUnitStatusConstants.OutOfService
            },
            [StorageUnitStatusConstants.OutOfService] = new(StringComparer.OrdinalIgnoreCase)
            {
                // Aligned with SQL trigger trg_storage_unit_status_transition (out_of_service -> pending_inspection is forbidden)
                StorageUnitStatusConstants.Available,
                StorageUnitStatusConstants.Cleaning,
                StorageUnitStatusConstants.Maintenance,
                StorageUnitStatusConstants.Damaged
            }
        };

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9\-_]{0,49}$", RegexOptions.Compiled)]
    private static partial Regex UnitCodeRegex();

    [GeneratedRegex(@"^F([A-Za-z0-9]+)-Z([A-Za-z0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ZoneAreaCodeRegex();

    [GeneratedRegex(@"[A-Za-z\p{L}]", RegexOptions.Compiled)]
    private static partial Regex ContainsLetterRegex();

    public static string NormalizeStatus(string? rawStatus)
    {
        var normalized = (rawStatus ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "under_inspection" => StorageUnitStatusConstants.PendingInspection,
            "under_maintenance" => StorageUnitStatusConstants.Maintenance,
            "vacant" => StorageUnitStatusConstants.Available,
            _ => normalized
        };
    }

    public static bool IsKnownStatus(string status) =>
        !string.IsNullOrWhiteSpace(status) && AllKnownStatuses.Contains(status);

    public static bool IsSystemManagedStatus(string? status) =>
        string.Equals(status, StorageUnitStatusConstants.Occupied, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, StorageUnitStatusConstants.Reserved, StringComparison.OrdinalIgnoreCase);

    public static bool IsAllowedOnCreate(string status) =>
        !string.IsNullOrWhiteSpace(status) && AllowedCreateStatuses.Contains(status);

    public static bool IsValidManagerTransition(string currentStatus, string targetStatus)
    {
        if (string.Equals(currentStatus, targetStatus, StringComparison.OrdinalIgnoreCase))
            return true;

        if (IsSystemManagedStatus(currentStatus) || IsSystemManagedStatus(targetStatus))
            return false;

        return AllowedManagerTransitions.TryGetValue(currentStatus, out var allowed) &&
               allowed.Contains(targetStatus);
    }

    public static bool RequiresUnlisted(string? status) =>
        string.Equals(status, StorageUnitStatusConstants.OutOfService, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, StorageUnitStatusConstants.Damaged, StringComparison.OrdinalIgnoreCase);

    public static bool IsValidUnitCodeFormat(string? unitCode, int maxLength = StorageUnitValidationConstants.DefaultMaxUnitCodeLength)
    {
        if (string.IsNullOrWhiteSpace(unitCode))
            return false;

        var trimmed = unitCode.Trim().ToUpperInvariant();
        return trimmed.Length <= maxLength && UnitCodeRegex().IsMatch(trimmed);
    }

    public static bool IsValidStorageCategory(string? categoryName, int maxLength = StorageUnitValidationConstants.DefaultMaxCategoryLength)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
            return false;

        var trimmed = categoryName.Trim();
        if (trimmed.Length < StorageUnitValidationConstants.MinCategoryLength || trimmed.Length > maxLength)
            return false;

        if (!ContainsLetterRegex().IsMatch(trimmed))
            return false;

        var distinctChars = trimmed.Where(c => !char.IsWhiteSpace(c)).Select(char.ToLowerInvariant).Distinct().Count();
        return distinctChars >= StorageUnitValidationConstants.MinDistinctCategoryChars;
    }

    public static bool IsValidImageUrl(string? imageUrl, int maxLength = StorageUnitValidationConstants.DefaultMaxImageUrlLength)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
            return true;

        var trimmed = imageUrl.Trim();
        if (trimmed.Length > maxLength)
            return false;

        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;

        if (trimmed.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
            return true;

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public static bool DoRectanglesOverlap(
        decimal ax, decimal ay, decimal aw, decimal ah,
        decimal bx, decimal by, decimal bw, decimal bh) =>
        ax < bx + bw && ax + aw > bx && ay < by + bh && ay + ah > by;

    public static bool TryParseZoneCode(string? areaCode, out string floorLabel, out string zoneLabel)
    {
        floorLabel = string.Empty;
        zoneLabel = string.Empty;

        if (string.IsNullOrWhiteSpace(areaCode))
            return false;

        var match = ZoneAreaCodeRegex().Match(areaCode.Trim());
        if (!match.Success)
            return false;

        floorLabel = match.Groups[1].Value.ToUpperInvariant();
        zoneLabel = match.Groups[2].Value.ToUpperInvariant();
        return true;
    }
}
