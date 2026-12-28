using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record CustomerMeDto(Guid Id, string FullName, string Email, string Phone, Gender? Gender, bool MeasurementConsentGiven, bool EmailVerified = true);
public record UpdateCustomerRequest(string FullName, string Phone, Gender? Gender, bool? MeasurementConsent);
public record AddressDto(Guid Id, string Label, string Line1, string? Line2, string City, string State, string PostalCode, bool IsDefault, bool IsServiceable = true, string? ServiceAreaName = null, decimal? MinDepositPercent = null, decimal DiscountPercent = 0);
public record UpsertAddressRequest(string Label, string Line1, string? Line2, string City, string State, string PostalCode, decimal? Latitude, decimal? Longitude, bool IsDefault);
public record ProfileDto(Guid Id, string Name, Gender Gender, string? Relationship);
public record UpsertProfileRequest(string Name, Gender Gender, string? Relationship);
public record StaffDto(Guid Id, string FullName, string Email, string Phone, string Role, bool IsActive, string? EmployeeCode, string? ServiceArea, DateTime? LastLoginUtc);
public record CreateStaffRequest(string FullName, string Email, string Phone, string Password, UserRole Role, string? EmployeeCode, string? ServiceArea, int? MaxDailyVisits);
public record UpdateStaffRequest(string FullName, string Phone, bool IsActive, string? ServiceArea, int? MaxDailyVisits, bool? IsAvailable);
public record ServiceAreaRequest(string Name, string? PostalCodes, decimal VisitFee, decimal DeliveryFee, bool IsActive, Guid? CountryId = null, Guid? StateId = null, Guid? DistrictId = null, Guid? CityId = null, decimal? MinDepositPercent = null, decimal DiscountPercent = 0);

/// <summary>Which postal codes the shop serves: the pincodes listed on active service areas.</summary>
public static class ServiceCoverage
{
    public static List<string> Pins(ServiceArea a) => (a.PostalCodes ?? "").Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
    public static async Task<ServiceArea?> FindAsync(IAppDbContext db, string? postalCode, CancellationToken ct)
    {
        var pin = (postalCode ?? "").Trim();
        if (pin.Length == 0) return null;
        var areas = await db.ServiceAreas.Where(s => s.IsActive && s.PostalCodes != null).ToListAsync(ct);
        return areas.FirstOrDefault(s => Pins(s).Contains(pin));
    }
    public static string NotServedMessage(string? pin) => $"Sorry, we do not provide service at pincode {(pin ?? "").Trim()} yet. Please choose another address, or use shop service.";
}

public class CustomerService(IAppDbContext db, ICurrentUser user, IEmailSender email)
{
    private async Task<CustomerProfile> MeAsync(CancellationToken ct)
    {
        var uid = user.RequireUserId();
        return await db.CustomerProfiles.Include(c => c.User).FirstOrDefaultAsync(c => c.UserId == uid, ct) ?? throw AppException.NotFound("Customer profile");
    }

    public async Task<CustomerMeDto> GetAsync(CancellationToken ct)
    { var c = await MeAsync(ct); return new(c.Id, c.User!.FullName, c.User.Email, c.User.Phone, c.Gender, c.MeasurementConsentGiven, c.User.EmailVerified || !await email.RequireVerifiedAsync(ct)); }

    public async Task<CustomerMeDto> UpdateAsync(UpdateCustomerRequest r, CancellationToken ct)
    {
        var c = await MeAsync(ct);
        if (string.IsNullOrWhiteSpace(r.FullName)) throw new AppException("Name is required.");
        c.User!.FullName = r.FullName.Trim(); c.User.Phone = r.Phone.Trim(); c.Gender = r.Gender;
        if (r.MeasurementConsent == true && !c.MeasurementConsentGiven) { c.MeasurementConsentGiven = true; c.ConsentAtUtc = DateTime.UtcNow; }
        await db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }

    public async Task<List<AddressDto>> AddressesAsync(CancellationToken ct)
    {
        var c = await MeAsync(ct);
        var list = await db.CustomerAddresses.AsNoTracking().Where(a => a.CustomerProfileId == c.Id).OrderByDescending(a => a.IsDefault).ToListAsync(ct);
        var areas = await db.ServiceAreas.AsNoTracking().Where(s => s.IsActive && s.PostalCodes != null).ToListAsync(ct);
        return list.Select(a => { var area = areas.FirstOrDefault(s => ServiceCoverage.Pins(s).Contains(a.PostalCode.Trim())); return new AddressDto(a.Id, a.Label, a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.IsDefault, area != null, area?.Name, area?.MinDepositPercent, area?.DiscountPercent ?? 0); }).ToList();
    }

