using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record CategoryDto(Guid Id, string Name, Gender Gender, string? ImageUrl, int SortOrder = 0, bool IsActive = true);
public record SubCategoryDto(Guid Id, Guid CategoryId, string CategoryName, Gender Gender, string Name, int SortOrder, bool IsActive, int GarmentCount = 0);
public record UpsertSubCategoryRequest(Guid CategoryId, string Name, int SortOrder, bool IsActive);
public record GarmentDto(Guid Id, Guid CategoryId, string CategoryName, Gender Gender, string Code, string Name, string? Description, Guid? ImageId, decimal BaseStitchingPrice, int EstimatedDays, Guid? SubCategoryId = null, string? SubCategoryName = null);
public record MeasurementFieldDto(Guid MeasurementMasterId, string Code, string Label, string? Description, string Unit, int Precision, decimal Min, decimal Max, string? HelpText, Guid? GuideImageId, bool IsRequired, int SortOrder);
public record DesignOptionDto(Guid Id, string Group, string Name, Guid? ImageId, decimal PriceSurcharge);
public record GarmentDetailDto(GarmentDto Garment, List<MeasurementFieldDto> Measurements, List<DesignOptionDto> DesignOptions);
public record FabricVariantDto(Guid Id, string Sku, string Name, string FabricType, string? Color, string? Pattern, decimal WidthInches, decimal PricePerMeter, decimal AvailableMeters, Guid? ImageId, Guid? BrandId = null, string? Brand = null, List<Guid>? CategoryIds = null);

public record UpsertCategoryRequest(string Name, Gender Gender, string? ImageUrl, int SortOrder, bool IsActive);
public record UpsertGarmentRequest(Guid CategoryId, string Code, string Name, string? Description, Guid? ImageId, decimal BaseStitchingPrice, int EstimatedDays, bool IsActive, Guid? SubCategoryId = null);
public record UpsertMeasurementMasterRequest(string Code, string Label, string? Description, string DefaultUnit, int Precision, decimal MinValue, decimal MaxValue, string? HelpText, Guid? GuideImageId, bool IsActive);
public record MappingItem(Guid MeasurementMasterId, bool IsRequired, int SortOrder);
public record UpsertDesignOptionRequest(string Group, string Name, Guid? ImageId, decimal PriceSurcharge, decimal FabricAdjustment, bool IsActive);
public record UpsertFabricVariantRequest(Guid FabricTypeId, string Sku, string Name, string? Color, string? Pattern, decimal WidthInches, decimal PricePerMeter, decimal ReorderLevel, Guid? ImageId, bool IsActive, Guid? BrandId = null, List<Guid>? CategoryIds = null);

