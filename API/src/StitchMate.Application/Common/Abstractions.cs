using Microsoft.EntityFrameworkCore;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Common;

public interface IAppDbContext
{
    DbSet<AppUser> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<EmailOtp> EmailOtps { get; }
    DbSet<Banner> Banners { get; }
    DbSet<StaffProfile> StaffProfiles { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<SystemSetting> SystemSettings { get; }
    DbSet<CustomerProfile> CustomerProfiles { get; }
    DbSet<CustomerAddress> CustomerAddresses { get; }
    DbSet<ServiceArea> ServiceAreas { get; }
    DbSet<GeoCountry> GeoCountries { get; }
    DbSet<GeoState> GeoStates { get; }
    DbSet<GeoDistrict> GeoDistricts { get; }
    DbSet<GeoCity> GeoCities { get; }
    DbSet<MeasurementProfile> MeasurementProfiles { get; }
    DbSet<GarmentCategory> GarmentCategories { get; }
    DbSet<GarmentSubCategory> GarmentSubCategories { get; }
    DbSet<Garment> Garments { get; }
    DbSet<MeasurementMaster> MeasurementMasters { get; }
    DbSet<GarmentMeasurementMapping> GarmentMeasurementMappings { get; }
    DbSet<DesignOption> DesignOptions { get; }
    DbSet<MeasurementSet> MeasurementSets { get; }
    DbSet<MeasurementSetVersion> MeasurementSetVersions { get; }
    DbSet<MeasurementValue> MeasurementValues { get; }
    DbSet<MeasurementChangeHistory> MeasurementChanges { get; }
    DbSet<VisitTask> VisitTasks { get; }
    DbSet<VisitStatusHistory> VisitStatusHistory { get; }
    DbSet<FabricHandover> FabricHandovers { get; }
    DbSet<HandoverItem> HandoverItems { get; }
    DbSet<FabricType> FabricTypes { get; }
    DbSet<DeliveryTask> DeliveryTasks { get; }
    DbSet<FabricBrand> FabricBrands { get; }
    DbSet<FabricCategory> FabricCategories { get; }
    DbSet<FabricCategoryLink> FabricCategoryLinks { get; }
    DbSet<FabricVariant> FabricVariants { get; }
    DbSet<StockTransaction> StockTransactions { get; }
    DbSet<ConsumptionRule> ConsumptionRules { get; }
    DbSet<CalculationHistory> CalculationHistory { get; }
    DbSet<StitchingOrder> Orders { get; }
    DbSet<StitchingOrderItem> OrderItems { get; }
    DbSet<OrderStatusHistory> OrderStatusHistory { get; }
    DbSet<ProductionTask> ProductionTasks { get; }
    DbSet<QualityCheck> QualityChecks { get; }
    DbSet<PaymentTransaction> Payments { get; }
    DbSet<DeviceToken> DeviceTokens { get; }
    DbSet<Attachment> Attachments { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<NotificationTemplate> NotificationTemplates { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<CustomerNote> CustomerNotes { get; }
    DbSet<OrderNote> OrderNotes { get; }
    DbSet<UserNotification> Notifications { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct = default);
}

public interface ICurrentUser
{
    Guid? UserId { get; }
    UserRole? Role { get; }
    string? CorrelationId { get; }
    string? IpAddress { get; }
    Guid RequireUserId();
}

public interface ITokenService
{
    string CreateAccessToken(AppUser user);
    (string token, string hash) CreateRefreshToken();
    string Hash(string value);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public class AppException : Exception
{
    public int StatusCode { get; }
    /// <summary>Stable machine-readable reason (e.g. MEASUREMENTS_CHANGED) so clients can offer the right resolution.</summary>
    public string? Code { get; }
    public Dictionary<string, object?> Extra { get; } = new();
    public AppException(string message, int statusCode = 400, string? code = null) : base(message) { StatusCode = statusCode; Code = code; }
    public static AppException NotFound(string what) => new($"{what} was not found.", 404);
    public static AppException Forbidden(string msg = "You do not have access to this resource.") => new(msg, 403);
    public static AppException Conflict(string msg) => new(msg, 409);
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public static class Clock
{
    /// <summary>
    /// Offline-captured events carry the device time. Accept it only within a sane window (up to 7 days old, never in the future)
    /// so a wrong device clock cannot backdate or postdate audit records.
    /// </summary>
    public static DateTime Clamp(DateTime? client, DateTime nowUtc)
    {
        if (client is null) return nowUtc;
        var c = client.Value.Kind == DateTimeKind.Utc ? client.Value : client.Value.ToUniversalTime();
        if (c > nowUtc) return nowUtc;
        if (c < nowUtc.AddDays(-7)) return nowUtc;
        return c;
    }
}

/// <summary>The handover code for a delivery. Derived from a server secret, so nothing sensitive is stored.</summary>
public interface IDeliveryCode
{
    string For(Guid deliveryId);
}
