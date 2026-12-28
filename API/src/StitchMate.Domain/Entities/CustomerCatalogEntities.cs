using StitchMate.Domain.Common;

namespace StitchMate.Domain.Entities;

public class CustomerProfile : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public Gender? Gender { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public bool MeasurementConsentGiven { get; set; }
    public DateTime? ConsentAtUtc { get; set; }
    public List<CustomerAddress> Addresses { get; set; } = new();
    public List<MeasurementProfile> MeasurementProfiles { get; set; } = new();
}

public class CustomerAddress : BaseEntity
{
    public Guid CustomerProfileId { get; set; }
    public string Label { get; set; } = "Home";
    public string Line1 { get; set; } = "";
    public string? Line2 { get; set; }
    public string City { get; set; } = "";
    public string State { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public Guid? ServiceAreaId { get; set; }
    public bool IsDefault { get; set; }
}

/// <summary>Location masters: Country > State > District > City. Service areas point at one of each.</summary>
public class GeoCountry : BaseEntity { public string Name { get; set; } = ""; public string? Code { get; set; } public int SortOrder { get; set; } public bool IsActive { get; set; } = true; }
public class GeoState : BaseEntity { public Guid CountryId { get; set; } public string Name { get; set; } = ""; public string? Code { get; set; } public int SortOrder { get; set; } public bool IsActive { get; set; } = true; }
public class GeoDistrict : BaseEntity { public Guid StateId { get; set; } public string Name { get; set; } = ""; public int SortOrder { get; set; } public bool IsActive { get; set; } = true; }
public class GeoCity : BaseEntity { public Guid DistrictId { get; set; } public string Name { get; set; } = ""; public int SortOrder { get; set; } public bool IsActive { get; set; } = true; }

public class ServiceArea : BaseEntity
{
    public string Name { get; set; } = "";
    public Guid? CountryId { get; set; }
    public Guid? StateId { get; set; }
    public Guid? DistrictId { get; set; }
    public Guid? CityId { get; set; }
    public string? PostalCodes { get; set; }
    public decimal VisitFee { get; set; }
    public decimal DeliveryFee { get; set; }
    /// <summary>Minimum deposit (% of the order total) for orders in this area; null uses the shop-wide setting.</summary>
    public decimal? MinDepositPercent { get; set; }
    /// <summary>Discount (% of the items subtotal) given to orders in this area.</summary>
    public decimal DiscountPercent { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A message the admin puts in front of app users for a set time: an offer, a festival greeting, a notice.</summary>
public class Banner : BaseEntity
{
    public string Title { get; set; } = "";
    public string? Message { get; set; }
    /// <summary>A catalogue-kind photo (see Attachments), optional.</summary>
    public Guid? ImageId { get; set; }
    /// <summary>offer | festival | info | warning: decides the colour.</summary>
    public string Tone { get; set; } = "offer";
    /// <summary>Who sees it: 1 customers, 2 assistant tailors, 4 delivery staff, 8 admin-panel staff. Add the numbers for several.</summary>
    public int Audience { get; set; } = 1;
    public DateTime StartsAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime EndsAtUtc { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class MeasurementProfile : BaseEntity
{
    public Guid CustomerProfileId { get; set; }
    public string Name { get; set; } = "Self";
    public Gender Gender { get; set; }
    public string? Relationship { get; set; }
}

public class GarmentCategory : BaseEntity
{
    public string Name { get; set; } = "";
    public Gender Gender { get; set; }
    public string? ImageUrl { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A group inside a category, e.g. category "Men's Wear" with sub-categories "Full Shirt" and "Half Shirt".</summary>
public class GarmentSubCategory : BaseEntity
{
    public Guid CategoryId { get; set; }
    public GarmentCategory? Category { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Garment : BaseEntity
{
    public Guid CategoryId { get; set; }
    public GarmentCategory? Category { get; set; }
    public Guid? SubCategoryId { get; set; }
    public GarmentSubCategory? SubCategory { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public Guid? ImageId { get; set; }
    public decimal BaseStitchingPrice { get; set; }
    public int EstimatedDays { get; set; } = 7;
    public bool IsActive { get; set; } = true;
    /// <summary>The fabric category this garment is cut from; the customer app shows those fabrics first.</summary>
    public Guid? FabricCategoryId { get; set; }
    public List<GarmentMeasurementMapping> Measurements { get; set; } = new();
    public List<DesignOption> DesignOptions { get; set; } = new();
}

public class MeasurementMaster : BaseEntity
{
    public string Code { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Description { get; set; }
    public string DefaultUnit { get; set; } = "in";
    public int Precision { get; set; } = 1;
    public decimal MinValue { get; set; }
    public decimal MaxValue { get; set; }
    public string? HelpText { get; set; }
    public Guid? GuideImageId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class GarmentMeasurementMapping : BaseEntity
{
    public Guid GarmentId { get; set; }
    public Garment? Garment { get; set; }
    public Guid MeasurementMasterId { get; set; }
    public MeasurementMaster? MeasurementMaster { get; set; }
    public bool IsRequired { get; set; } = true;
    public int SortOrder { get; set; }
}

public class DesignOption : BaseEntity
{
    public Guid GarmentId { get; set; }
    public string Group { get; set; } = "Style";
    public string Name { get; set; } = "";
    public Guid? ImageId { get; set; }
    public decimal PriceSurcharge { get; set; }
    public decimal FabricAdjustment { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A private note staff leave on a customer (preferences, promises made, history). Never shown to the customer.</summary>
public class CustomerNote : BaseEntity
{
    public Guid CustomerProfileId { get; set; }
    public string Text { get; set; } = "";
    public Guid AuthorUserId { get; set; }
}