    public async Task<AddressDto> SaveAddressAsync(Guid? id, UpsertAddressRequest r, CancellationToken ct)
    {
        var c = await MeAsync(ct);
        if (string.IsNullOrWhiteSpace(r.Line1) || string.IsNullOrWhiteSpace(r.City) || string.IsNullOrWhiteSpace(r.PostalCode)) throw new AppException("Address line, city and postal code are required.");
        var a = id == null ? db.CustomerAddresses.Add(new CustomerAddress { CustomerProfileId = c.Id }).Entity
            : await db.CustomerAddresses.FirstOrDefaultAsync(x => x.Id == id && x.CustomerProfileId == c.Id, ct) ?? throw AppException.NotFound("Address");
        a.Label = r.Label; a.Line1 = r.Line1; a.Line2 = r.Line2; a.City = r.City; a.State = r.State; a.PostalCode = r.PostalCode; a.Latitude = r.Latitude; a.Longitude = r.Longitude;
        var area = await ServiceCoverage.FindAsync(db, r.PostalCode, ct);
        a.PostalCode = r.PostalCode.Trim();
        a.ServiceAreaId = area?.Id;
        if (r.IsDefault) foreach (var o in await db.CustomerAddresses.Where(x => x.CustomerProfileId == c.Id && x.Id != a.Id).ToListAsync(ct)) o.IsDefault = false;
        a.IsDefault = r.IsDefault || !await db.CustomerAddresses.AnyAsync(x => x.CustomerProfileId == c.Id && x.Id != a.Id, ct);
        await db.SaveChangesAsync(ct);
        return new AddressDto(a.Id, a.Label, a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.IsDefault, area != null, area?.Name, area?.MinDepositPercent, area?.DiscountPercent ?? 0);
    }

    public async Task DeleteAddressAsync(Guid id, CancellationToken ct)
    {
        var c = await MeAsync(ct);
        var a = await db.CustomerAddresses.FirstOrDefaultAsync(x => x.Id == id && x.CustomerProfileId == c.Id, ct) ?? throw AppException.NotFound("Address");
        a.IsDeleted = true; await db.SaveChangesAsync(ct);
    }

    public async Task<List<ProfileDto>> ProfilesAsync(CancellationToken ct)
    {
        var c = await MeAsync(ct);
        return await db.MeasurementProfiles.AsNoTracking().Where(p => p.CustomerProfileId == c.Id).Select(p => new ProfileDto(p.Id, p.Name, p.Gender, p.Relationship)).ToListAsync(ct);
    }

    public async Task<ProfileDto> SaveProfileAsync(Guid? id, UpsertProfileRequest r, CancellationToken ct)
    {
        var c = await MeAsync(ct);
        if (string.IsNullOrWhiteSpace(r.Name)) throw new AppException("Name is required.");
        var p = id == null ? db.MeasurementProfiles.Add(new MeasurementProfile { CustomerProfileId = c.Id }).Entity
            : await db.MeasurementProfiles.FirstOrDefaultAsync(x => x.Id == id && x.CustomerProfileId == c.Id, ct) ?? throw AppException.NotFound("Profile");
        p.Name = r.Name.Trim(); p.Gender = r.Gender; p.Relationship = r.Relationship;
        await db.SaveChangesAsync(ct);
        return new ProfileDto(p.Id, p.Name, p.Gender, p.Relationship);
    }
}

public class AdminService(IAppDbContext db, IPasswordHasher hasher, ICurrentUser user, IPermissionService perms)
{
    public async Task<List<StaffDto>> StaffAsync(CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Role != UserRole.Customer).OrderBy(u => u.FullName)
            .Select(u => new StaffDto(u.Id, u.FullName, u.Email, u.Phone, u.Role.ToString(), u.IsActive, u.StaffProfile!.EmployeeCode, u.StaffProfile.ServiceArea, u.LastLoginUtc)).ToListAsync(ct);

