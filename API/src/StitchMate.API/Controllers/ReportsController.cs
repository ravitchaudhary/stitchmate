using StitchMate.API.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StitchMate.Application.Features;

namespace StitchMate.API.Controllers;

/// <summary>Admin-app reports. Each report is authorised individually by role inside the service.</summary>
[Route("api/v1/admin/reports"), Permission("reports.view", "reports.finance", "reports.production", "reports.inventory")]
public class ReportsController(ReportService svc) : ApiBase
{
    [HttpGet] public Task<List<ReportInfo>> List(CancellationToken ct) => svc.ListAsync(ct);

    /// <param name="from">First day, in India time (yyyy-MM-dd). Defaults to 29 days before <paramref name="to"/>.</param>
    /// <param name="to">Last day, inclusive. Defaults to today.</param>
    [HttpGet("{key}")] public Task<ReportResult> Run(string key, [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct) => svc.RunAsync(key, from, to, ct);
}

/// <summary>Trends and mix over a chosen period, compared with the period before it. Money is included only for roles with the sales permission.</summary>
[Route("api/v1/admin/analytics"), Permission("analytics.view")]
public class AnalyticsController(AnalyticsService svc) : ApiBase
{
    /// <param name="from">First day in India time (yyyy-MM-dd). Defaults to 29 days before <paramref name="to"/>.</param>
    /// <param name="to">Last day, inclusive. Defaults to today.</param>
    /// <param name="granularity">day, week, month, or auto.</param>
    [HttpGet] public Task<AnalyticsResult> Get([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? granularity, CancellationToken ct) => svc.RunAsync(from, to, granularity, ct);
}
