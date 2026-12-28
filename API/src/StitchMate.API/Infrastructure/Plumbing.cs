using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;

namespace StitchMate.API.Infrastructure;

public class CurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private ClaimsPrincipal? P => http.HttpContext?.User;
    public Guid? UserId => Guid.TryParse(P?.FindFirstValue(ClaimTypes.NameIdentifier), out var g) ? g : null;
    public UserRole? Role => Enum.TryParse<UserRole>(P?.FindFirstValue(ClaimTypes.Role), out var r) ? r : null;
    public string? CorrelationId => http.HttpContext?.TraceIdentifier;
    public string? IpAddress => http.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public Guid RequireUserId() => UserId ?? throw new AppException("Unauthenticated.", 401);
}

public class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> log)
{
    public async Task Invoke(HttpContext ctx)
    {
        ctx.Response.Headers["X-Correlation-Id"] = ctx.TraceIdentifier;
        try { await next(ctx); }
        catch (AppException ex) { await Write(ctx, ex.StatusCode, ex.Message, ex.Code, ex.Extra); }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException) { await Write(ctx, 409, "This record was changed by someone else. Reload and try again."); }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException ex)
        {
            log.LogWarning(ex, "DB update failed {Cid}", ctx.TraceIdentifier);
            await Write(ctx, 409, "The change conflicts with existing data.");
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { ctx.Response.StatusCode = 499; }
        catch (Exception ex)
        {
            log.LogError(ex, "Unhandled error {Cid}", ctx.TraceIdentifier);
            await Write(ctx, 500, "An unexpected error occurred.");
        }
    }

    private static Task Write(HttpContext ctx, int status, string message, string? code = null, Dictionary<string, object?>? extra = null)
    {
        if (ctx.Response.HasStarted) return Task.CompletedTask;
        ctx.Response.StatusCode = status;
        var p = new ProblemDetails { Status = status, Title = message, Extensions = { ["correlationId"] = ctx.TraceIdentifier } };
        if (code != null) p.Extensions["code"] = code;
        if (extra != null) foreach (var (k, v) in extra) p.Extensions[k] = v;
        return ctx.Response.WriteAsJsonAsync(p);
    }
}

public static class Roles
{
    public const string Admin = nameof(UserRole.Admin);
    public const string BackOffice = "Admin,OrderManager,Supervisor";
    public const string Management = "Admin,OrderManager";
    public const string Field = nameof(UserRole.AssistantTailor);
    public const string Inventory = "Admin,InventoryStaff";
    public const string Production = "Admin,OrderManager,Supervisor,ProductionTailor";
    public const string Quality = "Admin,Supervisor,QualityChecker";
    public const string AllStaff = "Admin,OrderManager,Supervisor,AssistantTailor,InventoryStaff,ProductionTailor,QualityChecker";
    public const string Customer = nameof(UserRole.Customer);
}
