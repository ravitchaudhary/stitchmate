using StitchMate.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StitchMate.API.Infrastructure;
using StitchMate.Application.Common;
using StitchMate.Application.Features;

namespace StitchMate.API.Controllers;

/// <summary>The audit trail: searchable, exportable and verifiable. Read-only by design; entries can only be appended by the application.</summary>
[Route("api/v1/admin/audit-logs"), Permission("audit.view")]
public class AuditController(AuditService svc) : ApiBase
{
    private static AuditFilter F(string? from, string? to, Guid? userId, string? role, string? action, string? entity, string? entityId, string? category, string? q) => new(from, to, userId, role, action, entity, entityId, category, q);

    [HttpGet]
    public Task<PagedResult<AuditRow>> Search([FromQuery] string? from, string? to, Guid? userId, string? role, string? action, string? entity, string? entityId, string? category, string? q, int page = 1, int pageSize = 50, CancellationToken ct = default)
        => svc.SearchAsync(F(from, to, userId, role, action, entity, entityId, category, q), page, pageSize, ct);

    [HttpGet("{id:guid}")] public Task<AuditDetail> Detail(Guid id, CancellationToken ct) => svc.GetAsync(id, ct);
    [HttpGet("facets")] public Task<AuditFacets> Facets(CancellationToken ct) => svc.FacetsAsync(ct);
    [HttpGet("verify")] public Task<IntegrityResult> Verify([FromQuery] string? from, string? to, CancellationToken ct) => svc.VerifyAsync(from, to, ct);

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] string? from, string? to, Guid? userId, string? role, string? action, string? entity, string? entityId, string? category, string? q, CancellationToken ct)
    {
        var (bytes, count) = await svc.ExportCsvAsync(F(from, to, userId, role, action, entity, entityId, category, q), ct);
        Response.Headers["X-Row-Count"] = count.ToString();
        return File(bytes, "text/csv; charset=utf-8", $"audit-log-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }
}

[Route("api/v1/admin/settings"), Permission("settings.manage")]
public class SettingsController(SettingsService svc) : ApiBase
{
    [HttpGet] public Task<List<SettingDto>> List(CancellationToken ct) => svc.ListAsync(ct);
    [HttpPut] public Task<List<SettingDto>> Update(UpdateSettingsRequest r, CancellationToken ct) => svc.UpdateAsync(r, ct);
    [HttpPost("email/test")] public async Task<IActionResult> TestEmail(TestEmailRequest r, CancellationToken ct) { await svc.SendTestEmailAsync(r.To, ct); return NoContent(); }
}

[Route("api/v1/admin/notification-templates"), Permission("templates.manage")]
public class NotificationTemplatesController(NotificationTemplateService svc) : ApiBase
{
    [HttpGet] public Task<List<TemplateDto>> List(CancellationToken ct) => svc.ListAsync(ct);
    [HttpPut("{key}")] public Task<TemplateDto> Update(string key, UpdateTemplateRequest r, CancellationToken ct) => svc.UpdateAsync(key, r, ct);
    /// <summary>Restores the built-in wording.</summary>
    [HttpDelete("{key}")] public Task<TemplateDto> Reset(string key, CancellationToken ct) => svc.ResetAsync(key, ct);
    /// <summary>Sends the saved wording, with sample values, to the signed-in admin only.</summary>
    [HttpPost("{key}/test")] public Task<TemplateTestResult> Test(string key, CancellationToken ct) => svc.TestAsync(key, ct);
}

[Route("api/v1/admin/access"), Authorize(Roles = "Admin,OrderManager,Supervisor,InventoryStaff,ProductionTailor,QualityChecker")]
public class AccessController(AccessService svc) : ApiBase
{
    /// <summary>What the signed-in staff member may do right now (live, so the app can follow admin changes).</summary>
    [HttpGet("me"), Permission("dashboard.view", "orders.view", "production.view", "fabric.view", "reports.view", "reports.finance", "reports.production", "reports.inventory", "quality.inspect", "audit.view", "settings.manage", "templates.manage", "roles.manage", "staff.manage", "visits.view", "catalog.view", "customers.view", "measurements.review", "areas.manage")]
    public Task<MyAccess> Me(CancellationToken ct) => svc.MineAsync(ct);

    [HttpGet("roles"), Permission("roles.manage")] public Task<AccessOverview> Roles(CancellationToken ct) => svc.OverviewAsync(ct);
    [HttpPut("roles/{role}"), Permission("roles.manage")] public Task<AccessOverview> Update(UserRole role, UpdateRoleRequest r, CancellationToken ct) => svc.UpdateRoleAsync(role, r, ct);
    [HttpPost("roles/{role}/reset"), Permission("roles.manage")] public Task<AccessOverview> Reset(UserRole role, ReasonOnly r, CancellationToken ct) => svc.ResetRoleAsync(role, r.Reason, ct);
    [HttpPut("staff/{id:guid}/role"), Permission("roles.manage")] public async Task<IActionResult> ChangeRole(Guid id, ChangeRoleRequest r, CancellationToken ct) { await svc.ChangeUserRoleAsync(id, r, ct); return NoContent(); }
}
