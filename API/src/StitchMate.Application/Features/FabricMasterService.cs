using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record FabricBrandDto(Guid Id, string Name, string? Description, Guid? LogoImageId, bool IsActive, int SortOrder, int Fabrics);
public record UpsertFabricBrandRequest(string Name, string? Description, Guid? LogoImageId, bool IsActive = true, int SortOrder = 0);
public record FabricCategoryDto(Guid Id, string Name, string? Description, bool IsActive, int SortOrder, int Fabrics, List<Guid> GarmentIds);
/// <param name="GarmentIds">Garments cut from this category: the customer app shows these fabrics first for them. Null leaves the mapping unchanged.</param>
public record UpsertFabricCategoryRequest(string Name, string? Description, bool IsActive = true, int SortOrder = 0, List<Guid>? GarmentIds = null);
public record GarmentLite(Guid Id, string Name, Guid? FabricCategoryId);
public record FilterOption(Guid Id, string Name, int Count);
public record FabricFilters(List<FilterOption> Categories, List<FilterOption> Brands, Guid? DefaultCategoryId);

/// <summary>Fabric master data (brands and wear categories) for staff, and the filter choices the customer app offers.</summary>
public class FabricMasterService(IAppDbContext db, AttachmentService attachments)
{
    private static string Name(string? v)
    {
        var s = (v ?? "").Trim();
        return s.Length is < 2 or > 60 ? throw new AppException("Enter a name of 2–60 characters.") : s;
    }
    private static string? Note(string? v)
    {
        var s = v?.Trim();
        if (s is { Length: > 300 }) throw new AppException("Keep the description under 300 characters.");
        return string.IsNullOrEmpty(s) ? null : s;
    }

    // ---------- brands ----------
    public async Task<List<FabricBrandDto>> BrandsAsync(CancellationToken ct) =>
        await db.FabricBrands.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name)
            .Select(b => new FabricBrandDto(b.Id, b.Name, b.Description, b.LogoImageId, b.IsActive, b.SortOrder, db.FabricVariants.Count(f => f.BrandId == b.Id))).ToListAsync(ct);

    public async Task<Guid> SaveBrandAsync(Guid? id, UpsertFabricBrandRequest r, CancellationToken ct)
    {
        var name = Name(r.Name);
        if (await db.FabricBrands.AnyAsync(b => b.Name == name && b.Id != id, ct)) throw AppException.Conflict("A brand with this name already exists.");
        var e = id == null ? db.FabricBrands.Add(new FabricBrand()).Entity : await db.FabricBrands.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw AppException.NotFound("Brand");
        e.Name = name; e.Description = Note(r.Description); e.IsActive = r.IsActive; e.SortOrder = r.SortOrder;
        if (e.LogoImageId != r.LogoImageId)
        {
            if (r.LogoImageId != null) await attachments.LinkCatalogAsync(r.LogoImageId.Value, ct);
            if (e.LogoImageId != null) await attachments.ReleaseCatalogAsync(e.LogoImageId.Value, ct);
            e.LogoImageId = r.LogoImageId;
        }
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    // ---------- categories ----------
    public async Task<List<FabricCategoryDto>> CategoriesAsync(CancellationToken ct)
    {
        var cats = await db.FabricCategories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);
        var counts = await db.FabricCategoryLinks.AsNoTracking().Where(l => db.FabricVariants.Any(f => f.Id == l.FabricVariantId))
            .GroupBy(l => l.FabricCategoryId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var garments = await db.Garments.AsNoTracking().Where(g => g.FabricCategoryId != null).Select(g => new { g.Id, g.FabricCategoryId }).ToListAsync(ct);
        return cats.Select(c => new FabricCategoryDto(c.Id, c.Name, c.Description, c.IsActive, c.SortOrder, counts.GetValueOrDefault(c.Id), garments.Where(g => g.FabricCategoryId == c.Id).Select(g => g.Id).ToList())).ToList();
    }

    public async Task<List<GarmentLite>> GarmentsAsync(CancellationToken ct) =>
        await db.Garments.AsNoTracking().Where(g => g.IsActive).OrderBy(g => g.Name).Select(g => new GarmentLite(g.Id, g.Name, g.FabricCategoryId)).ToListAsync(ct);

    public async Task<Guid> SaveCategoryAsync(Guid? id, UpsertFabricCategoryRequest r, CancellationToken ct)
    {
        var name = Name(r.Name);
        if (await db.FabricCategories.AnyAsync(c => c.Name == name && c.Id != id, ct)) throw AppException.Conflict("A category with this name already exists.");
        var e = id == null ? db.FabricCategories.Add(new FabricCategory()).Entity : await db.FabricCategories.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw AppException.NotFound("Fabric category");
        e.Name = name; e.Description = Note(r.Description); e.IsActive = r.IsActive; e.SortOrder = r.SortOrder;
        if (r.GarmentIds != null)
        {
            var wanted = r.GarmentIds.ToHashSet();
            var affected = await db.Garments.Where(g => wanted.Contains(g.Id) || g.FabricCategoryId == e.Id).ToListAsync(ct);
            if (wanted.Except(affected.Select(g => g.Id)).Any()) throw new AppException("One of the selected garments no longer exists.");
            foreach (var g in affected) g.FabricCategoryId = wanted.Contains(g.Id) ? e.Id : null;
        }
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    // ---------- customer ----------
    /// <summary>Only choices that would return something: active categories and brands with at least one active fabric.</summary>
    public async Task<FabricFilters> FiltersAsync(Guid? garmentId, CancellationToken ct)
    {
        var fabrics = await db.FabricVariants.AsNoTracking().Where(f => f.IsActive && (f.BrandId == null || f.Brand!.IsActive))
            .Select(f => new { f.Id, f.BrandId, Cats = f.Categories.Select(c => c.FabricCategoryId).ToList() }).ToListAsync(ct);
        var cats = await db.FabricCategories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);
        var brands = await db.FabricBrands.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.SortOrder).ThenBy(b => b.Name).ToListAsync(ct);
        var categoryOptions = cats.Select(c => new FilterOption(c.Id, c.Name, fabrics.Count(f => f.Cats.Contains(c.Id)))).Where(o => o.Count > 0).ToList();
        var brandOptions = brands.Select(b => new FilterOption(b.Id, b.Name, fabrics.Count(f => f.BrandId == b.Id))).Where(o => o.Count > 0).ToList();
        Guid? def = null;
        if (garmentId != null)
        {
            var mine = await db.Garments.AsNoTracking().Where(g => g.Id == garmentId).Select(g => g.FabricCategoryId).FirstOrDefaultAsync(ct);
            if (mine != null && categoryOptions.Any(o => o.Id == mine)) def = mine;
        }
        return new FabricFilters(categoryOptions, brandOptions, def);
    }
}
