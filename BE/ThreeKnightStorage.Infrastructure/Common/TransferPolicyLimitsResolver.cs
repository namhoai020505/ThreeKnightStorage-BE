using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Common;

internal sealed record EffectiveTransferLimits(
    string Source,
    long? PolicyVersionId,
    string? Version,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    int MaxTransfersPerAgreement,
    int MaxTransferReschedules,
    int MaxTransferTransitDays,
    int TransferRescheduleCutoffHours,
    string? Reason);

internal static class TransferPolicyLimitsResolver
{
    public static async Task<EffectiveTransferLimits> ResolveEffectiveAsync(
        ThreeKnightStorageDbContext db,
        RentalSettings fallback,
        DateOnly effectiveOn,
        CancellationToken cancellationToken = default)
    {
        var activePolicy = await db.PolicyVersions
            .AsNoTracking()
            .Where(p => p.PolicyType == OperationsConstants.PolicyTypeTransfer
                     && p.ValidFrom <= effectiveOn
                     && (p.ValidTo == null || p.ValidTo > effectiveOn))
            .OrderByDescending(p => p.ValidFrom)
            .ThenByDescending(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return activePolicy is null
            ? FromSettings(fallback)
            : ParsePolicy(activePolicy, fallback);
    }

    public static EffectiveTransferLimits FromSettings(RentalSettings fallback) => new(
        Source: TransferLimitsPolicyConstants.SourceAppSettingsDefault,
        PolicyVersionId: null,
        Version: null,
        ValidFrom: null,
        ValidTo: null,
        MaxTransfersPerAgreement: fallback.MaxTransfersPerAgreement,
        MaxTransferReschedules: fallback.MaxTransferReschedules,
        MaxTransferTransitDays: fallback.MaxTransferTransitDays,
        TransferRescheduleCutoffHours: fallback.TransferRescheduleCutoffHours,
        Reason: null);

    public static EffectiveTransferLimits ParsePolicy(PolicyVersion policy, RentalSettings fallback)
    {
        var maxTransfers = fallback.MaxTransfersPerAgreement;
        var maxReschedules = fallback.MaxTransferReschedules;
        var maxTransitDays = fallback.MaxTransferTransitDays;
        var cutoffHours = fallback.TransferRescheduleCutoffHours;
        string? reason = null;

        if (!string.IsNullOrWhiteSpace(policy.Content))
        {
            try
            {
                using var doc = JsonDocument.Parse(policy.Content);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (TryReadNonNegativeInt(doc.RootElement, TransferLimitsPolicyConstants.JsonKeyMaxTransfers, out var mt))
                        maxTransfers = mt;
                    if (TryReadNonNegativeInt(doc.RootElement, TransferLimitsPolicyConstants.JsonKeyMaxReschedules, out var mr))
                        maxReschedules = mr;
                    if (TryReadNonNegativeInt(doc.RootElement, TransferLimitsPolicyConstants.JsonKeyMaxTransitDays, out var md))
                        maxTransitDays = md;
                    if (TryReadNonNegativeInt(doc.RootElement, TransferLimitsPolicyConstants.JsonKeyRescheduleCutoffHours, out var ch))
                        cutoffHours = ch;
                    if (doc.RootElement.TryGetProperty(TransferLimitsPolicyConstants.JsonKeyReason, out var rEl) && rEl.ValueKind == JsonValueKind.String)
                        reason = rEl.GetString();
                }
            }
            catch (JsonException)
            {
                // Preserve fallback defaults if an unrelated/legacy transfer policy JSON cannot be parsed.
            }
        }

        return new EffectiveTransferLimits(
            Source: TransferLimitsPolicyConstants.SourcePolicyVersion,
            PolicyVersionId: policy.Id,
            Version: policy.Version,
            ValidFrom: policy.ValidFrom,
            ValidTo: policy.ValidTo,
            MaxTransfersPerAgreement: maxTransfers,
            MaxTransferReschedules: maxReschedules,
            MaxTransferTransitDays: maxTransitDays,
            TransferRescheduleCutoffHours: cutoffHours,
            Reason: reason);
    }

    private static bool TryReadNonNegativeInt(JsonElement root, string key, out int value)
    {
        if (root.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var parsed) && parsed >= 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
        return false;
    }
}