    public async Task<Guid> CreateStaffAsync(CreateStaffRequest r, CancellationToken ct)
    {
        if (r.Role == UserRole.Customer) throw new AppException("Use customer registration for customers.");
        var email = r.Email.Trim().ToLowerInvariant();
        if (!StrongEnough(r.Password)) throw new AppException("Use at least 10 characters, with letters and numbers.");
        if (await db.Users.AnyAsync(u => u.Email == email, ct)) throw AppException.Conflict("Email already in use.");
        var u = new AppUser { FullName = r.FullName.Trim(), Email = email, Phone = r.Phone, PasswordHash = hasher.Hash(r.Password), Role = r.Role, EmailVerified = true };
        u.StaffProfile = new StaffProfile { EmployeeCode = r.EmployeeCode ?? $"EMP{Random.Shared.Next(1000, 9999)}", ServiceArea = r.ServiceArea, MaxDailyVisits = r.MaxDailyVisits ?? 8 };
        db.Users.Add(u);
        await db.SaveChangesAsync(ct);
        return u.Id;
    }

    public async Task UpdateStaffAsync(Guid id, UpdateStaffRequest r, CancellationToken ct)
    {
        var u = await db.Users.Include(x => x.StaffProfile).FirstOrDefaultAsync(x => x.Id == id && x.Role != UserRole.Customer, ct) ?? throw AppException.NotFound("Staff member");
        if (id == user.UserId && !r.IsActive) throw new AppException("You cannot deactivate your own account.");
        u.FullName = r.FullName; u.Phone = r.Phone; u.IsActive = r.IsActive;
        if (u.StaffProfile != null) { u.StaffProfile.ServiceArea = r.ServiceArea; if (r.MaxDailyVisits != null) u.StaffProfile.MaxDailyVisits = r.MaxDailyVisits.Value; if (r.IsAvailable != null) u.StaffProfile.IsAvailable = r.IsAvailable.Value; }
        if (!r.IsActive)
            foreach (var t in await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAtUtc == null).ToListAsync(ct)) t.RevokedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        perms.InvalidateUser(id);
    }

    /// <summary>At least 10 characters with a letter and a digit.</summary>
    public static bool StrongEnough(string? p) => p is { Length: >= 10 } && p.Any(char.IsLetter) && p.Any(char.IsDigit);

    public async Task ResetPasswordAsync(Guid id, string newPassword, CancellationToken ct)
    {
        if (!StrongEnough(newPassword)) throw new AppException("Use at least 10 characters, with letters and numbers.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.Role != UserRole.Customer, ct) ?? throw AppException.NotFound("Staff member");
        u.PasswordHash = hasher.Hash(newPassword);
        foreach (var t in await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAtUtc == null).ToListAsync(ct)) t.RevokedAtUtc = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { Action = "PasswordReset", EntityName = nameof(AppUser), EntityId = id.ToString(), Reason = $"Password reset for {u.FullName} by an administrator; all their sessions were signed out." });
        await db.SaveChangesAsync(ct);
    }

    public async Task SignOutEverywhereAsync(Guid id, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.Role != UserRole.Customer, ct) ?? throw AppException.NotFound("Staff member");
        var live = await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAtUtc == null).ToListAsync(ct);
        foreach (var t in live) t.RevokedAtUtc = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { Action = "SessionsRevoked", EntityName = nameof(AppUser), EntityId = id.ToString(), Reason = $"{live.Count} session(s) of {u.FullName} signed out by an administrator." });
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<ServiceArea>> ServiceAreasAsync(CancellationToken ct) => await db.ServiceAreas.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);

    public async Task<Guid> SaveServiceAreaAsync(Guid? id, ServiceAreaRequest r, CancellationToken ct)
    {
        var e = id == null ? db.ServiceAreas.Add(new ServiceArea()).Entity : await db.ServiceAreas.FindAsync([id], ct) ?? throw AppException.NotFound("Service area");
        if (string.IsNullOrWhiteSpace(r.Name)) throw new AppException("A name is required.");
        if (r.VisitFee < 0 || r.DeliveryFee < 0) throw new AppException("Fees cannot be negative.");
        if (r.MinDepositPercent is < 0 or > 100) throw new AppException("Minimum deposit must be between 0 and 100%.");
        if (r.DiscountPercent is < 0 or > 100) throw new AppException("Discount must be between 0 and 100%.");
        // The chosen location must be one chain: the state in the country, the district in the state, the city in the district.
        if (r.StateId != null && r.CountryId == null) throw new AppException("Choose the country first.");
        if (r.DistrictId != null && r.StateId == null) throw new AppException("Choose the state first.");
        if (r.CityId != null && r.DistrictId == null) throw new AppException("Choose the district first.");
        if (r.CountryId != null && !await db.GeoCountries.AnyAsync(x => x.Id == r.CountryId, ct)) throw AppException.NotFound("Country");
        if (r.StateId != null && !await db.GeoStates.AnyAsync(x => x.Id == r.StateId && x.CountryId == r.CountryId, ct)) throw new AppException("The state is not in the selected country.");
        if (r.DistrictId != null && !await db.GeoDistricts.AnyAsync(x => x.Id == r.DistrictId && x.StateId == r.StateId, ct)) throw new AppException("The district is not in the selected state.");
        if (r.CityId != null && !await db.GeoCities.AnyAsync(x => x.Id == r.CityId && x.DistrictId == r.DistrictId, ct)) throw new AppException("The city is not in the selected district.");
        // A pincode can belong to only one area, otherwise fees would be ambiguous.
        var pins = (r.PostalCodes ?? "").Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
        if (pins.Any(p => !p.All(char.IsLetterOrDigit))) throw new AppException("Postal codes can contain only letters and digits, separated by commas.");
        if (r.IsActive && pins.Count > 0)
            foreach (var other in await db.ServiceAreas.AsNoTracking().Where(s => s.IsActive && s.Id != id && s.PostalCodes != null).ToListAsync(ct))
            {
                var clash = ServiceCoverage.Pins(other).Intersect(pins).FirstOrDefault();
                if (clash != null) throw AppException.Conflict($"Pincode {clash} is already in the service area '{other.Name}'.");
            }
        e.Name = r.Name.Trim(); e.PostalCodes = string.Join(",", pins); e.VisitFee = r.VisitFee; e.DeliveryFee = r.DeliveryFee; e.IsActive = r.IsActive;
        e.MinDepositPercent = r.MinDepositPercent == null ? null : Math.Round(r.MinDepositPercent.Value, 2); e.DiscountPercent = Math.Round(r.DiscountPercent, 2);
        e.CountryId = r.CountryId; e.StateId = r.StateId; e.DistrictId = r.DistrictId; e.CityId = r.CityId;
        await db.SaveChangesAsync(ct);
        // Addresses follow the new pincode list at once.
        var covered = await db.ServiceAreas.Where(s => s.IsActive && s.PostalCodes != null).ToListAsync(ct);
        foreach (var addr in await db.CustomerAddresses.ToListAsync(ct))
        {
            var match = covered.FirstOrDefault(s => ServiceCoverage.Pins(s).Contains(addr.PostalCode.Trim()))?.Id;
            if (addr.ServiceAreaId != match) addr.ServiceAreaId = match;
        }
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    public async Task<List<FabricVariant>> StockAsync(CancellationToken ct) => await db.FabricVariants.AsNoTracking().Include(f => f.FabricType).Include(f => f.Brand).Include(f => f.Categories).OrderBy(f => f.Name).ToListAsync(ct);

    public async Task<List<StockTransaction>> StockHistoryAsync(Guid fabricId, CancellationToken ct) =>
        await db.StockTransactions.AsNoTracking().Where(s => s.FabricVariantId == fabricId).OrderByDescending(s => s.CreatedAtUtc).Take(100).ToListAsync(ct);
}

public static class ApplicationModule
{
    public static IServiceCollection AddApplication(this IServiceCollection s)
    {
        s.AddScoped<AuthService>(); s.AddScoped<CatalogService>(); s.AddScoped<LocationService>(); s.AddScoped<BannerService>(); s.AddScoped<MeasurementService>(); s.AddScoped<VisitService>();
        s.AddScoped<CalculationService>(); s.AddScoped<OrderService>(); s.AddScoped<CustomerService>(); s.AddScoped<AdminService>();
        s.AddScoped<NotificationService>(); s.AddScoped<Notifier>(); s.AddScoped<AttachmentService>(); s.AddScoped<ReportService>(); s.AddScoped<AuditService>(); s.AddScoped<SettingsService>(); s.AddScoped<NotificationTemplateService>(); s.AddScoped<AccessService>(); s.AddScoped<DashboardService>(); s.AddScoped<CustomerManagementService>(); s.AddScoped<OrderManagementService>(); s.AddScoped<FabricMasterService>(); s.AddScoped<DeliveryService>(); s.AddScoped<AnalyticsService>();
        return s;
    }
}
