using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Auth;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Infrastructure.Services;

public sealed class CapabilitiesService(ThreeKnightStorageDbContext db) : ICapabilitiesService
{
    private static readonly IReadOnlyList<string> CustomerPermissions = new[]
    {
        "catalog:view",
        "reservation:create",
        "agreement:view",
        "unit:access",
        "unit:transfer",
        "unit:move_out",
        "invoice:view",
        "payment:create",
        "support:ticket"
    };

    private static readonly IReadOnlyList<string> StaffPermissions = new[]
    {
        "shift:view",
        "handover:check",
        "qr:verify",
        "qr:confirm",
        "unit:list",
        "unit:view",
        "unit:update_status",
        "unit:lock",
        "ticket:list",
        "ticket:assign",
        "ticket:propose_charge",
        "ticket:complete"
    };

    // Facility Manager: scoped to assigned facilities (views rates & submits rate change proposals for Operations approval)
    private static readonly IReadOnlyList<string> ManagerPermissions = new[]
    {
        "shift:view",
        "facility:dashboard",
        "facility:rentals",
        "facility:units",
        "facility:unit_status",
        "facility:map_layout",
        "facility:transfer_requests",
        "facility:staff_list",
        "facility:staff_tasks",
        "facility:refund_approvals",
        "facility:charge_proposals",
        "facility:debts",
        "pricing:rates_view",
        "pricing:rate_change_request",
        "pricing:fees_view",
        "policies:view"
    };

    // Business Operations Manager: system-wide facilities, policies, direct facility rates, rate-change approvals, fees, promotions & reports
    private static readonly IReadOnlyList<string> OperationsPermissions = new[]
    {
        "operations:dashboard",
        "operations:facilities_manage",
        "operations:policies_manage",
        "pricing:rates_manage",
        "pricing:rate_change_approve",
        "pricing:fees_manage",
        "pricing:fees_view",
        "promotions:manage",
        "reports:system_view",
        "reports:system_export"
    };

    // System Administrator: user accounts, roles, data access scopes, login history & audit logs ONLY
    private static readonly IReadOnlyList<string> AdminPermissions = new[]
    {
        "admin:users_manage",
        "admin:roles_manage",
        "admin:staff_assignments",
        "admin:audit_logs",
        "admin:login_histories",
        "facilities:view"
    };

    public async Task<UserCapabilitiesDto> GetUserCapabilitiesAsync(long userId, CancellationToken cancellationToken = default)
    {
        var user = await db.Users
            .AsNoTracking()
            .Include(u => u.UserRoleUsers).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user == null)
        {
            throw AppException.FromError(AdminErrors.UserNotFound);
        }

        var roles = user.UserRoleUsers
            .Where(ur => ur.Role != null)
            .Select(ur => ur.Role.Code)
            .ToList();

        if (roles.Count == 0)
        {
            roles.Add(RoleConstants.Customer);
        }

        var permissions = ResolvePermissionsForRoles(roles);

        var now = DateTimeOffset.UtcNow;
        var assignedFacilities = await db.StaffFacilityAssignments
            .AsNoTracking()
            .Where(a => a.EmployeeId == userId
                && a.StartsAt <= now
                && (a.EndsAt == null || a.EndsAt > now))
            .Select(a => a.FacilityId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return new UserCapabilitiesDto(
            UserId: user.Id,
            Email: user.Email,
            Roles: roles,
            Permissions: permissions,
            AssignedFacilityIds: assignedFacilities.Count > 0 ? assignedFacilities : null
        );
    }

    public static List<string> ResolvePermissionsForRoles(IEnumerable<string> roles)
    {
        var permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in roles)
        {
            switch (role.Trim().ToLowerInvariant())
            {
                case RoleConstants.SystemAdministrator:
                case "admin":
                    foreach (var p in AdminPermissions) permissions.Add(p);
                    break;
                case RoleConstants.BusinessOperationsManager:
                case "businessoperationsmanager":
                case "operations":
                    foreach (var p in OperationsPermissions) permissions.Add(p);
                    break;
                case RoleConstants.FacilityManager:
                case "manager":
                    foreach (var p in ManagerPermissions) permissions.Add(p);
                    break;
                case RoleConstants.FacilityStaff:
                case "staff":
                    foreach (var p in StaffPermissions) permissions.Add(p);
                    break;
                case RoleConstants.Customer:
                case "customer":
                    foreach (var p in CustomerPermissions) permissions.Add(p);
                    break;
            }
        }
        return permissions.ToList();
    }
}