public class CatalogService(IAppDbContext db, AttachmentService attachments)
{
    public async Task<List<CategoryDto>> CategoriesAsync(Gender? gender, CancellationToken ct, bool includeInactive = false) =>
        await db.GarmentCategories.AsNoTracking()
            .Where(c => (includeInactive || c.IsActive) && (gender == null || c.Gender == gender || c.Gender == Gender.Unisex))
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new CategoryDto(c.Id, c.Name, c.Gender, c.ImageUrl, c.SortOrder, c.IsActive)).ToListAsync(ct);

    /// <summary>Sub-categories of a category (or of every category of a gender). Customers see only active ones that have at least one active garment.</summary>
    public async Task<List<SubCategoryDto>> SubCategoriesAsync(Gender? gender, Guid? categoryId, bool includeInactive, CancellationToken ct)
    {
        var q = db.GarmentSubCategories.AsNoTracking().Where(s => includeInactive || (s.IsActive && s.Category!.IsActive));
        if (categoryId != null) q = q.Where(s => s.CategoryId == categoryId);
        if (gender != null) q = q.Where(s => s.Category!.Gender == gender || s.Category.Gender == Gender.Unisex);
        if (!includeInactive) q = q.Where(s => db.Garments.Any(g => g.SubCategoryId == s.Id && g.IsActive));
        return await q.OrderBy(s => s.Category!.SortOrder).ThenBy(s => s.SortOrder).ThenBy(s => s.Name)
            .Select(s => new SubCategoryDto(s.Id, s.CategoryId, s.Category!.Name, s.Category.Gender, s.Name, s.SortOrder, s.IsActive, db.Garments.Count(g => g.SubCategoryId == s.Id))).ToListAsync(ct);
    }

    public async Task<SubCategoryDto> SaveSubCategoryAsync(Guid? id, UpsertSubCategoryRequest r, CancellationToken ct)
    {
        var name = (r.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("A sub-category name is required.");
        var cat = await db.GarmentCategories.FirstOrDefaultAsync(c => c.Id == r.CategoryId, ct) ?? throw AppException.NotFound("Category");
        if (await db.GarmentSubCategories.AnyAsync(s => s.CategoryId == r.CategoryId && s.Name == name && s.Id != id, ct)) throw AppException.Conflict($"'{name}' already exists in {cat.Name}.");
        var e = id == null ? db.GarmentSubCategories.Add(new GarmentSubCategory()).Entity
            : await db.GarmentSubCategories.FindAsync([id], ct) ?? throw AppException.NotFound("Sub-category");
        if (id != null && e.CategoryId != r.CategoryId && await db.Garments.AnyAsync(g => g.SubCategoryId == e.Id, ct))
            throw new AppException("This sub-category has garments. Move them first before changing its category.", 409);
        e.CategoryId = r.CategoryId; e.Name = name; e.SortOrder = r.SortOrder; e.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return new SubCategoryDto(e.Id, e.CategoryId, cat.Name, cat.Gender, e.Name, e.SortOrder, e.IsActive, await db.Garments.CountAsync(g => g.SubCategoryId == e.Id, ct));
    }

    public async Task<List<GarmentDto>> GarmentsAsync(Gender? gender, Guid? categoryId, string? q, bool includeInactive, CancellationToken ct, Guid? subCategoryId = null)
    {
        var query = db.Garments.AsNoTracking().Include(g => g.Category).Include(g => g.SubCategory).AsQueryable();
        if (subCategoryId != null) query = query.Where(g => g.SubCategoryId == subCategoryId);
        if (!includeInactive) query = query.Where(g => g.IsActive);
        if (gender != null) query = query.Where(g => g.Category!.Gender == gender || g.Category.Gender == Gender.Unisex);
        if (categoryId != null) query = query.Where(g => g.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(g => g.Name.Contains(q) || g.Code.Contains(q));
        return (await query.OrderBy(g => g.Name).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<GarmentDetailDto> GarmentDetailAsync(Guid id, CancellationToken ct)
    {
        var g = await db.Garments.AsNoTracking().Include(x => x.Category).Include(x => x.SubCategory).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw AppException.NotFound("Garment");
        var m = await MeasurementFieldsAsync(id, ct);
        var d = await db.DesignOptions.AsNoTracking().Where(x => x.GarmentId == id && x.IsActive)
            .Select(x => new DesignOptionDto(x.Id, x.Group, x.Name, x.ImageId, x.PriceSurcharge)).ToListAsync(ct);
        return new GarmentDetailDto(ToDto(g), m, d);
    }

    public async Task<List<MeasurementFieldDto>> MeasurementFieldsAsync(Guid garmentId, CancellationToken ct) =>
        await db.GarmentMeasurementMappings.AsNoTracking().Where(x => x.GarmentId == garmentId)
            .OrderBy(x => x.SortOrder)
            .Select(x => new MeasurementFieldDto(x.MeasurementMasterId, x.MeasurementMaster!.Code, x.MeasurementMaster.Label,
                x.MeasurementMaster.Description, x.MeasurementMaster.DefaultUnit, x.MeasurementMaster.Precision,
                x.MeasurementMaster.MinValue, x.MeasurementMaster.MaxValue, x.MeasurementMaster.HelpText,
                x.MeasurementMaster.GuideImageId, x.IsRequired, x.SortOrder)).ToListAsync(ct);

    public async Task<List<FabricVariantDto>> FabricsAsync(string? q, CancellationToken ct, Guid? brandId = null, Guid? categoryId = null)
    {
        var query = db.FabricVariants.AsNoTracking().Where(f => f.IsActive && (f.BrandId == null || f.Brand!.IsActive));
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(f => f.Name.Contains(q) || f.Sku.Contains(q) || (f.Brand != null && f.Brand.Name.Contains(q)) || (f.Color != null && f.Color.Contains(q)));
        if (brandId != null) query = query.Where(f => f.BrandId == brandId);
        if (categoryId != null) query = query.Where(f => f.Categories.Any(c => c.FabricCategoryId == categoryId));
        return await query.OrderBy(f => f.Name)
            .Select(f => new FabricVariantDto(f.Id, f.Sku, f.Name, f.FabricType!.Name, f.Color, f.Pattern, f.WidthInches,
                f.PricePerMeter, f.StockMeters - f.ReservedMeters, f.ImageId, f.BrandId, f.Brand != null ? f.Brand.Name : null, f.Categories.Select(c => c.FabricCategoryId).ToList())).ToListAsync(ct);
    }

    // ---------- Admin ----------
    public async Task<CategoryDto> SaveCategoryAsync(Guid? id, UpsertCategoryRequest r, CancellationToken ct)
    {
        var e = id == null ? db.GarmentCategories.Add(new GarmentCategory()).Entity
            : await db.GarmentCategories.FindAsync([id], ct) ?? throw AppException.NotFound("Category");
        e.Name = r.Name; e.Gender = r.Gender; e.ImageUrl = r.ImageUrl; e.SortOrder = r.SortOrder; e.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return new CategoryDto(e.Id, e.Name, e.Gender, e.ImageUrl, e.SortOrder, e.IsActive);
    }

    public async Task<Guid> SaveGarmentAsync(Guid? id, UpsertGarmentRequest r, CancellationToken ct)
    {
        if (await db.Garments.AnyAsync(g => g.Code == r.Code && g.Id != id, ct)) throw AppException.Conflict("Garment code already exists.");
        var e = id == null ? db.Garments.Add(new Garment()).Entity
            : await db.Garments.FindAsync([id], ct) ?? throw AppException.NotFound("Garment");
        if (r.SubCategoryId != null && !await db.GarmentSubCategories.AnyAsync(s => s.Id == r.SubCategoryId && s.CategoryId == r.CategoryId, ct))
            throw new AppException("The sub-category does not belong to the selected category.");
        e.CategoryId = r.CategoryId; e.SubCategoryId = r.SubCategoryId; e.Code = r.Code; e.Name = r.Name; e.Description = r.Description; e.ImageId = await SwapImageAsync(e.ImageId, r.ImageId, ct);
        e.BaseStitchingPrice = r.BaseStitchingPrice; e.EstimatedDays = r.EstimatedDays; e.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    public async Task<List<MeasurementMaster>> MeasurementMastersAsync(CancellationToken ct) =>
        await db.MeasurementMasters.AsNoTracking().OrderBy(m => m.Label).ToListAsync(ct);

    public async Task<Guid> SaveMeasurementMasterAsync(Guid? id, UpsertMeasurementMasterRequest r, CancellationToken ct)
    {
        if (r.MinValue >= r.MaxValue) throw new AppException("Min must be less than max.");
        if (await db.MeasurementMasters.AnyAsync(m => m.Code == r.Code && m.Id != id, ct)) throw AppException.Conflict("Code already exists.");
        var e = id == null ? db.MeasurementMasters.Add(new MeasurementMaster()).Entity
            : await db.MeasurementMasters.FindAsync([id], ct) ?? throw AppException.NotFound("Measurement");
        e.Code = r.Code; e.Label = r.Label; e.Description = r.Description; e.DefaultUnit = r.DefaultUnit; e.Precision = r.Precision;
        e.MinValue = r.MinValue; e.MaxValue = r.MaxValue; e.HelpText = r.HelpText; e.GuideImageId = await SwapImageAsync(e.GuideImageId, r.GuideImageId, ct); e.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    public async Task SetGarmentMappingsAsync(Guid garmentId, List<MappingItem> items, CancellationToken ct)
    {
        var existing = await db.GarmentMeasurementMappings.Where(m => m.GarmentId == garmentId).ToListAsync(ct);
        var codes = await db.MeasurementMasters.AsNoTracking().Where(m => items.Select(i => i.MeasurementMasterId).Contains(m.Id)).Select(m => m.Code).ToListAsync(ct);
        var oldCodes = await db.MeasurementMasters.AsNoTracking().Where(m => existing.Select(x => x.MeasurementMasterId).Contains(m.Id)).Select(m => m.Code).ToListAsync(ct);
        db.AuditLogs.Add(new AuditLog { Action = "GarmentMeasurementsChanged", EntityName = nameof(Garment), EntityId = garmentId.ToString(), OldValues = System.Text.Json.JsonSerializer.Serialize(new { measurements = oldCodes.OrderBy(x => x) }), NewValues = System.Text.Json.JsonSerializer.Serialize(new { measurements = codes.OrderBy(x => x) }) });
        db.GarmentMeasurementMappings.RemoveRange(existing);
        foreach (var i in items)
            db.GarmentMeasurementMappings.Add(new GarmentMeasurementMapping
                { GarmentId = garmentId, MeasurementMasterId = i.MeasurementMasterId, IsRequired = i.IsRequired, SortOrder = i.SortOrder });
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> SaveDesignOptionAsync(Guid garmentId, Guid? id, UpsertDesignOptionRequest r, CancellationToken ct)
    {
        var e = id == null ? db.DesignOptions.Add(new DesignOption { GarmentId = garmentId }).Entity
            : await db.DesignOptions.FindAsync([id], ct) ?? throw AppException.NotFound("Design option");
        e.Group = r.Group; e.Name = r.Name; e.ImageId = await SwapImageAsync(e.ImageId, r.ImageId, ct); e.PriceSurcharge = r.PriceSurcharge;
        e.FabricAdjustment = r.FabricAdjustment; e.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    public async Task<List<FabricType>> FabricTypesAsync(CancellationToken ct) => await db.FabricTypes.AsNoTracking().ToListAsync(ct);

    public async Task<Guid> SaveFabricVariantAsync(Guid? id, UpsertFabricVariantRequest r, Guid userId, CancellationToken ct)
    {
        if (await db.FabricVariants.AnyAsync(f => f.Sku == r.Sku && f.Id != id, ct)) throw AppException.Conflict("SKU already exists.");
        var e = id == null ? db.FabricVariants.Add(new FabricVariant()).Entity
            : await db.FabricVariants.FindAsync([id], ct) ?? throw AppException.NotFound("Fabric");
        e.FabricTypeId = r.FabricTypeId; e.Sku = r.Sku; e.Name = r.Name; e.Color = r.Color; e.Pattern = r.Pattern;
        e.WidthInches = r.WidthInches; e.PricePerMeter = r.PricePerMeter; e.ReorderLevel = r.ReorderLevel;
        e.ImageId = await SwapImageAsync(e.ImageId, r.ImageId, ct); e.IsActive = r.IsActive;
        // null keeps the current brand, an empty id removes it
        if (r.BrandId == Guid.Empty) e.BrandId = null;
        else if (r.BrandId != null)
        {
            if (!await db.FabricBrands.AnyAsync(x => x.Id == r.BrandId, ct)) throw new AppException("That brand no longer exists.");
            e.BrandId = r.BrandId;
        }
        // null keeps the current categories (so a caller that does not know about them cannot wipe them)
        if (r.CategoryIds != null)
        {
            var wanted = r.CategoryIds.Distinct().ToList();
            if (await db.FabricCategories.CountAsync(x => wanted.Contains(x.Id), ct) != wanted.Count) throw new AppException("One of the selected categories no longer exists.");
            var links = await db.FabricCategoryLinks.Where(x => x.FabricVariantId == e.Id).ToListAsync(ct);
            db.FabricCategoryLinks.RemoveRange(links.Where(l => !wanted.Contains(l.FabricCategoryId)));
            foreach (var c in wanted.Where(c => links.All(l => l.FabricCategoryId != c))) db.FabricCategoryLinks.Add(new FabricCategoryLink { FabricVariantId = e.Id, FabricCategoryId = c });
        }
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    public async Task AdjustStockAsync(Guid fabricId, StockTransactionType type, decimal meters, string? note, Guid userId, CancellationToken ct)
    {
        if (meters <= 0) throw new AppException("Quantity must be positive.");
        var f = await db.FabricVariants.FindAsync([fabricId], ct) ?? throw AppException.NotFound("Fabric");
        switch (type)
        {
            case StockTransactionType.Receipt: case StockTransactionType.Return: f.StockMeters += meters; break;
            case StockTransactionType.Issue:
                if (f.StockMeters < meters) throw new AppException("Insufficient stock.");
                f.StockMeters -= meters; break;
            case StockTransactionType.Adjustment: f.StockMeters = meters; break;
            default: throw new AppException("Unsupported stock transaction type.");
        }
        db.StockTransactions.Add(new StockTransaction { FabricVariantId = fabricId, Type = type, QuantityMeters = meters, PerformedByUserId = userId, Note = note });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Links a newly chosen catalogue image and releases the one it replaces (blob + row).</summary>
    private async Task<Guid?> SwapImageAsync(Guid? current, Guid? next, CancellationToken ct)
    {
        if (current == next) return current;
        if (next != null) await attachments.LinkCatalogAsync(next.Value, ct);
        if (current != null) await attachments.ReleaseCatalogAsync(current.Value, ct);
        return next;
    }

    private static GarmentDto ToDto(Garment g) => new(g.Id, g.CategoryId, g.Category!.Name, g.Category.Gender, g.Code, g.Name,
        g.Description, g.ImageId, g.BaseStitchingPrice, g.EstimatedDays, g.SubCategoryId, g.SubCategory?.Name);
}
