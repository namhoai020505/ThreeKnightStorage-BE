namespace ThreeKnightStorage.Domain.Constants;

public static class RoleConstants
{
    public const string Customer = "storage_customer";
    public const string FacilityStaff = "facility_staff";
    public const string FacilityManager = "facility_manager";
    public const string BusinessOperationsManager = "business_operations_manager";
    public const string SystemAdministrator = "system_administrator";
    public const string SystemAdmin = "system_administrator";

    public const string Staff = "facility_staff";
    public const string Manager = "facility_manager";
    public const string Operations = "business_operations_manager";
    public const string Admin = "system_administrator";

    // Strict, separated authorization role policies aligned with SWP391 5-role RBAC
    public const string CustomerOnly = "Customer,storage_customer";
    public const string AdminOnly = "system_administrator,Admin";
    public const string OperationsOnly = "business_operations_manager,BusinessOperationsManager";
    public const string FacilityManagerOnly = "facility_manager,Manager";
    public const string OperationsOrFacilityManager = "business_operations_manager,BusinessOperationsManager,facility_manager,Manager";
    public const string OperationsOrAdmin = "business_operations_manager,BusinessOperationsManager,system_administrator,Admin";
    public const string StaffOrManager = "Staff,Manager,facility_staff,facility_manager";
    public const string StaffOrManagerOrAdmin = "Staff,Manager,Admin,facility_staff,facility_manager,system_administrator";
    public const string OperationsOrManager = "BusinessOperationsManager,Manager,business_operations_manager,facility_manager";

    public const string LegacyManagerAssignmentAlias = "manager";

    public const string CustomerDisplay = "Customer";
    public const string StaffDisplay = "Staff";
    public const string ManagerDisplay = "Manager";
    public const string StaffOrManagerDisplay = "Staff,Manager";
    public const string OperationsDisplay = "Business Operations Manager";
    public const string BusinessOperationsManagerClaimAlias = "BusinessOperationsManager";
    public const string AdminDisplay = "Admin";
}
