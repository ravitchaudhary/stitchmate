using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StitchMate.Application.Common;
using StitchMate.Application.Features;

namespace StitchMate.API.Controllers;

/// <summary>Inbox, device registration and preferences for the signed-in user (any app).</summary>
[Route("api/v1/notifications"), Authorize]
public class NotificationsController(NotificationService svc) : ApiBase
{
    [HttpGet] public Task<PagedResult<NotificationDto>> List([FromQuery] bool unreadOnly, int page = 1, int pageSize = 30, CancellationToken ct = default) => svc.ListAsync(unreadOnly, page, pageSize, ct);
    [HttpGet("unread-count")] public async Task<object> Unread(CancellationToken ct) => new { count = await svc.UnreadCountAsync(ct) };
    [HttpPost("{id:guid}/read")] public async Task<IActionResult> Read(Guid id, CancellationToken ct) { await svc.MarkReadAsync(id, ct); return NoContent(); }
    [HttpPost("read-all")] public async Task<IActionResult> ReadAll(CancellationToken ct) { await svc.MarkAllReadAsync(ct); return NoContent(); }
    [HttpPost("devices")] public async Task<IActionResult> Register(RegisterDeviceRequest r, CancellationToken ct) { await svc.RegisterDeviceAsync(r, ct); return NoContent(); }
    [HttpPost("devices/unregister")] public async Task<IActionResult> Unregister(UnregisterDeviceRequest r, CancellationToken ct) { await svc.UnregisterDeviceAsync(r.Token, ct); return NoContent(); }
    [HttpGet("preferences")] public Task<NotificationPrefs> Prefs(CancellationToken ct) => svc.GetPrefsAsync(ct);
    [HttpPut("preferences")] public Task<NotificationPrefs> SetPrefs(NotificationPrefs p, CancellationToken ct) => svc.SetPrefsAsync(p, ct);
}

public record FeatureFlags(bool CompanyFabric, decimal DepositPercent);

/// <summary>Which optional facilities are switched on, so every app can show or hide them.</summary>
[Route("api/v1/features"), Microsoft.AspNetCore.Authorization.Authorize]
public class FeaturesController(StitchMate.Application.Common.ISettings settings) : ApiBase
{
    [HttpGet] public async Task<FeatureFlags> Get(CancellationToken ct) => new(await settings.GetAsync<bool>("fabric.company_enabled", ct), await settings.GetAsync<decimal>("pricing.deposit_percent", ct));
}
