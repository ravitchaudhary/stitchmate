using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Infrastructure.Persistence;

public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider sp, bool demoData)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var hasher = sp.GetRequiredService<IPasswordHasher>();
        var log = sp.GetRequiredService<ILogger<AppDbContext>>();
        await db.Database.MigrateAsync();
        if (await db.Users.AnyAsync()) { await EnsureFabricMastersAsync(db); await EnsureLocationsAsync(db); await MoveUnpaidOrdersToPaymentAsync(sp, db, log); return; }
        if (!demoData) { log.LogWarning("The database has no users and demo seeding (Seed:Enabled) is off, so nothing was created."); return; }
        log.LogInformation("Seeding StitchMate demo data…");

        AppUser Staff(string name, string email, string pw, UserRole role, string code, string? area = null)
        {
            var u = new AppUser { FullName = name, Email = email, Phone = "+91 90000" + Random.Shared.Next(10000, 99999), PasswordHash = hasher.Hash(pw), Role = role, EmailVerified = true };
            u.StaffProfile = new StaffProfile { EmployeeCode = code, ServiceArea = area };
            return u;
        }
        var users = new[]
        {
            Staff("Aarav Admin", "admin@stitchmate.com", "Admin@123", UserRole.Admin, "ADM001"),
            Staff("Meera Manager", "manager@stitchmate.com", "Manager@123", UserRole.OrderManager, "MGR001"),
            Staff("Sunil Supervisor", "supervisor@stitchmate.com", "Super@123", UserRole.Supervisor, "SUP001"),
            Staff("Ravi Assistant", "tailor@stitchmate.com", "Tailor@123", UserRole.AssistantTailor, "AT001", "Central"),
            Staff("Priya Assistant", "tailor2@stitchmate.com", "Tailor@123", UserRole.AssistantTailor, "AT002", "North"),
            Staff("Imran Cutter", "production@stitchmate.com", "Prod@123", UserRole.ProductionTailor, "PT001"),
            Staff("Kavita Quality", "quality@stitchmate.com", "Quality@123", UserRole.QualityChecker, "QC001"),
            Staff("Ishaan Inventory", "inventory@stitchmate.com", "Stock@123", UserRole.InventoryStaff, "INV001"),
        };
        db.Users.AddRange(users);
        var cust = new AppUser { FullName = "Demo Customer", Email = "customer@stitchmate.com", Phone = "+91 9876543210", PasswordHash = hasher.Hash("Customer@123"), Role = UserRole.Customer, EmailVerified = true };
        cust.CustomerProfile = new CustomerProfile { Gender = Gender.Male, MeasurementConsentGiven = true, ConsentAtUtc = DateTime.UtcNow };
        cust.CustomerProfile.MeasurementProfiles.Add(new MeasurementProfile { Name = "Self", Gender = Gender.Male });
        db.Users.Add(cust);

        var area = new ServiceArea { Name = "City Centre", PostalCodes = "110001,110002,110003", VisitFee = 100, DeliveryFee = 80 };
        db.ServiceAreas.Add(area);
        cust.CustomerProfile.Addresses.Add(new CustomerAddress { Label = "Home", Line1 = "12 MG Road", City = "New Delhi", State = "Delhi", PostalCode = "110001", IsDefault = true, ServiceAreaId = area.Id });
        db.SystemSettings.Add(new SystemSetting { Key = "TaxPercent", Value = "5" });

        // Measurement master (inches)
        MeasurementMaster M(string code, string label, string help, decimal min, decimal max) =>
            new() { Code = code, Label = label, HelpText = help, DefaultUnit = "in", Precision = 1, MinValue = min, MaxValue = max, Description = help };
        var ms = new Dictionary<string, MeasurementMaster>
        {
            ["chest"] = M("chest", "Chest", "Around the fullest part of the chest, tape under the arms.", 26, 62),
            ["bust"] = M("bust", "Bust", "Around the fullest part of the bust.", 26, 62),
            ["waist"] = M("waist", "Waist", "Around the natural waistline, above the navel.", 22, 60),
            ["hip"] = M("hip", "Hip", "Around the fullest part of the hips.", 28, 64),
            ["shoulder"] = M("shoulder", "Shoulder", "Seam to seam across the back.", 11, 24),
            ["neck"] = M("neck", "Neck", "Around the base of the neck.", 11, 24),
            ["sleeve_length"] = M("sleeve_length", "Sleeve length", "Shoulder point to wrist, arm slightly bent.", 14, 36),
            ["armhole"] = M("armhole", "Armhole", "Around the arm at the underarm.", 12, 28),
            ["inseam"] = M("inseam", "Inseam", "Crotch to ankle along the inside leg.", 20, 40),
            ["thigh"] = M("thigh", "Thigh", "Around the fullest part of the thigh.", 16, 38),
            ["garment_length"] = M("garment_length", "Garment length", "Shoulder to desired hem.", 18, 60),
        };
        db.MeasurementMasters.AddRange(ms.Values);

        var male = new GarmentCategory { Name = "Men's Wear", Gender = Gender.Male, SortOrder = 1 };
        var female = new GarmentCategory { Name = "Women's Wear", Gender = Gender.Female, SortOrder = 2 };
        db.GarmentCategories.AddRange(male, female);

        Garment G(GarmentCategory c, string code, string name, string desc, decimal price, int days, string[] req)
        {
            var g = new Garment { CategoryId = c.Id, Category = c, Code = code, Name = name, Description = desc, BaseStitchingPrice = price, EstimatedDays = days };
            for (var i = 0; i < req.Length; i++) g.Measurements.Add(new GarmentMeasurementMapping { MeasurementMasterId = ms[req[i]].Id, SortOrder = i + 1 });
            return g;
        }
        var shirt = G(male, "M-SHIRT", "Formal Shirt", "Tailored full-sleeve shirt", 850, 6, ["chest", "waist", "shoulder", "neck", "sleeve_length", "garment_length"]);
        var trouser = G(male, "M-TROUSER", "Trousers", "Classic fit trousers", 950, 7, ["waist", "hip", "thigh", "inseam", "garment_length"]);
        var suit = G(male, "M-BLAZER", "Blazer", "Two-button blazer", 4200, 14, ["chest", "waist", "shoulder", "sleeve_length", "armhole", "garment_length"]);
        var kurta = G(male, "M-KURTA", "Kurta", "Straight kurta", 1100, 7, ["chest", "waist", "shoulder", "sleeve_length", "garment_length"]);
        var blouse = G(female, "F-BLOUSE", "Blouse", "Custom blouse", 900, 7, ["bust", "waist", "shoulder", "sleeve_length", "armhole", "garment_length"]);
        var kameez = G(female, "F-SUIT", "Salwar Kameez", "Three-piece suit stitching", 1800, 10, ["bust", "waist", "hip", "shoulder", "sleeve_length", "garment_length", "inseam"]);
        var dress = G(female, "F-DRESS", "Dress", "A-line dress", 2200, 10, ["bust", "waist", "hip", "shoulder", "garment_length"]);
        var garments = new[] { shirt, trouser, suit, kurta, blouse, kameez, dress };
        db.Garments.AddRange(garments);

        db.DesignOptions.AddRange(
            new DesignOption { GarmentId = shirt.Id, Group = "Collar", Name = "Spread collar", PriceSurcharge = 0 },
            new DesignOption { GarmentId = shirt.Id, Group = "Collar", Name = "Mandarin collar", PriceSurcharge = 50, FabricAdjustment = -0.05m },
            new DesignOption { GarmentId = shirt.Id, Group = "Cuff", Name = "French cuff", PriceSurcharge = 120, FabricAdjustment = 0.05m },
            new DesignOption { GarmentId = trouser.Id, Group = "Pleats", Name = "Double pleat", PriceSurcharge = 100, FabricAdjustment = 0.1m },
            new DesignOption { GarmentId = suit.Id, Group = "Lining", Name = "Full lining", PriceSurcharge = 800 },
            new DesignOption { GarmentId = blouse.Id, Group = "Back", Name = "Deep back", PriceSurcharge = 150 },
            new DesignOption { GarmentId = kurta.Id, Group = "Neck", Name = "Band collar", PriceSurcharge = 60 });

        var cotton = new FabricType { Name = "Cotton", ShrinkagePercent = 3 };
        var wool = new FabricType { Name = "Wool Blend", ShrinkagePercent = 1 };
        var silk = new FabricType { Name = "Silk", ShrinkagePercent = 2 };
        db.FabricTypes.AddRange(cotton, wool, silk);
        db.FabricVariants.AddRange(
            new FabricVariant { FabricTypeId = cotton.Id, Sku = "COT-WHT-44", Name = "Premium Cotton – White", Color = "White", WidthInches = 44, PricePerMeter = 420, StockMeters = 180, ReorderLevel = 30 },
            new FabricVariant { FabricTypeId = cotton.Id, Sku = "COT-BLU-58", Name = "Egyptian Cotton – Sky Blue", Color = "Sky Blue", WidthInches = 58, PricePerMeter = 640, StockMeters = 90, ReorderLevel = 25 },
            new FabricVariant { FabricTypeId = wool.Id, Sku = "WOL-NVY-58", Name = "Wool Blend – Navy", Color = "Navy", WidthInches = 58, PricePerMeter = 1450, StockMeters = 60, ReorderLevel = 20 },
            new FabricVariant { FabricTypeId = silk.Id, Sku = "SLK-RED-44", Name = "Dupion Silk – Crimson", Color = "Crimson", WidthInches = 44, PricePerMeter = 980, StockMeters = 14, ReorderLevel = 15 });

        ConsumptionRule R(Garment g, string name, decimal baseM, decimal? width = null, string? band = null, decimal? bmin = null, decimal? bmax = null, decimal badj = 0, int prio = 100, decimal allow = 0.1m) =>
            new() { Name = name, GarmentId = g.Id, BaseMeters = baseM, FabricWidthInches = width, BandMeasurementCode = band, BandMin = bmin, BandMax = bmax, BandAdjustmentMeters = badj, Priority = prio, CuttingAllowanceMeters = allow, WastagePercent = 5, RoundingIncrement = 0.25m };
        db.ConsumptionRules.AddRange(
            R(shirt, "Shirt – standard", 1.6m), R(shirt, "Shirt – chest 42+", 1.6m, null, "chest", 42, 70, 0.25m, 50),
            R(trouser, "Trousers – standard", 1.25m), R(suit, "Blazer – standard", 2.1m, 58, null, null, null, 0, 50), R(suit, "Blazer – generic", 2.6m),
            R(kurta, "Kurta – standard", 2.3m), R(blouse, "Blouse – standard", 0.9m), R(kameez, "Salwar suit – standard", 5.5m), R(dress, "Dress – standard", 2.8m));

        await db.SaveChangesAsync();
        await EnsureFabricMastersAsync(db);
        await EnsureLocationsAsync(db);
        await EnsureDeliveryAgentAsync(db, hasher);
        log.LogInformation("Seed complete.");
    }

    /// <summary>A demo delivery person, only alongside the other demo accounts and only if there is none yet.</summary>
    private static async Task EnsureDeliveryAgentAsync(AppDbContext db, IPasswordHasher hasher)
    {
        if (!await db.Users.AnyAsync(u => u.Email == "admin@stitchmate.com") || await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Role == UserRole.DeliveryAgent)) return;
        db.Users.Add(new AppUser { FullName = "Deepak Delivery", Email = "delivery@stitchmate.com", Phone = "+91 9000012345", PasswordHash = hasher.Hash("Delivery@123"), Role = UserRole.DeliveryAgent, EmailVerified = true, StaffProfile = new StaffProfile { EmployeeCode = "DLV001" } });
        await db.SaveChangesAsync();
    }

    /// <summary>Unpaid orders from the old flow (visit or quotation first) are priced and moved to "awaiting payment": payment now comes before the field visit.</summary>
    private static async Task MoveUnpaidOrdersToPaymentAsync(IServiceProvider sp, AppDbContext db, ILogger log)
    {
        var early = new[] { OrderStatus.VerificationPending, OrderStatus.VisitAssigned, OrderStatus.ReviewRequired, OrderStatus.Verified, OrderStatus.Quoted };
        var ids = await db.Orders.Where(o => early.Contains(o.Status) && o.AmountPaid == 0).Select(o => o.Id).ToListAsync();
        if (ids.Count == 0) return;
        var orders = sp.GetRequiredService<StitchMate.Application.Features.OrderService>();
        foreach (var id in ids)
        {
            try { await orders.PriceAsync(id, "Moved to awaiting payment (payment now comes before the field visit)", CancellationToken.None); }
            catch (Exception ex) { log.LogWarning(ex, "Could not price order {OrderId} automatically.", id); }
        }
    }

    /// <summary>Adds the starting fabric categories (and demo brands for the demo fabrics) once. Does nothing if any category exists.</summary>
    /// <summary>India and its states and union territories, once, so the shop only has to add districts and cities.</summary>
    private static async Task EnsureLocationsAsync(AppDbContext db)
    {
        if (await db.GeoCountries.IgnoreQueryFilters().AnyAsync()) return;
        var india = new GeoCountry { Name = "India", Code = "IN", SortOrder = 1 };
        db.GeoCountries.Add(india);
        string[] states = ["Andhra Pradesh", "Arunachal Pradesh", "Assam", "Bihar", "Chhattisgarh", "Goa", "Gujarat", "Haryana", "Himachal Pradesh", "Jharkhand", "Karnataka", "Kerala", "Madhya Pradesh", "Maharashtra", "Manipur", "Meghalaya", "Mizoram", "Nagaland", "Odisha", "Punjab", "Rajasthan", "Sikkim", "Tamil Nadu", "Telangana", "Tripura", "Uttar Pradesh", "Uttarakhand", "West Bengal",
            "Andaman and Nicobar Islands", "Chandigarh", "Dadra and Nagar Haveli and Daman and Diu", "Delhi", "Jammu and Kashmir", "Ladakh", "Lakshadweep", "Puducherry"];
        for (var i = 0; i < states.Length; i++) db.GeoStates.Add(new GeoState { CountryId = india.Id, Name = states[i], SortOrder = i + 1 });
        await db.SaveChangesAsync();
    }

    private static async Task EnsureFabricMastersAsync(AppDbContext db)
    {
        if (await db.FabricCategories.IgnoreQueryFilters().AnyAsync()) return;
        FabricCategory Cat(string name, int order) => new() { Name = name, SortOrder = order };
        var shirt = Cat("Shirt", 1); var pant = Cat("Pant", 2); var kurta = Cat("Kurta", 3); var suit = Cat("Suit & Blazer", 4); var blouse = Cat("Blouse", 5); var dress = Cat("Dress", 6);
        db.FabricCategories.AddRange(shirt, pant, kurta, suit, blouse, dress);

        var byGarment = new Dictionary<string, FabricCategory> { ["M-SHIRT"] = shirt, ["M-TROUSER"] = pant, ["M-KURTA"] = kurta, ["M-BLAZER"] = suit, ["F-BLOUSE"] = blouse, ["F-SUIT"] = kurta, ["F-DRESS"] = dress };
        foreach (var g in await db.Garments.ToListAsync()) if (byGarment.TryGetValue(g.Code, out var c)) g.FabricCategoryId = c.Id;

        var demo = new Dictionary<string, (string Brand, FabricCategory[] Cats)>
        {
            ["COT-WHT-44"] = ("Heritage Weaves", [shirt, kurta]),
            ["COT-BLU-58"] = ("Heritage Weaves", [shirt, dress]),
            ["WOL-NVY-58"] = ("Royal Mills", [pant, suit]),
            ["SLK-RED-44"] = ("Royal Mills", [kurta, blouse, dress]),
        };
        var variants = await db.FabricVariants.Where(f => demo.Keys.Contains(f.Sku)).ToListAsync();
        var brands = new Dictionary<string, FabricBrand>();
        foreach (var v in variants)
        {
            var (brandName, cats) = demo[v.Sku];
            if (!brands.TryGetValue(brandName, out var brand)) { brand = new FabricBrand { Name = brandName }; brands[brandName] = brand; db.FabricBrands.Add(brand); }
            v.BrandId = brand.Id;
            foreach (var c in cats) db.FabricCategoryLinks.Add(new FabricCategoryLink { FabricVariantId = v.Id, FabricCategoryId = c.Id });
        }
        await db.SaveChangesAsync();
    }
}
