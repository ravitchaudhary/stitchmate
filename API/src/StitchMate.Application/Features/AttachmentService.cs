using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record AttachmentDto(Guid Id, AttachmentKind Kind, Guid? OrderId, string ContentType, long SizeBytes, DateTime CreatedAtUtc);
public record AttachmentUrlDto(string Url, DateTime ExpiresAtUtc);

public class AttachmentService(IAppDbContext db, ICurrentUser user, IBlobStorage storage, IUrlSigner signer, IPermissionService perms)
{
    private const int MaxPerOrder = 80;
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);

    public async Task<AttachmentDto> UploadAsync(Stream file, AttachmentKind kind, Guid? orderId, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        await EnsureCanUploadAsync(kind, orderId, uid, ct);
        if (orderId != null && await db.Attachments.CountAsync(a => a.OrderId == orderId, ct) >= MaxPerOrder) throw new AppException("This order has reached its photo limit.", 409);

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var img = ImageSanitizer.Sanitize(ms.ToArray());

        var key = $"{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}.{img.Extension}"; // server-generated: no user input in storage paths
        using (var content = new MemoryStream(img.Bytes)) await storage.PutAsync(key, content, img.ContentType, ct);

        var a = new Attachment { Kind = kind, OrderId = orderId, UploadedByUserId = uid, ContentType = img.ContentType, SizeBytes = img.Bytes.Length, StorageKey = key, Sha256 = Convert.ToHexString(SHA256.HashData(img.Bytes)).ToLowerInvariant() };
        db.Attachments.Add(a);
        db.AuditLogs.Add(new AuditLog { UserId = uid, UserRole = user.Role?.ToString(), Action = "PhotoUploaded", EntityName = nameof(Attachment), EntityId = a.Id.ToString(), NewValues = $"{kind}, {a.SizeBytes} bytes", CorrelationId = user.CorrelationId });
        try { await db.SaveChangesAsync(ct); }
        catch { await storage.DeleteAsync(key, ct); throw; } // don't leave an orphan blob if the row failed
        return ToDto(a);
    }

    /// <summary>Authorizes the caller, then returns a short-lived signed link for rendering the photo.</summary>
    public async Task<AttachmentUrlDto> CreateUrlAsync(Guid id, string baseUrl, CancellationToken ct)
    {
        var a = await GetAsync(id, ct);
        await EnsureCanViewAsync(a, ct);
        var exp = DateTimeOffset.UtcNow.Add(LinkLifetime).ToUnixTimeSeconds();
        return new AttachmentUrlDto($"{baseUrl}/attachments/{id}/content?exp={exp}&sig={signer.Sign(id, exp)}", DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime);
    }

    /// <summary>Opens the bytes. Access is granted by a valid signed link OR by an authenticated caller with rights to the order.</summary>
    public async Task<(Stream Content, string ContentType)> OpenAsync(Guid id, long? exp, string? sig, CancellationToken ct)
    {
        var a = await GetAsync(id, ct);
        var signed = exp != null && sig != null && exp > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && signer.Verify(id, exp.Value, sig);
        if (!signed)
        {
            if (user.UserId == null) throw new AppException("Unauthenticated.", 401);
            await EnsureCanViewAsync(a, ct);
        }
        var s = await storage.OpenReadAsync(a.StorageKey, ct) ?? throw AppException.NotFound("Photo");
        return (s, a.ContentType);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var a = await GetAsync(id, ct);
        var admin = user.Role is UserRole.Admin;
        if (!admin && (a.UploadedByUserId != uid || a.IsLinked)) throw AppException.Forbidden("Only unattached photos you uploaded can be removed.");
        await storage.DeleteAsync(a.StorageKey, ct);
        a.IsDeleted = true;
        db.AuditLogs.Add(new AuditLog { UserId = uid, UserRole = user.Role?.ToString(), Action = "PhotoDeleted", EntityName = nameof(Attachment), EntityId = id.ToString(), CorrelationId = user.CorrelationId });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Validates references made by a handover item / correction / quality check and marks them as linked.</summary>
    public async Task LinkAsync(IEnumerable<Guid> ids, AttachmentKind kind, Guid orderId, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return;
        var found = await db.Attachments.Where(a => list.Contains(a.Id)).ToListAsync(ct);
        if (found.Count != list.Count || found.Any(a => a.Kind != kind || a.OrderId != orderId || a.UploadedByUserId != uid))
            throw new AppException("One or more photos are invalid for this record.");
        foreach (var a in found) a.IsLinked = true;
    }

    /// <summary>Marks an uploaded catalogue image as in use by a garment / fabric / design option / measurement guide.</summary>
    public async Task LinkCatalogAsync(Guid id, CancellationToken ct)
    {
        var a = await db.Attachments.FirstOrDefaultAsync(x => x.Id == id && x.Kind == AttachmentKind.CatalogImage, ct) ?? throw new AppException("Invalid image.");
        a.IsLinked = true;
    }

    /// <summary>Removes a catalogue image that was replaced or cleared.</summary>
    public async Task ReleaseCatalogAsync(Guid id, CancellationToken ct)
    {
        var a = await db.Attachments.FirstOrDefaultAsync(x => x.Id == id && x.Kind == AttachmentKind.CatalogImage, ct);
        if (a is null) return;
        await storage.DeleteAsync(a.StorageKey, ct);
        a.IsDeleted = true;
    }

    private async Task<Attachment> GetAsync(Guid id, CancellationToken ct) =>
        await db.Attachments.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw AppException.NotFound("Photo");

    private async Task EnsureCanUploadAsync(AttachmentKind kind, Guid? orderId, Guid uid, CancellationToken ct)
    {
        if (kind == AttachmentKind.CatalogImage)
        {
            if (user.Role is not { } cr || !(await perms.ForRoleAsync(cr, ct)).Overlaps(["catalog.manage", "banners.manage"])) throw AppException.Forbidden("You do not have permission to upload catalogue images.");
            return;
        }
        if (orderId == null) throw new AppException("An order is required for this photo type.");
        if (!await db.Orders.AnyAsync(o => o.Id == orderId, ct)) throw AppException.NotFound("Order");
        switch (kind)
        {
            case AttachmentKind.HandoverItem or AttachmentKind.MeasurementEvidence:
                if (user.Role != UserRole.AssistantTailor) throw AppException.Forbidden();
                var active = await db.VisitTasks.AnyAsync(v => v.OrderId == orderId && v.AssistantTailorId == uid && (v.Status == VisitStatus.Arrived || v.Status == VisitStatus.InProgress), ct);
                if (!active) throw AppException.Forbidden("You can add photos only during your active visit for this order.");
                break;
            case AttachmentKind.DeliveryProof:
                if (user.Role != UserRole.DeliveryAgent || !await db.DeliveryTasks.AnyAsync(t => t.OrderId == orderId && t.AgentId == uid && t.Status == DeliveryStatus.OutForDelivery, ct))
                    throw AppException.Forbidden("You can add photos only while delivering this order.");
                break;
            case AttachmentKind.QualityDefect:
                if (user.Role is not (UserRole.QualityChecker or UserRole.Supervisor or UserRole.Admin)) throw AppException.Forbidden();
                break;
            default: throw new AppException("Unknown photo type.");
        }
    }

    private async Task EnsureCanViewAsync(Attachment a, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        if (a.Kind == AttachmentKind.CatalogImage) return; // catalogue imagery is visible to every signed-in user
        switch (user.Role)
        {
            case UserRole.Admin or UserRole.OrderManager or UserRole.Supervisor or UserRole.InventoryStaff or UserRole.QualityChecker: return;
            case UserRole.Customer:
                if (await db.Orders.AnyAsync(o => o.Id == a.OrderId && o.Customer!.UserId == uid, ct)) return; break;
            case UserRole.AssistantTailor:
                if (await db.VisitTasks.AnyAsync(v => v.OrderId == a.OrderId && v.AssistantTailorId == uid, ct)) return; break;
            case UserRole.DeliveryAgent:
                if (a.Kind == AttachmentKind.DeliveryProof && a.UploadedByUserId == uid) return; break;
            case UserRole.ProductionTailor:
                if (await db.ProductionTasks.AnyAsync(t => t.OrderItem!.OrderId == a.OrderId && t.ProductionTailorId == uid, ct)) return; break;
        }
        throw AppException.Forbidden();
    }

    private static AttachmentDto ToDto(Attachment a) => new(a.Id, a.Kind, a.OrderId, a.ContentType, a.SizeBytes, a.CreatedAtUtc);
}
