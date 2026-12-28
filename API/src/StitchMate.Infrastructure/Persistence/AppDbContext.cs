using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser? current = null, IAuditSealer? sealer = null) : DbContext(options), IAppDbContext
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<EmailOtp> EmailOtps => Set<EmailOtp>();
    public DbSet<Banner> Banners => Set<Banner>();
    public DbSet<StaffProfile> StaffProfiles => Set<StaffProfile>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<CustomerProfile> CustomerProfiles => Set<CustomerProfile>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<ServiceArea> ServiceAreas => Set<ServiceArea>();
    public DbSet<GeoCountry> GeoCountries => Set<GeoCountry>();
    public DbSet<GeoState> GeoStates => Set<GeoState>();
    public DbSet<GeoDistrict> GeoDistricts => Set<GeoDistrict>();
    public DbSet<GeoCity> GeoCities => Set<GeoCity>();
    public DbSet<MeasurementProfile> MeasurementProfiles => Set<MeasurementProfile>();
    public DbSet<GarmentCategory> GarmentCategories => Set<GarmentCategory>();
    public DbSet<GarmentSubCategory> GarmentSubCategories => Set<GarmentSubCategory>();
    public DbSet<Garment> Garments => Set<Garment>();
    public DbSet<MeasurementMaster> MeasurementMasters => Set<MeasurementMaster>();
    public DbSet<GarmentMeasurementMapping> GarmentMeasurementMappings => Set<GarmentMeasurementMapping>();
    public DbSet<DesignOption> DesignOptions => Set<DesignOption>();
    public DbSet<MeasurementSet> MeasurementSets => Set<MeasurementSet>();
    public DbSet<MeasurementSetVersion> MeasurementSetVersions => Set<MeasurementSetVersion>();
    public DbSet<MeasurementValue> MeasurementValues => Set<MeasurementValue>();
    public DbSet<MeasurementChangeHistory> MeasurementChanges => Set<MeasurementChangeHistory>();
    public DbSet<VisitTask> VisitTasks => Set<VisitTask>();
    public DbSet<VisitStatusHistory> VisitStatusHistory => Set<VisitStatusHistory>();
    public DbSet<FabricHandover> FabricHandovers => Set<FabricHandover>();
    public DbSet<HandoverItem> HandoverItems => Set<HandoverItem>();
    public DbSet<FabricType> FabricTypes => Set<FabricType>();
    public DbSet<DeliveryTask> DeliveryTasks => Set<DeliveryTask>();
    public DbSet<FabricBrand> FabricBrands => Set<FabricBrand>();
    public DbSet<FabricCategory> FabricCategories => Set<FabricCategory>();
    public DbSet<FabricCategoryLink> FabricCategoryLinks => Set<FabricCategoryLink>();
    public DbSet<FabricVariant> FabricVariants => Set<FabricVariant>();
    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();
    public DbSet<ConsumptionRule> ConsumptionRules => Set<ConsumptionRule>();
    public DbSet<CalculationHistory> CalculationHistory => Set<CalculationHistory>();
    public DbSet<StitchingOrder> Orders => Set<StitchingOrder>();
    public DbSet<StitchingOrderItem> OrderItems => Set<StitchingOrderItem>();
    public DbSet<OrderStatusHistory> OrderStatusHistory => Set<OrderStatusHistory>();
    public DbSet<ProductionTask> ProductionTasks => Set<ProductionTask>();
    public DbSet<QualityCheck> QualityChecks => Set<QualityCheck>();
    public DbSet<PaymentTransaction> Payments => Set<PaymentTransaction>();
    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<CustomerNote> CustomerNotes => Set<CustomerNote>();
    public DbSet<OrderNote> OrderNotes => Set<OrderNote>();
    public DbSet<UserNotification> Notifications => Set<UserNotification>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<decimal>().HavePrecision(18, 4);
        b.Properties<string>().HaveMaxLength(500);
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        foreach (var et in m.Model.GetEntityTypes().Where(t => typeof(BaseEntity).IsAssignableFrom(t.ClrType)))
        {
            var p = Expression.Parameter(et.ClrType, "e");
            var filter = Expression.Lambda(Expression.Equal(Expression.Property(p, nameof(BaseEntity.IsDeleted)), Expression.Constant(false)), p);
            m.Entity(et.ClrType).HasQueryFilter(filter);
            m.Entity(et.ClrType).Property(nameof(BaseEntity.RowVersion)).IsRowVersion();
            m.Entity(et.ClrType).Property(nameof(BaseEntity.Id)).ValueGeneratedNever();
        }
        foreach (var fk in m.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys())) fk.DeleteBehavior = DeleteBehavior.Restrict;

        m.Entity<AppUser>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(256); e.Property(x => x.PasswordHash).HasMaxLength(300);
            e.HasOne(x => x.CustomerProfile).WithOne(x => x.User).HasForeignKey<CustomerProfile>(x => x.UserId);
            e.HasOne(x => x.StaffProfile).WithOne(x => x.User).HasForeignKey<StaffProfile>(x => x.UserId);
        });
        m.Entity<RefreshToken>(e => { e.HasIndex(x => x.TokenHash).IsUnique(); e.Property(x => x.TokenHash).HasMaxLength(100); e.Ignore(x => x.IsActive); });
        m.Entity<SystemSetting>().HasIndex(x => x.Key).IsUnique();
        m.Entity<AuditLog>(e => { e.HasIndex(x => x.CreatedAtUtc); e.HasIndex(x => new { x.EntityName, x.EntityId }); e.HasIndex(x => x.UserId); e.Property(x => x.IpAddress).HasMaxLength(64); e.Property(x => x.Seal).HasMaxLength(64); e.Property(x => x.OldValues).HasMaxLength(4000); e.Property(x => x.NewValues).HasMaxLength(4000); });
        m.Entity<Garment>().HasIndex(x => x.Code).IsUnique();
        m.Entity<MeasurementMaster>().HasIndex(x => x.Code).IsUnique();
        m.Entity<DeliveryTask>(e => { e.HasIndex(x => new { x.AgentId, x.Status }); e.HasIndex(x => x.OrderId); e.Property(x => x.Note).HasMaxLength(300); e.Property(x => x.FailureReason).HasMaxLength(300); e.Property(x => x.ReceivedBy).HasMaxLength(80); e.Property(x => x.CashCollected).HasPrecision(18, 2); e.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict); e.HasOne(x => x.Agent).WithMany().HasForeignKey(x => x.AgentId).OnDelete(DeleteBehavior.Restrict); e.HasOne(x => x.Address).WithMany().HasForeignKey(x => x.AddressId).OnDelete(DeleteBehavior.Restrict); });
        m.Entity<FabricBrand>(e => { e.HasIndex(x => x.Name); e.Property(x => x.Name).HasMaxLength(60); e.Property(x => x.Description).HasMaxLength(300); });
        m.Entity<GeoCountry>(e => { e.HasIndex(x => x.Name).IsUnique(); e.Property(x => x.Name).HasMaxLength(80); e.Property(x => x.Code).HasMaxLength(10); });
        m.Entity<GeoState>(e => { e.HasIndex(x => new { x.CountryId, x.Name }).IsUnique(); e.Property(x => x.Name).HasMaxLength(80); e.Property(x => x.Code).HasMaxLength(10); e.HasOne<GeoCountry>().WithMany().HasForeignKey(x => x.CountryId).OnDelete(DeleteBehavior.Restrict); });
        m.Entity<GeoDistrict>(e => { e.HasIndex(x => new { x.StateId, x.Name }).IsUnique(); e.Property(x => x.Name).HasMaxLength(80); e.HasOne<GeoState>().WithMany().HasForeignKey(x => x.StateId).OnDelete(DeleteBehavior.Restrict); });
        m.Entity<GeoCity>(e => { e.HasIndex(x => new { x.DistrictId, x.Name }).IsUnique(); e.Property(x => x.Name).HasMaxLength(80); e.HasOne<GeoDistrict>().WithMany().HasForeignKey(x => x.DistrictId).OnDelete(DeleteBehavior.Restrict); });
        m.Entity<ServiceArea>(e => { e.HasOne<GeoCountry>().WithMany().HasForeignKey(x => x.CountryId).OnDelete(DeleteBehavior.Restrict); e.HasOne<GeoState>().WithMany().HasForeignKey(x => x.StateId).OnDelete(DeleteBehavior.Restrict); e.HasOne<GeoDistrict>().WithMany().HasForeignKey(x => x.DistrictId).OnDelete(DeleteBehavior.Restrict); e.HasOne<GeoCity>().WithMany().HasForeignKey(x => x.CityId).OnDelete(DeleteBehavior.Restrict); });
        m.Entity<GarmentSubCategory>(e => { e.HasIndex(x => new { x.CategoryId, x.Name }).IsUnique(); e.Property(x => x.Name).HasMaxLength(80); e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict); });
        m.Entity<Garment>().HasOne(x => x.SubCategory).WithMany().HasForeignKey(x => x.SubCategoryId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<FabricCategory>(e => { e.HasIndex(x => x.Name); e.Property(x => x.Name).HasMaxLength(60); e.Property(x => x.Description).HasMaxLength(300); });
        m.Entity<FabricCategoryLink>(e => { e.HasKey(x => new { x.FabricVariantId, x.FabricCategoryId }); e.HasIndex(x => x.FabricCategoryId); e.HasOne<FabricCategory>().WithMany().HasForeignKey(x => x.FabricCategoryId); e.HasOne<FabricVariant>().WithMany(v => v.Categories).HasForeignKey(x => x.FabricVariantId); });
        m.Entity<FabricVariant>(e => { e.HasIndex(x => x.Sku).IsUnique(); e.Ignore(x => x.AvailableMeters); e.ToTable(t => t.HasCheckConstraint("CK_Fabric_Stock", "[StockMeters] >= 0 AND [ReservedMeters] >= 0")); });
        m.Entity<MeasurementSet>().HasIndex(x => new { x.MeasurementProfileId, x.GarmentId });
        m.Entity<MeasurementSetVersion>(e => { e.HasIndex(x => new { x.MeasurementSetId, x.VersionNumber }).IsUnique(); e.HasMany(x => x.Values).WithOne().HasForeignKey(x => x.VersionId); });
        m.Entity<MeasurementValue>(e => { e.Property(x => x.Value).HasPrecision(9, 3); e.Property(x => x.NormalizedValueCm).HasPrecision(9, 3); e.HasIndex(x => new { x.VersionId, x.MeasurementCode }).IsUnique(); });
        m.Entity<MeasurementChangeHistory>().HasIndex(x => x.VersionId);
        m.Entity<GarmentMeasurementMapping>().HasIndex(x => new { x.GarmentId, x.MeasurementMasterId }).IsUnique();
        m.Entity<StitchingOrder>(e => { e.HasIndex(x => x.OrderNumber).IsUnique(); e.HasIndex(x => x.Status); e.Property(x => x.OrderNumber).HasMaxLength(30); });
        m.Entity<StitchingOrderItem>(e => { e.Property(x => x.ConfirmedSnapshot).HasColumnType("nvarchar(max)"); e.Property(x => x.DesignOptionIds).HasMaxLength(2000); });
        m.Entity<CalculationHistory>(e => { e.Property(x => x.InputSnapshot).HasColumnType("nvarchar(max)"); e.Property(x => x.Explanation).HasMaxLength(2000); });
        m.Entity<VisitTask>(e => { e.HasIndex(x => new { x.AssistantTailorId, x.ScheduledStartUtc }); e.HasMany(x => x.History).WithOne().HasForeignKey(x => x.VisitTaskId); });
        m.Entity<FabricHandover>().HasIndex(x => x.ReceiptNumber).IsUnique();
        m.Entity<FabricHandover>().HasMany(x => x.Items).WithOne().HasForeignKey(x => x.FabricHandoverId);
        m.Entity<PaymentTransaction>().HasIndex(x => new { x.OrderId, x.IdempotencyKey }).IsUnique();
        m.Entity<PaymentTransaction>().HasIndex(x => x.GatewayOrderId);
        m.Entity<PaymentTransaction>().Property(x => x.IdempotencyKey).HasMaxLength(100);
        m.Entity<StitchingOrder>().HasMany(x => x.History).WithOne().HasForeignKey(x => x.OrderId);
        m.Entity<ConsumptionRule>().HasIndex(x => new { x.GarmentId, x.IsActive });
        m.Entity<Attachment>(e => { e.HasIndex(x => x.OrderId); e.HasIndex(x => new { x.IsLinked, x.CreatedAtUtc }); e.Property(x => x.StorageKey).HasMaxLength(200); e.Property(x => x.Sha256).HasMaxLength(64); e.Property(x => x.ContentType).HasMaxLength(50); });
        m.Entity<IdempotencyRecord>(e => { e.HasIndex(x => new { x.UserId, x.Key }).IsUnique(); e.HasIndex(x => x.CreatedAtUtc); e.Property(x => x.Key).HasMaxLength(100); e.Property(x => x.Path).HasMaxLength(200); e.Property(x => x.RequestHash).HasMaxLength(64); e.Property(x => x.ResponseJson).HasColumnType("nvarchar(max)"); });
        m.Entity<NotificationTemplate>(e => { e.HasIndex(x => x.Key).IsUnique(); e.Property(x => x.Key).HasMaxLength(80); e.Property(x => x.Title).HasMaxLength(100); e.Property(x => x.Body).HasMaxLength(500); });
        m.Entity<OrderNote>(e => { e.HasIndex(x => x.OrderId); e.Property(x => x.Text).HasMaxLength(1000); });
        m.Entity<StitchingOrder>().HasIndex(x => new { x.Status, x.CreatedAtUtc });
        m.Entity<CustomerNote>(e => { e.HasIndex(x => x.CustomerProfileId); e.Property(x => x.Text).HasMaxLength(1000); });
        m.Entity<RolePermission>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.HasIndex(x => new { x.Role, x.Permission }).IsUnique(); e.Property(x => x.Permission).HasMaxLength(60); });
        m.Entity<DeviceToken>(e => { e.HasIndex(x => x.Token).IsUnique(); e.HasIndex(x => x.UserId); e.Property(x => x.Token).HasMaxLength(200); });
        m.Entity<UserNotification>(e => { e.HasIndex(x => new { x.UserId, x.CreatedAtUtc }); e.Property(x => x.Body).HasMaxLength(1000); e.Property(x => x.DataJson).HasMaxLength(1000); e.Property(x => x.TemplateKey).HasMaxLength(80); e.Property(x => x.Channels).HasMaxLength(40); e.HasIndex(x => new { x.TemplateKey, x.CreatedAtUtc }); });
        m.Entity<CustomerAddress>().Property(x => x.Latitude).HasPrecision(9, 6);
        m.Entity<CustomerAddress>().Property(x => x.Longitude).HasPrecision(9, 6);
    }

    // Business configuration whose changes must always be traceable (prices, rules, catalogue, people).
    private static readonly HashSet<Type> Audited =
    [
        typeof(Garment), typeof(GarmentCategory), typeof(GarmentSubCategory), typeof(DesignOption), typeof(MeasurementMaster), typeof(FabricVariant),
        typeof(FabricType), typeof(FabricBrand), typeof(FabricCategory), typeof(ConsumptionRule), typeof(ServiceArea), typeof(GeoCountry), typeof(GeoState), typeof(GeoDistrict), typeof(GeoCity), typeof(AppUser), typeof(StaffProfile), typeof(NotificationTemplate),
    ];
    private static readonly HashSet<string> NotAudited = ["RowVersion", "UpdatedAtUtc", "CreatedAtUtc", "PasswordHash", "LastLoginUtc", "IsDeleted"];

    private static object? Plain(object? v) => v is Enum ? v.ToString() : v;
    private static string? Json(Dictionary<string, object?> d)
    {
        if (d.Count == 0) return null;
        var s = System.Text.Json.JsonSerializer.Serialize(d);
        return s.Length > 4000 ? s[..3999] + "…" : s;
    }

    /// <summary>Records who changed which setting-like record, with old and new values. Only user-driven changes are captured (not seeding or background jobs).</summary>
    private void CaptureAudit()
    {
        if (current?.UserId is null) return;
        var logs = new List<AuditLog>();
        foreach (var e in ChangeTracker.Entries().Where(x => Audited.Contains(x.Entity.GetType()) && x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList())
        {
            var oldV = new Dictionary<string, object?>(); var newV = new Dictionary<string, object?>();
            string action;
            if (e.State == EntityState.Added)
            {
                action = "Created";
                foreach (var p in e.Properties) if (!NotAudited.Contains(p.Metadata.Name) && p.CurrentValue != null) newV[p.Metadata.Name] = Plain(p.CurrentValue);
            }
            else if (e.State == EntityState.Deleted)
            {
                action = "Deleted";
                foreach (var p in e.Properties) if (!NotAudited.Contains(p.Metadata.Name) && p.OriginalValue != null) oldV[p.Metadata.Name] = Plain(p.OriginalValue);
            }
            else
            {
                var softDeleted = e.Property(nameof(BaseEntity.IsDeleted)) is { IsModified: true, CurrentValue: true };
                action = softDeleted ? "Deleted" : "Updated";
                foreach (var p in e.Properties)
                {
                    if (!p.IsModified || NotAudited.Contains(p.Metadata.Name)) continue;
                    if (Equals(p.OriginalValue, p.CurrentValue)) continue;
                    oldV[p.Metadata.Name] = Plain(p.OriginalValue); newV[p.Metadata.Name] = Plain(p.CurrentValue);
                }
                if (oldV.Count == 0 && !softDeleted) continue;
            }
            logs.Add(new AuditLog { Action = action, EntityName = e.Entity.GetType().Name, EntityId = e.Properties.FirstOrDefault(p => p.Metadata.IsPrimaryKey())?.CurrentValue?.ToString(), OldValues = Json(oldV), NewValues = Json(newV) });
        }
        AuditLogs.AddRange(logs);
    }

    /// <summary>Fills who/where for every new entry and seals it.</summary>
    private void SealNewAuditEntries()
    {
        foreach (var e in ChangeTracker.Entries<AuditLog>().Where(x => x.State == EntityState.Added))
        {
            var a = e.Entity;
            a.UserId ??= current?.UserId; a.UserRole ??= current?.Role?.ToString(); a.CorrelationId ??= current?.CorrelationId; a.IpAddress ??= current?.IpAddress;
            if (a.OldValues is { Length: > 4000 }) a.OldValues = a.OldValues[..3999] + "…";
            if (a.NewValues is { Length: > 4000 }) a.NewValues = a.NewValues[..3999] + "…";
            if (a.Reason is { Length: > 500 }) a.Reason = a.Reason[..500];
            a.Seal = sealer?.Seal(a);
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        CaptureAudit();
        SealNewAuditEntries();
        foreach (var e in ChangeTracker.Entries())
        {
            // Audit/measurement history is append-only; measurement values are immutable once written.
            if (e.State is EntityState.Modified or EntityState.Deleted && e.Entity is AuditLog or MeasurementChangeHistory or MeasurementValue)
                throw new InvalidOperationException($"{e.Entity.GetType().Name} is immutable.");
            if (e.Entity is BaseEntity be && e.State == EntityState.Modified) be.UpdatedAtUtc = DateTime.UtcNow;
        }
        return base.SaveChangesAsync(ct);
    }

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct = default)
    {
        if (Database.CurrentTransaction != null) return await work();
        await using IDbContextTransaction tx = await Database.BeginTransactionAsync(ct);
        try { var r = await work(); await tx.CommitAsync(ct); return r; }
        catch { await tx.RollbackAsync(ct); throw; }
    }
}
