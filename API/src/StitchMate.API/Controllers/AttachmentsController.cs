using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StitchMate.API.Infrastructure;
using StitchMate.Application.Features;
using StitchMate.Domain.Common;

namespace StitchMate.API.Controllers;

[Route("api/v1/attachments")]
public class AttachmentsController(AttachmentService svc) : ApiBase
{
    public class UploadForm { public AttachmentKind Kind { get; set; } public Guid? OrderId { get; set; } public IFormFile? File { get; set; } }

    /// <summary>Upload a JPEG/PNG (max 10 MB). Metadata such as GPS location is stripped server-side.</summary>
    [HttpPost, Authorize, RequestSizeLimit(12 * 1024 * 1024), EnableRateLimiting("uploads"), Idempotent]
    public async Task<AttachmentDto> Upload([FromForm] UploadForm form, CancellationToken ct)
    {
        if (form.File is null || form.File.Length == 0) throw new StitchMate.Application.Common.AppException("No file was uploaded.");
        await using var s = form.File.OpenReadStream();
        return await svc.UploadAsync(s, form.Kind, form.OrderId, ct);
    }

    /// <summary>Returns a short-lived signed link (10 min) for displaying the photo.</summary>
    [HttpGet("{id:guid}/url"), Authorize]
    public Task<AttachmentUrlDto> Url(Guid id, CancellationToken ct) => svc.CreateUrlAsync(id, $"{Request.Scheme}://{Request.Host}/api/v1", ct);

    /// <summary>Streams the photo. Requires a valid signed link or a bearer token with access to the order.</summary>
    [HttpGet("{id:guid}/content"), AllowAnonymous]
    public async Task<IActionResult> Content(Guid id, [FromQuery] long? exp, [FromQuery] string? sig, CancellationToken ct)
    {
        var (stream, type) = await svc.OpenAsync(id, exp, sig, ct);
        Response.Headers.CacheControl = "private, max-age=300";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(stream, type);
    }

    [HttpDelete("{id:guid}"), Authorize]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await svc.DeleteAsync(id, ct); return NoContent(); }
}
