using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record BannerDto(Guid Id, string Title, string? Message, Guid? ImageId, string Tone, int Audience, DateTime StartsAtUtc, DateTime EndsAtUtc, int SortOrder, bool IsActive, string Status);
public record UpsertBannerRequest(string Title, string? Message, Guid? ImageId, string Tone, int Audience, DateTime StartsAtUtc, DateTime EndsAtUtc, int SortOrder, bool IsActive);
/// <summary>What the apps show: no audience or status, just the content and when it ends.</summary>
public record ActiveBannerDto(Guid Id, string Title, string? Message, Guid? ImageId, string Tone, DateTime EndsAtUtc);

public class BannerService(IAppDbContext db, ICurrentUser user, AttachmentService attachments)
{
    public const int Customers = 1, AssistantTailors = 2, DeliveryStaff = 4, AdminStaff = 8;
    private static readonly string[] Tones = ["offer", "festival", "info", "warning"];

    private static int AudienceOf(UserRole? role) => role switch { UserRole.Customer => Customers, UserRole.AssistantTailor => AssistantTailors, UserRole.DeliveryAgent => DeliveryStaff, _ => AdminStaff };
    private static string StatusOf(Banner b, DateTime now) => !b.IsActive ? "Off" : now < b.StartsAtUtc ? "Scheduled" : now > b.EndsAtUtc ? "Expired" : "Live";
    private static BannerDto ToDto(Banner b, DateTime now) => new(b.Id, b.Title, b.Message, b.ImageId, b.Tone, b.Audience, b.StartsAtUtc, b.EndsAtUtc, b.SortOrder, b.IsActive, StatusOf(b, now));

    public async Task<List<BannerDto>> ListAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var all = await db.Banners.AsNoTracking().OrderByDescending(b => b.EndsAtUtc).ToListAsync(ct);
        return all.Select(b => ToDto(b, now)).OrderBy(b => b.Status == "Live" ? 0 : b.Status == "Scheduled" ? 1 : b.Status == "Off" ? 2 : 3).ThenBy(b => b.SortOrder).ThenByDescending(b => b.EndsAtUtc).ToList();
    }

    /// <summary>The banners the signed-in user should see right now: switched on, inside their dates, meant for their kind of user.</summary>
    public async Task<List<ActiveBannerDto>> ActiveAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow; var mine = AudienceOf(user.Role);
        var rows = await db.Banners.AsNoTracking().Where(b => b.IsActive && b.StartsAtUtc <= now && b.EndsAtUtc >= now).OrderBy(b => b.SortOrder).ThenByDescending(b => b.StartsAtUtc).ToListAsync(ct);
        return rows.Where(b => (b.Audience & mine) != 0).Select(b => new ActiveBannerDto(b.Id, b.Title, b.Message, b.ImageId, b.Tone, b.EndsAtUtc)).ToList();
    }

    public async Task<BannerDto> SaveAsync(Guid? id, UpsertBannerRequest r, CancellationToken ct)
    {
        var title = (r.Title ?? "").Trim(); // optional: a banner may be only a picture or only a message
        if (title.Length > 80) throw new AppException("The title can have at most 80 characters.");
        var message = string.IsNullOrWhiteSpace(r.Message) ? null : r.Message.Trim();
        if (message?.Length > 500) throw new AppException("The message can have at most 500 characters.");
        if (title.Length == 0 && message == null && r.ImageId == null) throw new AppException("Add a title, a message or a picture: a banner needs something to show.");
        if (!Tones.Contains(r.Tone)) throw new AppException("Choose a colour: offer, festival, info or warning.");
        if (r.Audience <= 0 || r.Audience > 15) throw new AppException("Choose who should see the banner.");
        var start = DateTime.SpecifyKind(r.StartsAtUtc, DateTimeKind.Utc); var end = DateTime.SpecifyKind(r.EndsAtUtc, DateTimeKind.Utc);
        if (end <= start) throw new AppException("The expiry must be after the start.");
        if (id == null && end <= DateTime.UtcNow) throw new AppException("The expiry is already in the past.");
        var b = id == null ? db.Banners.Add(new Banner()).Entity : await db.Banners.FindAsync([id], ct) ?? throw AppException.NotFound("Banner");
        if (r.ImageId != b.ImageId)
        {
            if (r.ImageId != null) await attachments.LinkCatalogAsync(r.ImageId.Value, ct);
            if (b.ImageId != null) await attachments.ReleaseCatalogAsync(b.ImageId.Value, ct);
        }
        b.Title = title; b.Message = message; b.ImageId = r.ImageId; b.Tone = r.Tone; b.Audience = r.Audience;
        b.StartsAtUtc = start; b.EndsAtUtc = end; b.SortOrder = r.SortOrder; b.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return ToDto(b, DateTime.UtcNow);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var b = await db.Banners.FindAsync([id], ct) ?? throw AppException.NotFound("Banner");
        if (b.ImageId != null) await attachments.ReleaseCatalogAsync(b.ImageId.Value, ct);
        b.IsDeleted = true;
        await db.SaveChangesAsync(ct);
    }
}
