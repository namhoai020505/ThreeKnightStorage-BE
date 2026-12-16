using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Domain.Policies;

/// <summary>
/// Pure domain policy governing pre-handover condition photos and move-out damage photo evidence.
/// Zero external or ORM dependencies.
/// </summary>
public static class InspectionPhotoPolicy
{
    private static readonly HashSet<string> DamageItemConditions = new(StringComparer.OrdinalIgnoreCase)
    {
        InspectionItemConditionConstants.Damaged,
        InspectionItemConditionConstants.Missing,
        "broken",
        "dirty",
        "cleaning",
        "damage"
    };

    private static readonly HashSet<string> DamageOverallConditions = new(StringComparer.OrdinalIgnoreCase)
    {
        OverallConditionConstants.Damaged,
        OverallConditionConstants.Unsafe,
        "dirty",
        "cleaning"
    };

    public static bool IsValidPhotoUrl(string? rawUrl, int maxLength = InspectionPhotoConstants.DefaultMaxPhotoUrlLength)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return false;

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > maxLength)
            return false;

        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;

        if (trimmed.StartsWith(InspectionPhotoConstants.RelativeUploadPrefix, StringComparison.OrdinalIgnoreCase))
            return trimmed.Length > InspectionPhotoConstants.RelativeUploadPrefix.Length;

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public static (List<string> ValidUrls, string? InvalidUrl) CollectDistinctValidPhotoUrls(
        IEnumerable<string?> candidates,
        int maxLength = InspectionPhotoConstants.DefaultMaxPhotoUrlLength)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var trimmed = raw.Trim();
            if (!IsValidPhotoUrl(trimmed, maxLength))
                return (result, trimmed);

            if (seen.Add(trimmed))
                result.Add(trimmed);
        }

        return (result, null);
    }

    public static bool HasReportedMoveOutDamage(
        bool? hasDamageFlag,
        string? overallCondition,
        decimal totalDamageCharge,
        IEnumerable<(string? Condition, decimal ChargeAmount)>? items = null)
    {
        if (hasDamageFlag == false)
            return false;

        if (hasDamageFlag == true || totalDamageCharge > 0m)
            return true;

        if (!string.IsNullOrWhiteSpace(overallCondition) &&
            DamageOverallConditions.Contains(overallCondition.Trim()))
            return true;

        if (items is null)
            return false;

        return items.Any(it =>
            it.ChargeAmount > 0m ||
            (!string.IsNullOrWhiteSpace(it.Condition) && DamageItemConditions.Contains(it.Condition.Trim())));
    }
}
