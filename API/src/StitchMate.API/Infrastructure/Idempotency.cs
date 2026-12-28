using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StitchMate.Application.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.API.Infrastructure;

/// <summary>
/// Exactly-once semantics for retried writes. The offline app sends a stable <c>Idempotency-Key</c> per queued action; if the first
/// attempt succeeded but the response was lost, the retry gets the stored response instead of repeating the change.
/// Only successful responses are stored, so a failed attempt can still be retried.
/// </summary>
public class IdempotentAttribute() : TypeFilterAttribute(typeof(IdempotentFilter));

public class IdempotentFilter(IAppDbContext db, ICurrentUser user, IOptions<JsonOptions> json) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        var key = ctx.HttpContext.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrEmpty(key) || user.UserId is null) { await next(); return; }
        if (key.Length > 100) { ctx.Result = new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Idempotency-Key is too long." }); return; }

        var uid = user.UserId.Value;
        var path = ctx.HttpContext.Request.Path.Value ?? "";
        var hash = Fingerprint(ctx, path);
        var existing = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == uid && r.Key == key);
        if (existing != null)
        {
            if (!string.Equals(existing.Path, path, StringComparison.OrdinalIgnoreCase) || existing.RequestHash != hash)
            { ctx.Result = new ObjectResult(new ProblemDetails { Status = 422, Title = "This Idempotency-Key was already used for a different request." }) { StatusCode = 422 }; return; }
            ctx.HttpContext.Response.Headers["Idempotent-Replay"] = "true";
            ctx.Result = new ContentResult { StatusCode = existing.StatusCode, Content = existing.ResponseJson ?? "", ContentType = existing.ResponseJson is null ? null : "application/json" };
            return;
        }

        var executed = await next();
        if (executed.Exception != null) return;

        int status; string? body = null;
        switch (executed.Result)
        {
            case ObjectResult o when (o.StatusCode ?? 200) is >= 200 and < 300:
                status = o.StatusCode ?? 200;
                body = o.Value is null ? null : JsonSerializer.Serialize(o.Value, o.Value.GetType(), json.Value.JsonSerializerOptions);
                break;
            case StatusCodeResult s when s.StatusCode is >= 200 and < 300: status = s.StatusCode; break;
            case EmptyResult: status = 200; break;
            default: return;
        }
        db.IdempotencyRecords.Add(new IdempotencyRecord { UserId = uid, Key = key, Path = path, RequestHash = hash, StatusCode = status, ResponseJson = body });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { /* a concurrent duplicate stored it first; the work was already applied once */ }
    }

    private string Fingerprint(ActionExecutingContext ctx, string path)
    {
        var req = ctx.HttpContext.Request;
        string content;
        if (req.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true) content = "multipart:" + req.ContentLength; // file uploads: size is enough to tell them apart
        else
        {
            var args = ctx.ActionArguments.Where(a => a.Value is not CancellationToken).OrderBy(a => a.Key).ToDictionary(a => a.Key, a => a.Value);
            content = JsonSerializer.Serialize(args, json.Value.JsonSerializerOptions);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path + "|" + content))).ToLowerInvariant();
    }
}
