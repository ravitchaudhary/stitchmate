using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record PermissionInfo(string Key, string Name, string Description, bool Sensitive, bool AdminOnly, string[] Needs);
public record PermissionModule(string Name, List<PermissionInfo> Permissions);
public record RoleMember(Guid Id, string FullName, string Email, bool IsActive, DateTime? LastLoginUtc);
public record RoleAccessDto(string Role, string Name, string Description, string Kind, List<string> Permissions, List<string> Defaults, bool IsCustomised, DateTime? ChangedAtUtc, int ActiveMembers, List<RoleMember> Members);
public record AccessOverview(List<PermissionModule> Modules, List<RoleAccessDto> Roles);
public record MyAccess(string Role, List<string> Permissions);
public record UpdateRoleRequest(List<string> Permissions, string Reason);
public record ReasonOnly(string Reason);
public record ChangeRoleRequest(UserRole Role, string Reason);

/// <summary>
/// Manages which permissions each back-office role holds, and which role each staff member has.
/// Admin always keeps every permission, staff/role management can never be delegated, and every change needs a reason and is audited.
/// </summary>
public class AccessService(IAppDbContext db, ICurrentUser user, IPermissionService perms)
{
    private static readonly UserRole[] Assignable = [UserRole.Admin, UserRole.OrderManager, UserRole.Supervisor, UserRole.InventoryStaff, UserRole.ProductionTailor, UserRole.QualityChecker];

    public async Task<MyAccess> MineAsync(CancellationToken ct)
    {
        var role = user.Role ?? throw AppException.Forbidden();
        var live = await perms.LiveUserAsync(user.RequireUserId(), ct);
        if (live is null || !live.Value.Active) throw AppException.Forbidden();
        var set = await perms.ForRoleAsync(live.Value.Role, ct);
        return new MyAccess(live.Value.Role.ToString(), set.OrderBy(x => x).ToList());
    }

    public async Task<AccessOverview> OverviewAsync(CancellationToken ct)
    {
        var modules = PermissionCatalog.All.GroupBy(p => p.Module).Select(g => new PermissionModule(g.Key, g.Select(p => new PermissionInfo(p.Key, p.Name, p.Description, p.Sensitive, p.AdminOnly, p.Needs ?? [])).ToList())).ToList();
        var overrides = await db.RolePermissions.AsNoTracking().ToListAsync(ct);
        var people = await db.Users.AsNoTracking().Where(u => u.Role != UserRole.Customer).OrderBy(u => u.FullName)
            .Select(u => new { u.Role, M = new RoleMember(u.Id, u.FullName, u.Email, u.IsActive, u.LastLoginUtc) }).ToListAsync(ct);
        var roles = new List<RoleAccessDto>();
        foreach (var d in PermissionCatalog.Roles)
        {
            var eff = d.Kind == "fixed" ? new HashSet<string>() : await perms.ForRoleAsync(d.Role, ct);
            var mine = overrides.Where(o => o.Role == d.Role).ToList();
            var members = people.Where(p => p.Role == d.Role).Select(p => p.M).ToList();
            roles.Add(new(d.Role.ToString(), d.Name, d.Description, d.Kind, PermissionCatalog.All.Select(p => p.Key).Where(eff.Contains).ToList(),
                d.Kind == "fixed" ? [] : PermissionCatalog.Defaults(d.Role).ToList(), mine.Count > 0, mine.Count == 0 ? null : mine.Max(m => m.ChangedAtUtc), members.Count(m => m.IsActive), members));
        }
        return new AccessOverview(modules, roles);
    }

    private static string Why(string? r) => string.IsNullOrWhiteSpace(r) || r.Trim().Length < 3 ? throw new AppException("Please say why you are making this change.") : r.Trim();

