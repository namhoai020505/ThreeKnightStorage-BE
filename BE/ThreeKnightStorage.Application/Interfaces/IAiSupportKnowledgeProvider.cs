namespace ThreeKnightStorage.Application.Interfaces;

public sealed record AiSupportKnowledgeSnapshot(
    string LiveDataContext,
    IReadOnlyList<string> GroundingSources,
    int ActiveFacilityCount,
    bool HasPublishedRates);

/// <summary>
/// Builds a strictly read-only, live grounding snapshot from existing backend data sources and settings.
/// </summary>
public interface IAiSupportKnowledgeProvider
{
    Task<AiSupportKnowledgeSnapshot> BuildSnapshotAsync(
        long? focusedFacilityId = null,
        CancellationToken cancellationToken = default);
}
