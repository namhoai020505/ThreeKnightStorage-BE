using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Interfaces;

public interface ICustomerRentalService
{
    Task<IReadOnlyList<RentalSummaryDto>> GetMyRentalsAsync(long customerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RentalSummaryDto>> GetMyRentalsV1Async(long customerId, string? status = null, CancellationToken cancellationToken = default);
    Task<RentalDetailDto> GetRentalDetailAsync(long customerId, long agreementId, CancellationToken cancellationToken = default);
    Task<AccessCredentialDto> GetAccessCredentialsAsync(long customerId, long agreementId, CancellationToken cancellationToken = default);
    Task<SendPinSecurityOtpResponse> SendPinSecurityOtpAsync(long customerId, long agreementId, CancellationToken cancellationToken = default);
    Task<RevealPinResponseDto> VerifyIdentityAndRevealPinAsync(long customerId, long agreementId, VerifyPinIdentityRequest request, CancellationToken cancellationToken = default);
    Task<ChangePinResponseDto> ChangePinAsync(long customerId, long agreementId, ChangePinRequest request, CancellationToken cancellationToken = default);
    Task<UnlockStorageUnitResponseDto> UnlockUnitAsync(long customerId, long agreementId, UnlockStorageUnitRequest request, CancellationToken cancellationToken = default);
    Task<PagedResult<AccessEventDto>> GetAccessLogsAsync(long customerId, long agreementId, int page = PaginationConstants.DefaultPageNumber, int pageSize = PaginationConstants.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<HandoverRecordDto> GetHandoverRecordAsync(long customerId, long agreementId, CancellationToken cancellationToken = default);

    Task<MoveOutResponseDto> RequestMoveOutAsync(long customerId, long agreementId, RequestMoveOutRequest request, CancellationToken cancellationToken = default);
    Task<RefundPreviewDto> GetRefundPreviewAsync(long customerId, long agreementId, CancellationToken cancellationToken = default);
    Task<RefundPreviewDto> GetRefundPreviewAsync(long customerId, long agreementId, DateOnly? requestedMoveOutDate, CancellationToken cancellationToken = default);
    Task<RenewAgreementResponseDto> RenewAgreementAsync(long customerId, long agreementId, RenewAgreementRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AuthorizedMemberDto>> GetAuthorizedMembersAsync(long customerId, long agreementId, CancellationToken cancellationToken = default);
    Task<AuthorizedMemberDto> AddAuthorizedMemberAsync(long customerId, long agreementId, CreateAuthorizedMemberRequest request, CancellationToken cancellationToken = default);
    Task RevokeAuthorizedMemberAsync(long customerId, long agreementId, long memberId, CancellationToken cancellationToken = default);
    Task<RevokeAuthorizedMemberResponseDto> RevokeAuthorizedMemberV1Async(long customerId, long agreementId, long memberId, CancellationToken cancellationToken = default);
    Task<TransferPreviewDto> GetTransferPreviewAsync(long customerId, long agreementId, long? requestedFacilityId = null, long? requestedUnitTypeId = null, DateOnly? moveOutDate = null, CancellationToken cancellationToken = default);
    Task<UnitTransferRequestDto> RequestUnitTransferAsync(long customerId, long agreementId, CreateTransferRequest request, CancellationToken cancellationToken = default);
    Task<UnitTransferRequestDto> AcceptTransferFeesAsync(long customerId, long transferRequestId, AcceptTransferFeesRequest? request = null, CancellationToken cancellationToken = default);
    Task<UnitTransferRequestDto?> GetLatestTransferRequestAsync(long customerId, long agreementId, CancellationToken cancellationToken = default);
    Task<UnitTransferRequestDto> RescheduleTransferAsync(long customerId, long transferRequestId, RescheduleTransferRequest request, CancellationToken cancellationToken = default);
    Task<bool> CancelTransferRequestAsync(long customerId, long transferRequestId, CancellationToken cancellationToken = default);
    Task<bool> CancelRenewalAsync(long customerId, long renewalId, CancellationToken cancellationToken = default);
    Task<bool> CancelInvoiceAsync(long customerId, long invoiceId, CancellationToken cancellationToken = default);

    // MODULE 4: Customer submits bank account information for deposit refund
    Task<CustomerRefundBankInfoDto> SubmitRefundBankInfoAsync(
        long customerId,
        long refundId,
        CustomerSubmitRefundBankInfoRequest request,
        CancellationToken cancellationToken = default);

    // Refunds still waiting for the customer to provide bank info (works even after the agreement ended).
    Task<IReadOnlyList<CustomerPendingRefundDto>> GetPendingBankInfoRefundsAsync(
        long customerId,
        CancellationToken cancellationToken = default);
}