    public async Task<AccessOverview> UpdateRoleAsync(UserRole role, UpdateRoleRequest r, CancellationToken ct)
    {
        var reason = Why(r.Reason);
        var next = r.Permissions.Distinct().ToList();
        if (PermissionCatalog.Validate(role, next) is { } bad) throw new AppException(bad);
        var before = (await perms.ForRoleAsync(role, ct)).ToHashSet();
        var added = next.Where(p => !before.Contains(p)).OrderBy(x => x).ToList();
        var removed = before.Where(p => !next.Contains(p)).OrderBy(x => x).ToList();
        if (added.Count == 0 && removed.Count == 0) throw new AppException("Nothing has changed.");

        var defaults = PermissionCatalog.Defaults(role).ToHashSet();
        var rows = await db.RolePermissions.Where(x => x.Role == role).ToListAsync(ct);
        foreach (var p in PermissionCatalog.All.Where(p => !p.AdminOnly).Select(p => p.Key))
        {
            var want = next.Contains(p);
            var row = rows.FirstOrDefault(x => x.Permission == p);
            if (want == defaults.Contains(p)) { if (row != null) db.RolePermissions.Remove(row); }
            else if (row == null) db.RolePermissions.Add(new RolePermission { Role = role, Permission = p, Granted = want, ChangedByUserId = user.UserId });
            else if (row.Granted != want) { row.Granted = want; row.ChangedAtUtc = DateTime.UtcNow; row.ChangedByUserId = user.UserId; }
        }
        db.AuditLogs.Add(new AuditLog { Action = "RolePermissionsChanged", EntityName = nameof(RolePermission), EntityId = role.ToString(), OldValues = JsonSerializer.Serialize(new { removed }), NewValues = JsonSerializer.Serialize(new { added }), Reason = reason });
        await db.SaveChangesAsync(ct);
        perms.InvalidateRoles();
        return await OverviewAsync(ct);
    }

    public async Task<AccessOverview> ResetRoleAsync(UserRole role, string reason, CancellationToken ct)
    {
        if (!PermissionCatalog.IsConfigurable(role)) throw new AppException("This role's permissions cannot be changed.");
        reason = Why(reason);
        var rows = await db.RolePermissions.Where(x => x.Role == role).ToListAsync(ct);
        if (rows.Count == 0) throw new AppException("This role already has its default permissions.");
        db.RolePermissions.RemoveRange(rows);
        db.AuditLogs.Add(new AuditLog { Action = "RolePermissionsReset", EntityName = nameof(RolePermission), EntityId = role.ToString(), OldValues = JsonSerializer.Serialize(rows.ToDictionary(x => x.Permission, x => x.Granted)), Reason = reason });
        await db.SaveChangesAsync(ct);
        perms.InvalidateRoles();
        return await OverviewAsync(ct);
    }

    public async Task ChangeUserRoleAsync(Guid userId, ChangeRoleRequest r, CancellationToken ct)
    {
        var reason = Why(r.Reason);
        if (!Assignable.Contains(r.Role)) throw new AppException("Choose one of the back-office roles. Assistant tailors are managed on the Staff page.");
        if (userId == user.UserId) throw new AppException("You cannot change your own role. Ask another admin.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == userId && x.Role != UserRole.Customer, ct) ?? throw AppException.NotFound("Staff member");
        if (!Assignable.Contains(u.Role)) throw new AppException("Assistant tailors use the field app and cannot be moved to a back-office role.");
        if (u.Role == r.Role) throw new AppException("They already have this role.");
        if (u.Role == UserRole.Admin && u.IsActive && !await db.Users.AnyAsync(x => x.Id != userId && x.Role == UserRole.Admin && x.IsActive, ct))
            throw new AppException("This is the last active admin. Make someone else an admin first.");

        var old = u.Role;
        u.Role = r.Role;
        // Their tokens carry the old role; end every session so they sign in again with the new one.
        foreach (var t in await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAtUtc == null).ToListAsync(ct)) t.RevokedAtUtc = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { Action = "StaffRoleChanged", EntityName = nameof(AppUser), EntityId = userId.ToString(), OldValues = JsonSerializer.Serialize(new { role = old.ToString() }), NewValues = JsonSerializer.Serialize(new { role = r.Role.ToString(), person = u.FullName }), Reason = reason });
        await db.SaveChangesAsync(ct);
        perms.InvalidateUser(userId);
    }
}
