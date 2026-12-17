using ThreeKnightStorage.Domain.Common;

namespace ThreeKnightStorage.Domain.Errors;

public static class OperationsErrors
{
    public static readonly Error FacilityNotFound = Error.NotFound("Operations.FacilityNotFound", "The facility was not found.");
    public static readonly Error UnitTypeNotFound = Error.NotFound("Operations.UnitTypeNotFound", "The storage unit type was not found.");
    public static readonly Error RateNotFound = Error.NotFound("Operations.RateNotFound", "The facility rate was not found.");
    public static readonly Error FeeNotFound = Error.NotFound("Operations.FeeNotFound", "The fee rule was not found.");
    public static readonly Error PromotionNotFound = Error.NotFound("Operations.PromotionNotFound", "The promotion was not found.");
    public static readonly Error FacilityCodeAlreadyExists = Error.Conflict("Operations.FacilityCodeAlreadyExists", "A facility with this code already exists.");
    public static readonly Error PromotionCodeAlreadyExists = Error.Conflict("Operations.PromotionCodeAlreadyExists", "A promotion with this code already exists.");
    public static readonly Error RatePeriodOverlaps = Error.Conflict("Operations.RatePeriodOverlaps", "A rate already exists for this facility, unit type and overlapping effective period.");
    public static readonly Error FeePeriodOverlaps = Error.Conflict("Operations.FeePeriodOverlaps", "A fee rule already exists for this scope, code and overlapping effective period.");
    public static readonly Error RateOverlap = Error.Conflict("Operations.RateOverlap", "A rate already exists for this facility, unit type and overlapping effective period.");
    public static readonly Error FeeOverlap = Error.Conflict("Operations.FeeOverlap", "A fee rule already exists for this scope, code and overlapping effective period.");
    public static readonly Error RateInUse = Error.Conflict("Operations.RateInUse", "A rate referenced by a reservation cannot be changed; create a new rate period instead.");
    public static readonly Error PriceOutsideRange = Error.Validation("Operations.PriceOutsideRange", "The monthly rate must fall within an effective price range for this unit type.");
    public static readonly Error DuplicatePromotionCode = Error.Conflict("Operations.DuplicatePromotionCode", "A promotion with this code already exists.");
    public static readonly Error DuplicateFacilityCode = Error.Conflict("Operations.DuplicateFacilityCode", "A facility with this code already exists.");
    public static readonly Error InvalidTimezone = Error.Validation("Operations.InvalidTimezone", "Timezone must be a valid time zone identifier.");
    public static readonly Error Conflict = Error.Conflict("Operations.Conflict", "The requested update conflicts with existing operations data.");
    public static readonly Error InvalidRequest = Error.Validation("Operations.InvalidRequest", "The operations request is invalid.");
    public static readonly Error InvalidDates = Error.Validation("Operations.InvalidDates", "The end of the effective period must be later than its start.");
    public static readonly Error InvalidMoney = Error.Validation("Operations.InvalidMoney", "Monetary amounts must be non-negative, within numeric(14,2), and use at most two decimal places.");
    public static readonly Error InvalidFeeRule = Error.Validation("Operations.InvalidFeeRule", "The fee type, calculation method or applicable amount is invalid.");
    public static readonly Error InvalidConditions = Error.Validation("Operations.InvalidConditions", "Fee conditions must be a valid JSON object.");
    public static readonly Error InvalidLateFee = Error.Validation("Operations.InvalidLateFee", "Late fees must specify a valid flat/per-day amount or percentage rate with valid conditions.");
    public static readonly Error InvalidPromotion = Error.Validation("Operations.InvalidPromotion", "The promotion discount, limits or effective period is invalid.");
    public static readonly Error InvalidPromotionRule = Error.Validation("Operations.InvalidPromotionRule", "Promotion rules support one facility eq, unit_type eq and minimum_months gte rule each, with positive integer values.");
    public static readonly Error InvalidFacility = Error.Validation("Operations.InvalidFacility", "The facility details, coordinates, hours, status or time zone are invalid.");
    public static readonly Error InvalidQuery = Error.Validation("Operations.InvalidQuery", "The query parameters are invalid.");
    public static readonly Error FeeChangeReasonRequired = Error.Validation("Operations.FeeChangeReasonRequired", "Vui lòng nhập lý do thay đổi biểu phí để lưu lịch sử kiểm toán.");
    public static readonly Error CleaningFeeUnitTypeRequired = Error.Validation("Operations.CleaningFeeUnitTypeRequired", "Phí vệ sinh kho cũ phải gắn với một loại kho (UnitTypeId) hợp lệ.");
    public static readonly Error FeeRuleInUse = Error.Conflict("Operations.FeeRuleInUse", "Biểu phí đã được áp dụng cho yêu cầu chuyển kho hoặc đã có hiệu lực; vui lòng tạo phiên bản hiệu lực mới thay vì sửa hồi tố.");
    public static readonly Error InvalidPolicyType = Error.Validation("Operations.InvalidPolicyType", "Loại chính sách không hợp lệ.");
    public static readonly Error InvalidPolicyContent = Error.Validation("Operations.InvalidPolicyContent", "Nội dung chính sách phải là JSON object hợp lệ.");
    public static readonly Error DuplicatePolicyVersion = Error.Conflict("Operations.DuplicatePolicyVersion", "Phiên bản chính sách này đã tồn tại cho loại chính sách tương ứng.");
    public static readonly Error PolicyPeriodOverlaps = Error.Conflict("Operations.PolicyPeriodOverlaps", "Thời gian hiệu lực của phiên bản chính sách bị trùng lặp với phiên bản khác.");
    public static readonly Error PriceRangeNotFound = Error.NotFound("Operations.PriceRangeNotFound", "Không tìm thấy khung giá cho loại kho tương ứng.");
    public static readonly Error InvalidPriceRange = Error.Validation("Operations.InvalidPriceRange", "Giá trần (MaxMonthlyRate) phải lớn hơn hoặc bằng giá sàn (MinMonthlyRate).");
    public static readonly Error PriceRangeOverlap = Error.Conflict("Operations.PriceRangeOverlap", "Khung giá bị trùng thời gian hiệu lực với khung giá hiện có của loại kho này.");
    public static readonly Error InvalidAccessEventResultFilter = Error.Validation("Operations.InvalidAccessEventResultFilter", "Result filter must be one of: granted_and_denied, all, granted, denied, or error.");
    public const string DateRangeTooLargeCode = "Operations.DateRangeTooLarge";
    public static Error DateRangeTooLargeFor(int maxDays) => Error.Validation(DateRangeTooLargeCode, $"Date range cannot exceed {maxDays} days.");
    public static readonly Error InvalidTransferLimitValue = Error.Validation("Operations.InvalidTransferLimitValue", "Giá trị giới hạn chuyển kho nằm ngoài phạm vi hợp lệ.");
    public static readonly Error TransferLimitReasonRequired = Error.Validation("Operations.TransferLimitReasonRequired", "Vui lòng nhập lý do điều chỉnh giới hạn chuyển kho.");
}
