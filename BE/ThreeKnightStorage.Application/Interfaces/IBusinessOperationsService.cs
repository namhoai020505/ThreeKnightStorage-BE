using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Operations;

namespace ThreeKnightStorage.Application.Interfaces;

public interface IBusinessOperationsService
{
    Task<PagedResult<OperationsRateDto>> GetRatesAsync(OperationsRateQueryParameters query, CancellationToken cancellationToken = default);
    Task<OperationsRateDto> UpsertRateAsync(OperationsUpsertRateRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OperationsRateDto>> BulkUpsertRatesAsync(BulkUpsertRatesRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<PagedResult<OperationsFeeDto>> GetFeesAsync(OperationsFeeQueryParameters query, CancellationToken cancellationToken = default);
    Task<OperationsFeeDto> UpsertFeeAsync(OperationsUpsertFeeRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<AdminTransferFeeOverviewDto> GetTransferFeeOverviewAsync(DateOnly? effectiveOn = null, CancellationToken cancellationToken = default);
    Task<OperationsFeeDto> UpsertTransferProcessingFeeAsync(AdminUpsertTransferProcessingFeeRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<OperationsFeeDto> UpsertOldUnitCleaningFeeAsync(AdminUpsertOldUnitCleaningFeeRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<PagedResult<OperationsPromotionDto>> GetPromotionsAsync(OperationsPromotionQueryParameters query, CancellationToken cancellationToken = default);
    Task<OperationsPromotionDto> CreatePromotionAsync(OperationsCreatePromotionRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<OperationsPromotionDto> UpdatePromotionStatusAsync(long id, OperationsUpdatePromotionStatusRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<OperationsFacilityDto> CreateFacilityAsync(OperationsCreateFacilityRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<OperationsFacilityDto> UpdateFacilityAsync(OperationsUpdateFacilityRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<PagedResult<OperationsFacilityDto>> GetFacilitiesAsync(OperationsFacilityQueryParameters query, CancellationToken cancellationToken = default);

    // General Rental Policies (PolicyVersion)
    Task<PagedResult<OperationsPolicyDto>> GetPoliciesAsync(OperationsPolicyQueryParameters query, CancellationToken cancellationToken = default);
    Task<OperationsPolicyDto> CreatePolicyAsync(OperationsCreatePolicyRequest request, long actorUserId, CancellationToken cancellationToken = default);
    Task<OperationsTransferLimitsOverviewDto> GetTransferLimitsAsync(DateOnly? effectiveOn = null, CancellationToken cancellationToken = default);
    Task<OperationsTransferLimitsOverviewDto> UpsertTransferLimitsAsync(OperationsUpsertTransferLimitsRequest request, long actorUserId, CancellationToken cancellationToken = default);

    // Rental Price Ranges (PriceRange)
    Task<PagedResult<OperationsPriceRangeDto>> GetPriceRangesAsync(OperationsPriceRangeQueryParameters query, CancellationToken cancellationToken = default);
    Task<OperationsPriceRangeDto> UpsertPriceRangeAsync(OperationsUpsertPriceRangeRequest request, long actorUserId, CancellationToken cancellationToken = default);

    // System-wide Reports & CSV Export
    Task<OperationsSystemReportDto> GetSystemReportAsync(OperationsSystemReportQueryParameters query, CancellationToken cancellationToken = default);
    Task<OperationsReportExportResult> ExportSystemReportCsvAsync(OperationsSystemReportQueryParameters query, CancellationToken cancellationToken = default);
}
