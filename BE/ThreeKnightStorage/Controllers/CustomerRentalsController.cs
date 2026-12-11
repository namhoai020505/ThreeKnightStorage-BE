using ThreeKnightStorage.Contracts.Customer;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Controllers;

[ApiController]
[Route("api/customer/rentals")]
[Authorize(Roles = RoleConstants.Customer)]
public class CustomerRentalsController : ControllerBase
{
    private readonly ICustomerRentalService _rentalService;
    private readonly ICustomerStoredItemService _itemService;
    private readonly ILogger<CustomerRentalsController> _logger;

    public CustomerRentalsController(
        ICustomerRentalService rentalService,
        ICustomerStoredItemService itemService,
        ILogger<CustomerRentalsController> logger)
    {
        _rentalService = rentalService;
        _itemService = itemService;
        _logger = logger;
    }

    /// <summary>
    /// Retrieves active and expiring rental agreements belonging to the authenticated customer (My Rentals).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RentalSummaryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyRentals(CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var rentals = await _rentalService.GetMyRentalsAsync(customerId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<RentalSummaryDto>>.Ok(rentals, "Retrieved rental agreements successfully."));
    }

    /// <summary>
    /// Retrieves unit keypad PIN and short-lived time-based Gate QR Token (BR-RSV-04, BR-REN-03).
    /// </summary>
    [HttpGet("{agreementId:long}/access-credentials")]
    [ProducesResponseType(typeof(ApiResponse<AccessCredentialDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAccessCredentials(
        [FromRoute] long agreementId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var credentials = await _rentalService.GetAccessCredentialsAsync(customerId, agreementId, cancellationToken);
        return Ok(ApiResponse<AccessCredentialDto>.Ok(credentials, "Retrieved access credentials successfully."));
    }

    /// <summary>
    /// Allows customer to change their storage unit keypad PIN (BR-REN-03).
    /// Returns 202 Accepted with sync status while IoT lock synchronizes asynchronously.
    /// </summary>
    [HttpPut("{agreementId:long}/change-pin")]
    [ProducesResponseType(typeof(ApiResponse<ChangePinResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ChangePinResponseDto>), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ChangePin(
        [FromRoute] long agreementId,
        [FromBody] ChangePinRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.ChangePinAsync(customerId, agreementId, request, cancellationToken);
        if (result.SyncStatus == PinSyncStatusConstants.Pending)
        {
            return Accepted(ApiResponse<ChangePinResponseDto>.Ok(result, result.Message));
        }

        return Ok(ApiResponse<ChangePinResponseDto>.Ok(result, result.Message));
    }

    /// <summary>
    /// Verifies customer PIN and triggers remote unlock for the assigned storage unit door.
    /// </summary>
    [HttpPost("{agreementId:long}/unlock")]
    [ProducesResponseType(typeof(ApiResponse<UnlockStorageUnitResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UnlockUnit(
        [FromRoute] long agreementId,
        [FromBody] UnlockStorageUnitRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.UnlockUnitAsync(customerId, agreementId, request, cancellationToken);
        return Ok(ApiResponse<UnlockStorageUnitResponseDto>.Ok(result, result.Message));
    }

    /// <summary>
    /// Retrieves check-in handover record, inspection condition, and photos (BR-FIN-02, BR-OPS-02).
    /// </summary>
    [HttpGet("{agreementId:long}/handover")]
    [ProducesResponseType(typeof(ApiResponse<HandoverRecordDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetHandoverRecord(
        [FromRoute] long agreementId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var handover = await _rentalService.GetHandoverRecordAsync(customerId, agreementId, cancellationToken);
        return Ok(ApiResponse<HandoverRecordDto>.Ok(handover, "Retrieved handover record successfully."));
    }

    /// <summary>
    /// Declares stored items and item risk classifications in a rental storage unit.
    /// </summary>
    [HttpPost("{agreementId:long}/items")]
    [ProducesResponseType(typeof(ApiResponse<RentalStoredItemsResponseDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeclareStoredItems(
        [FromRoute] long agreementId,
        [FromBody] DeclareStoredItemsRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _itemService.DeclareStoredItemsAsync(customerId, agreementId, request, cancellationToken);
        return CreatedAtAction(
            nameof(GetDeclaredStoredItems), 
            new { agreementId = result.AgreementId }, 
            ApiResponse<RentalStoredItemsResponseDto>.Ok(result, StoredItemMessages.DeclaredSuccess));
    }

    /// <summary>
    /// Retrieves the list of declared stored items for a specific rental agreement, with optional search and category filters.
    /// </summary>
    [HttpGet("{agreementId:long}/items")]
    [ProducesResponseType(typeof(ApiResponse<RentalStoredItemsResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDeclaredStoredItems(
        [FromRoute] long agreementId,
        [FromQuery] string? search,
        [FromQuery] string? category,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _itemService.GetDeclaredStoredItemsAsync(customerId, agreementId, search, category, cancellationToken);
        return Ok(ApiResponse<RentalStoredItemsResponseDto>.Ok(result, StoredItemMessages.RetrievedSuccess));
    }

    /// <summary>
    /// Updates an existing stored item in a rental storage unit.
    /// </summary>
    [HttpPut("{agreementId:long}/items/{itemId:long}")]
    [ProducesResponseType(typeof(ApiResponse<StoredItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateStoredItem(
        [FromRoute] long agreementId,
        [FromRoute] long itemId,
        [FromBody] UpdateStoredItemRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _itemService.UpdateStoredItemAsync(customerId, agreementId, itemId, request, cancellationToken);
        return Ok(ApiResponse<StoredItemDto>.Ok(result, StoredItemMessages.UpdatedSuccess));
    }

    /// <summary>
    /// Deletes a stored item from a rental storage unit.
    /// </summary>
    [HttpDelete("{agreementId:long}/items/{itemId:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteStoredItem(
        [FromRoute] long agreementId,
        [FromRoute] long itemId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        await _itemService.DeleteStoredItemAsync(customerId, agreementId, itemId, cancellationToken);
        return Ok(ApiResponse.Ok(StoredItemMessages.DeletedSuccess));
    }

    /// <summary>
    /// Retrieves immutable change history of declared stored items for a rental agreement.
    /// </summary>
    [HttpGet("{agreementId:long}/items/history")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<StoredItemHistoryEntryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStoredItemHistory(
        [FromRoute] long agreementId,
        [FromQuery] long? itemId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _itemService.GetStoredItemHistoryAsync(customerId, agreementId, itemId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<StoredItemHistoryEntryDto>>.Ok(result, StoredItemMessages.HistoryRetrievedSuccess));
    }

    /// <summary>
    /// Requests move-out and return inspection for a rental agreement (Flow 6 & BR-FIN-02).
    /// </summary>
    [HttpPost("{agreementId:long}/move-out")]
    [ProducesResponseType(typeof(ApiResponse<MoveOutResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RequestMoveOut(
        [FromRoute] long agreementId,
        [FromBody] RequestMoveOutRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.RequestMoveOutAsync(customerId, agreementId, request, cancellationToken);
        return Ok(ApiResponse<MoveOutResponseDto>.Ok(result, "Move-out request submitted successfully."));
    }

    /// <summary>
    /// Previews estimated deposit refund before move-out (BR-FIN-02).
    /// </summary>
    [HttpGet("{agreementId:long}/refund-preview")]
    [ProducesResponseType(typeof(ApiResponse<RefundPreviewDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRefundPreview(
        [FromRoute] long agreementId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.GetRefundPreviewAsync(customerId, agreementId, cancellationToken);
        return Ok(ApiResponse<RefundPreviewDto>.Ok(result, "Estimated refund preview retrieved successfully."));
    }

    /// <summary>
    /// Requests manual agreement renewal (Flow 6).
    /// </summary>
    [HttpPost("{agreementId:long}/renew")]
    [ProducesResponseType(typeof(ApiResponse<RenewAgreementResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RenewAgreement(
        [FromRoute] long agreementId,
        [FromBody] RenewAgreementRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.RenewAgreementAsync(customerId, agreementId, request, cancellationToken);
        return Ok(ApiResponse<RenewAgreementResponseDto>.Ok(result, "Agreement renewal requested successfully."));
    }

    /// <summary>
    /// Gets authorized access members for a rental agreement (Deprecated in v3.0).
    /// </summary>
    [HttpGet("{agreementId:long}/authorized-members")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AuthorizedMemberDto>>), StatusCodes.Status410Gone)]
    public Task<IActionResult> GetAuthorizedMembers(
        [FromRoute] long agreementId,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IActionResult>(StatusCode(StatusCodes.Status410Gone,
            ApiResponse.Fail("Tính năng ủy quyền truy cập kho đã ngừng hỗ trợ theo chính sách an ninh v3.0.")));
    }

    /// <summary>
    /// Adds a new authorized access member to a rental agreement (Deprecated in v3.0).
    /// </summary>
    [HttpPost("{agreementId:long}/authorized-members")]
    [ProducesResponseType(typeof(ApiResponse<AuthorizedMemberDto>), StatusCodes.Status410Gone)]
    public Task<IActionResult> AddAuthorizedMember(
        [FromRoute] long agreementId,
        [FromBody] CreateAuthorizedMemberRequest request,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IActionResult>(StatusCode(StatusCodes.Status410Gone,
            ApiResponse.Fail("Tính năng ủy quyền truy cập kho đã ngừng hỗ trợ theo chính sách an ninh v3.0.")));
    }

    /// <summary>
    /// Revokes an authorized access member (Deprecated in v3.0).
    /// </summary>
    [HttpDelete("{agreementId:long}/authorized-members/{memberId:long}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status410Gone)]
    public Task<IActionResult> RevokeAuthorizedMember(
        [FromRoute] long agreementId,
        [FromRoute] long memberId,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IActionResult>(StatusCode(StatusCodes.Status410Gone,
            ApiResponse.Fail("Tính năng ủy quyền truy cập kho đã ngừng hỗ trợ theo chính sách an ninh v3.0.")));
    }

    /// <summary>
    /// Gets transfer preview and price difference calculation for upgrading/transferring a unit.
    /// </summary>
    [HttpGet("{agreementId:long}/transfer-preview")]
    [ProducesResponseType(typeof(ApiResponse<TransferPreviewDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTransferPreview(
        [FromRoute] long agreementId,
        [FromQuery] long? requestedFacilityId,
        [FromQuery] long? targetFacilityId,
        [FromQuery] long? requestedUnitTypeId,
        [FromQuery] long? targetUnitTypeId,
        [FromQuery] DateOnly? moveOutDate,
        [FromQuery] DateOnly? targetMoveDate,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var effFacilityId = requestedFacilityId ?? targetFacilityId;
        var effUnitTypeId = requestedUnitTypeId ?? targetUnitTypeId;
        var effDate = moveOutDate ?? targetMoveDate;

        var result = await _rentalService.GetTransferPreviewAsync(
            customerId,
            agreementId,
            effFacilityId,
            effUnitTypeId,
            effDate,
            cancellationToken);

        return Ok(ApiResponse<TransferPreviewDto>.Ok(result, "Retrieved transfer preview successfully."));
    }

    /// <summary>
    /// Requests unit transfer or size upgrade (Flow 3 & BR-RSV-04).
    /// </summary>
    [HttpGet("{agreementId:long}/transfer-request")]
    public async Task<IActionResult> GetLatestTransferRequest(long agreementId, CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId)) return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        var result = await _rentalService.GetLatestTransferRequestAsync(customerId, agreementId, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<UnitTransferRequestDto?>.Ok(result, "Retrieved latest transfer request."));
    }

    [HttpPost("{agreementId:long}/transfer-request")]
    [ProducesResponseType(typeof(ApiResponse<UnitTransferRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RequestUnitTransfer(
        [FromRoute] long agreementId,
        [FromBody] CreateTransferRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.RequestUnitTransferAsync(customerId, agreementId, request, cancellationToken);
        return Ok(ApiResponse<UnitTransferRequestDto>.Ok(result, "Unit transfer requested successfully."));
    }

    /// <summary>
    /// Reschedules a transfer at most twice, at least 24 hours before the currently scheduled affected date.
    /// </summary>
    [HttpPut("transfer-requests/{transferRequestId:long}/reschedule")]
    [ProducesResponseType(typeof(ApiResponse<UnitTransferRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RescheduleTransfer(
        [FromRoute] long transferRequestId,
        [FromBody] RescheduleTransferRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.RescheduleTransferAsync(customerId, transferRequestId, request, cancellationToken);
        return Ok(ApiResponse<UnitTransferRequestDto>.Ok(result, "Transfer schedule updated successfully."));
    }

    /// <summary>
    /// Cancels a pending unit transfer request and releases the held target unit.
    /// </summary>
    [HttpPost("transfer-requests/{transferRequestId:long}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelTransferRequest(
        [FromRoute] long transferRequestId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.CancelTransferRequestAsync(customerId, transferRequestId, cancellationToken);
        return Ok(ApiResponse<bool>.Ok(result, "Unit transfer request cancelled successfully."));
    }

    /// <summary>
    /// Confirms customer acceptance of the itemized transfer fee quote before Manager approval and payment collection.
    /// </summary>
    [HttpPost("transfer-requests/{transferRequestId:long}/accept-fees")]
    [ProducesResponseType(typeof(ApiResponse<UnitTransferRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AcceptTransferFees(
        [FromRoute] long transferRequestId,
        [FromBody] AcceptTransferFeesRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.AcceptTransferFeesAsync(customerId, transferRequestId, request, cancellationToken);
        return Ok(ApiResponse<UnitTransferRequestDto>.Ok(result, "Transfer fee quote accepted successfully."));
    }

    /// <summary>
    /// Cancels a pending rental agreement renewal request.
    /// </summary>
    [HttpPost("renewals/{renewalId:long}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelRenewal(
        [FromRoute] long renewalId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.CancelRenewalAsync(customerId, renewalId, cancellationToken);
        return Ok(ApiResponse<bool>.Ok(result, "Rental renewal request cancelled successfully."));
    }

    /// <summary>
    /// Cancels an unpaid invoice and voids associated pending holds.
    /// </summary>
    [HttpPost("invoices/{invoiceId:long}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelInvoice(
        [FromRoute] long invoiceId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.CancelInvoiceAsync(customerId, invoiceId, cancellationToken);
        return Ok(ApiResponse<bool>.Ok(result, "Invoice cancelled successfully."));
    }

    private bool TryGetCustomerId(out long customerId)
    {
        customerId = 0;
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return !string.IsNullOrEmpty(userIdClaim) && long.TryParse(userIdClaim, out customerId);
    }

    /// <summary>
    /// Khách hàng gửi thông tin tài khoản ngân hàng để nhận hoàn tiền cọc (MODULE 4).
    /// </summary>
    [HttpPost("refund-requests/{id:long}/bank-info")]
    [HttpPost("refunds/{id:long}/bank-info")]
    [ProducesResponseType(typeof(ApiResponse<CustomerRefundBankInfoDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SubmitRefundBankInfo(
        [FromRoute] long id,
        [FromBody] CustomerSubmitRefundBankInfoRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.SubmitRefundBankInfoAsync(customerId, id, request, cancellationToken);
        return Ok(ApiResponse<CustomerRefundBankInfoDto>.Ok(result, "Bank information for refund recorded successfully."));
    }

    /// <summary>
    /// Danh sách khoản hoàn cọc đang chờ khách nhập STK (kể cả khi hợp đồng đã kết thúc).
    /// </summary>
    [HttpGet("refunds/pending-bank-info")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CustomerPendingRefundDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPendingBankInfoRefunds(CancellationToken cancellationToken)
    {
        if (!TryGetCustomerId(out var customerId))
        {
            return Unauthorized(ApiResponse.Fail("Cannot identify customer identity from token."));
        }

        var result = await _rentalService.GetPendingBankInfoRefundsAsync(customerId, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<CustomerPendingRefundDto>>.Ok(result, "Pending refunds retrieved successfully."));
    }
}