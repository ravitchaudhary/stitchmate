using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StitchMate.API.Infrastructure;
using StitchMate.Application.Common;
using StitchMate.Application.Features;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.API.Controllers;

/// <summary>Assistant Tailor field app endpoints. All access is scoped to the caller's own assigned visits in the service layer.</summary>
[Route("api/v1"), Authorize(Roles = Roles.Field)]
public class FieldController(VisitService visits, MeasurementService measurements) : ApiBase
{
    /// <summary>Downloads every open visit (customer, address, measurements, guides) so the app can work offline.</summary>
    [HttpGet("assistant-tailor/offline-pack")] public Task<OfflinePackDto> OfflinePack(CancellationToken ct) => visits.OfflinePackAsync(ct);
    [HttpGet("assistant-tailor/assignments")] public Task<List<VisitSummaryDto>> Assignments([FromQuery] VisitStatus? status, bool upcomingOnly = false, CancellationToken ct = default) => visits.MyAssignmentsAsync(status, upcomingOnly, ct);
    [HttpGet("visits/{id:guid}")] public Task<VisitDetailDto> Detail(Guid id, CancellationToken ct) => visits.DetailAsync(id, ct);
    [HttpGet("visits/{id:guid}/measurement-summary")] public Task<VisitDetailDto> Summary(Guid id, CancellationToken ct) => visits.DetailAsync(id, ct);
    [HttpPost("visits/{id:guid}/status"), Idempotent] public async Task<IActionResult> Status(Guid id, VisitStatusRequest r, CancellationToken ct) { await visits.UpdateStatusAsync(id, r, ct); return NoContent(); }
    [HttpPost("visits/{id:guid}/arrive"), Idempotent] public async Task<IActionResult> Arrive(Guid id, CancellationToken ct) { await visits.UpdateStatusAsync(id, new VisitStatusRequest(VisitStatus.Arrived, null), ct); return NoContent(); }
    [HttpPost("visits/{id:guid}/start"), Idempotent] public async Task<IActionResult> Start(Guid id, CancellationToken ct) { await visits.UpdateStatusAsync(id, new VisitStatusRequest(VisitStatus.InProgress, null), ct); return NoContent(); }
    [HttpPost("visits/{id:guid}/measurements/verify"), Idempotent] public Task<MeasurementVersionDto> Verify(Guid id, VerifyMeasurementsRequest r, CancellationToken ct) => measurements.VerifyAsync(id, r, ct);
    [HttpPost("visits/{id:guid}/measurements/corrections"), Idempotent] public Task<MeasurementVersionDto> Correct(Guid id, VerifyMeasurementsRequest r, CancellationToken ct) => measurements.VerifyAsync(id, r, ct);
    [HttpPost("visits/{id:guid}/fabric-handover"), Idempotent] public Task<HandoverReceiptDto> Handover(Guid id, HandoverRequest r, CancellationToken ct) => visits.RecordHandoverAsync(id, r, ct);
    [HttpPost("visits/{id:guid}/submit"), Idempotent] public async Task<IActionResult> Submit(Guid id, SubmitVisitRequest r, CancellationToken ct) { await visits.SubmitAsync(id, r.Report, r.OccurredAtUtc, ct); return NoContent(); }
    public record SubmitVisitRequest(string? Report, DateTime? OccurredAtUtc = null);
}

/// <summary>Production floor endpoints.</summary>
[Route("api/v1/production"), Authorize(Roles = "Admin,OrderManager,Supervisor,InventoryStaff,ProductionTailor,QualityChecker")]
public class ProductionController(OrderService orders, MeasurementService measurements) : ApiBase
{
    [HttpGet("tasks"), Permission("production.view")] public Task<List<ProductionTaskDto>> Tasks([FromQuery] bool mine, CancellationToken ct) => orders.TasksAsync(mine || User.IsInRole("ProductionTailor"), ct);
    [HttpGet("qc-queue"), Permission("quality.inspect")] public Task<List<ProductionTaskDto>> QcQueue(CancellationToken ct) => orders.QcQueueAsync(ct);
    [HttpPost("tasks"), Permission("production.assign")] public async Task<object> Assign(AssignProductionRequest r, CancellationToken ct) => new { id = await orders.AssignProductionAsync(r, ct) };
    [HttpPost("tasks/{id:guid}/complete"), Permission("production.advance")] public async Task<IActionResult> Advance(Guid id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] CompleteTaskRequest? r, CancellationToken ct) { await orders.AdvanceTaskAsync(id, r?.ActualFabricMeters, ct); return NoContent(); }
    [HttpPost("tasks/{id:guid}/quality"), Permission("quality.inspect")] public async Task<IActionResult> Quality(Guid id, QualityRequest r, CancellationToken ct) { await orders.RecordQualityAsync(id, r, ct); return NoContent(); }
    [HttpGet("measurements/{versionId:guid}"), Permission("production.view", "measurements.review")] public Task<MeasurementVersionDto> Measurements(Guid versionId, CancellationToken ct) => measurements.GetVersionAsync(versionId, ct);
}

/// <summary>Banners (offers, greetings, notices) the admin schedules for the apps and the admin panel.</summary>
[Route("api/v1/admin/banners"), Authorize(Roles = "Admin,OrderManager,Supervisor"), Permission("banners.manage")]
public class AdminBannersController(BannerService svc) : ApiBase
{
    [HttpGet] public Task<List<BannerDto>> List(CancellationToken ct) => svc.ListAsync(ct);
    [HttpPost] public Task<BannerDto> Add(UpsertBannerRequest r, CancellationToken ct) => svc.SaveAsync(null, r, ct);
    [HttpPut("{id:guid}")] public Task<BannerDto> Update(Guid id, UpsertBannerRequest r, CancellationToken ct) => svc.SaveAsync(id, r, ct);
    [HttpDelete("{id:guid}")] public async Task<IActionResult> Remove(Guid id, CancellationToken ct) { await svc.DeleteAsync(id, ct); return NoContent(); }
}

/// <summary>Country / State / District / City masters (kind is countries, states, districts or cities).</summary>
[Route("api/v1/admin/locations"), Authorize(Roles = "Admin,OrderManager,Supervisor")]
public class LocationsController(LocationService svc) : ApiBase
{
    [HttpGet("{kind}"), Permission("visits.view", "staff.manage", "areas.manage")] public Task<List<LocationDto>> List(string kind, Guid? parentId, CancellationToken ct) => svc.ListAsync(kind, parentId, true, ct);
    [HttpPost("{kind}"), Permission("areas.manage")] public Task<LocationDto> Add(string kind, UpsertLocationRequest r, CancellationToken ct) => svc.SaveAsync(kind, null, r, ct);
    [HttpPut("{kind}/{id:guid}"), Permission("areas.manage")] public Task<LocationDto> Update(string kind, Guid id, UpsertLocationRequest r, CancellationToken ct) => svc.SaveAsync(kind, id, r, ct);
}

[Route("api/v1/admin"), Authorize(Roles = "Admin,OrderManager,Supervisor,InventoryStaff,ProductionTailor,QualityChecker")]
public class AdminController(AdminService admin, VisitService visits, MeasurementService measurements, OrderService orders, CatalogService catalog, CalculationService calc, DashboardService dashboard, ICurrentUser user) : ApiBase
{
    /// <summary>Verifies photo storage end to end (write, read back, delete a probe object). Admin only.</summary>
    [HttpGet("storage/health"), Permission("settings.manage")]
    public async Task<StorageStatus> StorageHealth([FromServices] IBlobStorage storage, CancellationToken ct)
    {
        try { return await storage.CheckAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { throw new AppException("Storage check failed: " + ex.GetType().Name + ". See server logs.", 503); }
    }

    [HttpGet("dashboard"), Permission("dashboard.view")] public Task<DashboardDto> Dashboard(CancellationToken ct) => dashboard.GetAsync(ct);

    // Visits
    [HttpGet("visits"), Permission("visits.view")] public Task<List<VisitSummaryDto>> Visits([FromQuery] VisitStatus? status, DateTime? from, DateTime? to, CancellationToken ct) => visits.BoardAsync(status, from, to, ct);
    [HttpGet("tailors"), Permission("visits.view")] public Task<List<TailorDto>> Tailors([FromQuery] DateTime? day, CancellationToken ct) => visits.AvailableTailorsAsync(day ?? DateTime.UtcNow, ct);
    [HttpPost("visits/assign"), Permission("visits.assign")] public async Task<object> Assign(AssignVisitRequest r, CancellationToken ct) => new { id = await visits.AssignAsync(r, ct) };
    [HttpGet("visits/{id:guid}"), Permission("visits.view")] public Task<VisitDetailDto> VisitDetail(Guid id, CancellationToken ct) => visits.DetailAsync(id, ct);

    // Measurement review
    [HttpGet("measurements/{versionId:guid}"), Permission("measurements.review")] public Task<MeasurementVersionDto> Version(Guid versionId, CancellationToken ct) => measurements.GetVersionAsync(versionId, ct);
    [HttpGet("measurements/sets/{setId:guid}/history"), Permission("measurements.review")] public Task<List<MeasurementVersionDto>> History(Guid setId, CancellationToken ct) => measurements.HistoryAsync(setId, ct);
    [HttpPost("measurements/{id:guid}/correct"), Permission("measurements.correct")] public Task<MeasurementVersionDto> Correct(Guid id, AdminCorrectionRequest r, CancellationToken ct) => measurements.AdminCorrectAsync(id, r, ct);

    // Users
    [HttpGet("staff"), Permission("staff.manage")] public Task<List<StaffDto>> Staff(CancellationToken ct) => admin.StaffAsync(ct);
    [HttpPost("staff"), Permission("staff.manage")] public async Task<object> CreateStaff(CreateStaffRequest r, CancellationToken ct) => new { id = await admin.CreateStaffAsync(r, ct) };
    [HttpPut("staff/{id:guid}"), Permission("staff.manage")] public async Task<IActionResult> UpdateStaff(Guid id, UpdateStaffRequest r, CancellationToken ct) { await admin.UpdateStaffAsync(id, r, ct); return NoContent(); }
    [HttpGet("production-tailors"), Permission("production.assign")] public async Task<List<StaffDto>> ProductionTailors(CancellationToken ct) => (await admin.StaffAsync(ct)).Where(s => s.IsActive && s.Role == nameof(UserRole.ProductionTailor)).ToList();
    [HttpPost("staff/{id:guid}/reset-password"), Permission("staff.manage")] public async Task<IActionResult> ResetPassword(Guid id, ResetPasswordRequest r, CancellationToken ct) { await admin.ResetPasswordAsync(id, r.NewPassword, ct); return NoContent(); }
    [HttpPost("staff/{id:guid}/sign-out"), Permission("staff.manage")] public async Task<IActionResult> SignOutStaff(Guid id, CancellationToken ct) { await admin.SignOutEverywhereAsync(id, ct); return NoContent(); }
    [HttpGet("service-areas"), Permission("visits.view", "staff.manage", "areas.manage")] public Task<List<ServiceArea>> Areas(CancellationToken ct) => admin.ServiceAreasAsync(ct);
    [HttpPost("service-areas"), Permission("areas.manage")] public async Task<object> SaveArea(ServiceAreaRequest r, CancellationToken ct) => new { id = await admin.SaveServiceAreaAsync(null, r, ct) };
    [HttpPut("service-areas/{id:guid}"), Permission("areas.manage")] public async Task<object> UpdateArea(Guid id, ServiceAreaRequest r, CancellationToken ct) => new { id = await admin.SaveServiceAreaAsync(id, r, ct) };

    // Catalog masters
    [HttpGet("catalog/categories"), Permission("catalog.view")] public Task<List<CategoryDto>> Cats(CancellationToken ct) => catalog.CategoriesAsync(null, ct, true);
    [HttpGet("catalog/subcategories"), Permission("catalog.view")] public Task<List<SubCategoryDto>> SubCats(CancellationToken ct) => catalog.SubCategoriesAsync(null, null, true, ct);
    [HttpPost("catalog/subcategories"), Permission("catalog.manage")] public Task<SubCategoryDto> AddSubCat(UpsertSubCategoryRequest r, CancellationToken ct) => catalog.SaveSubCategoryAsync(null, r, ct);
    [HttpPut("catalog/subcategories/{id:guid}"), Permission("catalog.manage")] public Task<SubCategoryDto> UpdSubCat(Guid id, UpsertSubCategoryRequest r, CancellationToken ct) => catalog.SaveSubCategoryAsync(id, r, ct);
    [HttpPost("catalog/categories"), Permission("catalog.manage")] public Task<CategoryDto> AddCat(UpsertCategoryRequest r, CancellationToken ct) => catalog.SaveCategoryAsync(null, r, ct);
    [HttpPut("catalog/categories/{id:guid}"), Permission("catalog.manage")] public Task<CategoryDto> UpdCat(Guid id, UpsertCategoryRequest r, CancellationToken ct) => catalog.SaveCategoryAsync(id, r, ct);
    [HttpGet("catalog/garments"), Permission("catalog.view")] public Task<List<GarmentDto>> Garments(CancellationToken ct) => catalog.GarmentsAsync(null, null, null, true, ct);
    [HttpGet("catalog/garments/{id:guid}"), Permission("catalog.view")] public Task<GarmentDetailDto> Garment(Guid id, CancellationToken ct) => catalog.GarmentDetailAsync(id, ct);
    [HttpPost("catalog/garments"), Permission("catalog.manage")] public async Task<object> AddGarment(UpsertGarmentRequest r, CancellationToken ct) => new { id = await catalog.SaveGarmentAsync(null, r, ct) };
    [HttpPut("catalog/garments/{id:guid}"), Permission("catalog.manage")] public async Task<object> UpdGarment(Guid id, UpsertGarmentRequest r, CancellationToken ct) => new { id = await catalog.SaveGarmentAsync(id, r, ct) };
    [HttpPut("catalog/garments/{id:guid}/measurements"), Permission("catalog.manage")] public async Task<IActionResult> Map(Guid id, List<MappingItem> items, CancellationToken ct) { await catalog.SetGarmentMappingsAsync(id, items, ct); return NoContent(); }
    [HttpPost("catalog/garments/{id:guid}/design-options"), Permission("catalog.manage")] public async Task<object> AddDesign(Guid id, UpsertDesignOptionRequest r, CancellationToken ct) => new { id = await catalog.SaveDesignOptionAsync(id, null, r, ct) };
    [HttpPut("catalog/garments/{id:guid}/design-options/{optionId:guid}"), Permission("catalog.manage")] public async Task<object> UpdDesign(Guid id, Guid optionId, UpsertDesignOptionRequest r, CancellationToken ct) => new { id = await catalog.SaveDesignOptionAsync(id, optionId, r, ct) };
    [HttpGet("catalog/measurement-master"), Permission("catalog.view")] public Task<List<MeasurementMaster>> Masters(CancellationToken ct) => catalog.MeasurementMastersAsync(ct);
    [HttpPost("catalog/measurement-master"), Permission("catalog.manage")] public async Task<object> AddMaster(UpsertMeasurementMasterRequest r, CancellationToken ct) => new { id = await catalog.SaveMeasurementMasterAsync(null, r, ct) };
    [HttpPut("catalog/measurement-master/{id:guid}"), Permission("catalog.manage")] public async Task<object> UpdMaster(Guid id, UpsertMeasurementMasterRequest r, CancellationToken ct) => new { id = await catalog.SaveMeasurementMasterAsync(id, r, ct) };

    // Fabric & stock
    [HttpGet("fabric/types"), Permission("fabric.view", "catalog.view", "rules.view")] public Task<List<FabricType>> FabricTypes(CancellationToken ct) => catalog.FabricTypesAsync(ct);
    [HttpGet("fabric/stock"), Permission("fabric.view")] public Task<List<FabricVariant>> Stock(CancellationToken ct) => admin.StockAsync(ct);
    [HttpPost("fabric/variants"), Permission("fabric.manage")] public async Task<object> AddFabric(UpsertFabricVariantRequest r, CancellationToken ct) => new { id = await catalog.SaveFabricVariantAsync(null, r, user.RequireUserId(), ct) };
    [HttpPut("fabric/variants/{id:guid}"), Permission("fabric.manage")] public async Task<object> UpdFabric(Guid id, UpsertFabricVariantRequest r, CancellationToken ct) => new { id = await catalog.SaveFabricVariantAsync(id, r, user.RequireUserId(), ct) };
    [HttpPost("fabric/variants/{id:guid}/stock"), Permission("fabric.manage")] public async Task<IActionResult> Adjust(Guid id, StockRequest r, CancellationToken ct) { await catalog.AdjustStockAsync(id, r.Type, r.Meters, r.Note, user.RequireUserId(), ct); return NoContent(); }
    [HttpGet("fabric/variants/{id:guid}/history"), Permission("fabric.view")] public Task<List<StockTransaction>> StockHistory(Guid id, CancellationToken ct) => admin.StockHistoryAsync(id, ct);
    public record StockRequest(StockTransactionType Type, decimal Meters, string? Note);

    // Consumption rules
    [HttpGet("rules"), Permission("rules.view")] public Task<List<ConsumptionRule>> Rules([FromQuery] Guid? garmentId, CancellationToken ct) => calc.RulesAsync(garmentId, ct);
    [HttpPost("rules"), Permission("rules.manage")] public async Task<object> AddRule(UpsertRuleRequest r, CancellationToken ct) => new { id = await calc.SaveRuleAsync(null, r, ct) };
    [HttpPut("rules/{id:guid}"), Permission("rules.manage")] public async Task<object> UpdRule(Guid id, UpsertRuleRequest r, CancellationToken ct) => new { id = await calc.SaveRuleAsync(id, r, ct) };
    [HttpPost("rules/test"), Permission("rules.view")] public Task<EstimateResult> TestRule(EstimateRequest r, CancellationToken ct) => calc.EstimateAsync(r, false, null, ct);
}

public record ResetPasswordRequest(string NewPassword);

/// <summary>Customer records. Reads need customers.view; changes need customers.manage; exports need customers.export.</summary>
[Route("api/v1/admin/customers"), Authorize(Roles = "Admin,OrderManager,Supervisor,InventoryStaff,ProductionTailor,QualityChecker")]
public class CustomersAdminController(CustomerManagementService svc) : ApiBase
{
    [HttpGet, Permission("customers.view")] public Task<CustomerList> List([FromQuery] string? q, string? segment, Guid? areaId, string? sort, int page = 1, int pageSize = 15, CancellationToken ct = default) => svc.ListAsync(new(q, segment, areaId, sort, page, pageSize), ct);
    [HttpGet("counts"), Permission("customers.view")] public Task<SegmentCounts> Counts(CancellationToken ct) => svc.CountsAsync(ct);
    [HttpGet("{id:guid}"), Permission("customers.view")] public Task<CustomerDetail> Detail(Guid id, CancellationToken ct) => svc.DetailAsync(id, ct);
    [HttpPut("{id:guid}"), Permission("customers.manage")] public async Task<IActionResult> Update(Guid id, UpdateCustomerAccountRequest r, CancellationToken ct) { await svc.UpdateAsync(id, r, ct); return NoContent(); }
    [HttpPost("{id:guid}/active"), Permission("customers.manage")] public async Task<IActionResult> SetActive(Guid id, SetCustomerActiveRequest r, CancellationToken ct) { await svc.SetActiveAsync(id, r, ct); return NoContent(); }
    [HttpPost("{id:guid}/sign-out"), Permission("customers.manage")] public async Task<IActionResult> SignOut(Guid id, CancellationToken ct) { await svc.SignOutAsync(id, ct); return NoContent(); }
    [HttpPost("{id:guid}/notes"), Permission("customers.manage")] public Task<CustomerNoteDto> AddNote(Guid id, AddNoteRequest r, CancellationToken ct) => svc.AddNoteAsync(id, r, ct);
    [HttpDelete("{id:guid}/notes/{noteId:guid}"), Permission("customers.manage")] public async Task<IActionResult> DeleteNote(Guid id, Guid noteId, CancellationToken ct) { await svc.DeleteNoteAsync(id, noteId, ct); return NoContent(); }
    [HttpGet("export"), Permission("customers.export"), EnableRateLimiting("uploads")] public async Task<IActionResult> ExportList([FromQuery] string? q, string? segment, Guid? areaId, string? sort, CancellationToken ct) { var (n, b) = await svc.ExportListAsync(new(q, segment, areaId, sort), ct); return File(b, "text/csv; charset=utf-8", n); }
    [HttpGet("{id:guid}/export"), Permission("customers.export"), EnableRateLimiting("uploads")] public async Task<IActionResult> ExportOne(Guid id, CancellationToken ct) { var (n, b) = await svc.ExportOneAsync(id, ct); return File(b, "application/json", n); }
}

/// <summary>The order board and workspace for staff.</summary>
[Route("api/v1/admin/orders"), Authorize(Roles = "Admin,OrderManager,Supervisor,InventoryStaff,ProductionTailor,QualityChecker")]
public class OrdersAdminController(OrderManagementService svc) : ApiBase
{
    [HttpGet, Permission("orders.view")] public Task<BoardList> List([FromQuery] string? q, string? stage, string? status, string? from, string? to, string? fulfilment, string? fabric, string? payment, string? flag, Guid? customerId, string? sort, int page = 1, int pageSize = 15, CancellationToken ct = default)
        => svc.ListAsync(new(q, stage, status, from, to, fulfilment, fabric, payment, flag, customerId, sort, page, pageSize), ct);
    [HttpGet("counts"), Permission("orders.view")] public Task<BoardCounts> Counts(CancellationToken ct) => svc.CountsAsync(ct);
    [HttpGet("{id:guid}/overview"), Permission("orders.view")] public Task<OrderOverview> Overview(Guid id, CancellationToken ct) => svc.OverviewAsync(id, ct);
    [HttpGet("{id:guid}/activity"), Permission("orders.view")] public Task<List<OrderEvent>> Activity(Guid id, CancellationToken ct) => svc.ActivityAsync(id, ct);
    [HttpPost("{id:guid}/notes"), Permission("orders.notes")] public Task<OrderNoteDto> AddNote(Guid id, AddNoteRequest r, CancellationToken ct) => svc.AddNoteAsync(id, r, ct);
    [HttpDelete("{id:guid}/notes/{noteId:guid}"), Permission("orders.notes")] public async Task<IActionResult> DeleteNote(Guid id, Guid noteId, CancellationToken ct) { await svc.DeleteNoteAsync(id, noteId, ct); return NoContent(); }
    [HttpPut("{id:guid}/due-date"), Permission("orders.status")] public async Task<IActionResult> DueDate(Guid id, SetDueDateRequest r, CancellationToken ct) { await svc.SetDueDateAsync(id, r, ct); return NoContent(); }
    [HttpPut("{id:guid}/rush"), Permission("orders.status")] public async Task<IActionResult> Rush(Guid id, SetRushRequest r, CancellationToken ct) { await svc.SetRushAsync(id, r, ct); return NoContent(); }
    [HttpGet("export"), Permission("orders.export"), EnableRateLimiting("uploads")] public async Task<IActionResult> Export([FromQuery] string? q, string? stage, string? status, string? from, string? to, string? fulfilment, string? fabric, string? payment, string? flag, Guid? customerId, string? sort, CancellationToken ct)
    { var (n, b) = await svc.ExportAsync(new(q, stage, status, from, to, fulfilment, fabric, payment, flag, customerId, sort), ct); return File(b, "text/csv; charset=utf-8", n); }
}

/// <summary>Fabric brands and wear categories.</summary>
[Route("api/v1/admin/fabric"), Authorize(Roles = "Admin,OrderManager,Supervisor,InventoryStaff,ProductionTailor,QualityChecker")]
public class FabricMastersController(FabricMasterService svc) : ApiBase
{
    [HttpGet("brands"), Permission("fabric.view")] public Task<List<FabricBrandDto>> Brands(CancellationToken ct) => svc.BrandsAsync(ct);
    [HttpPost("brands"), Permission("fabric.manage")] public async Task<object> AddBrand(UpsertFabricBrandRequest r, CancellationToken ct) => new { id = await svc.SaveBrandAsync(null, r, ct) };
    [HttpPut("brands/{id:guid}"), Permission("fabric.manage")] public async Task<object> UpdateBrand(Guid id, UpsertFabricBrandRequest r, CancellationToken ct) => new { id = await svc.SaveBrandAsync(id, r, ct) };
    [HttpGet("categories"), Permission("fabric.view")] public Task<List<FabricCategoryDto>> Categories(CancellationToken ct) => svc.CategoriesAsync(ct);
    [HttpPost("categories"), Permission("fabric.manage")] public async Task<object> AddCategory(UpsertFabricCategoryRequest r, CancellationToken ct) => new { id = await svc.SaveCategoryAsync(null, r, ct) };
    [HttpPut("categories/{id:guid}"), Permission("fabric.manage")] public async Task<object> UpdateCategory(Guid id, UpsertFabricCategoryRequest r, CancellationToken ct) => new { id = await svc.SaveCategoryAsync(id, r, ct) };
    [HttpGet("garments"), Permission("fabric.view")] public Task<List<GarmentLite>> Garments(CancellationToken ct) => svc.GarmentsAsync(ct);
}

/// <summary>The delivery person's app. Everything is scoped to the caller's own parcels.</summary>
[Route("api/v1/delivery"), Authorize(Roles = nameof(UserRole.DeliveryAgent))]
public class DeliveryAgentController(DeliveryService svc) : ApiBase
{
    [HttpGet("tasks")] public Task<List<DeliveryTaskDto>> Tasks([FromQuery] bool history, CancellationToken ct) => svc.MyTasksAsync(history, ct);
    [HttpGet("tasks/{id:guid}")] public Task<DeliveryTaskDto> Task_(Guid id, CancellationToken ct) => svc.MyTaskAsync(id, ct);
    [HttpPost("tasks/{id:guid}/start"), Idempotent] public Task<DeliveryTaskDto> Start(Guid id, CancellationToken ct) => svc.StartAsync(id, ct);
    [HttpPost("tasks/{id:guid}/deliver"), EnableRateLimiting("payments")] public Task<DeliveryTaskDto> Deliver(Guid id, DeliverRequest r, CancellationToken ct) => svc.DeliverAsync(id, r, ct);
    [HttpPost("tasks/{id:guid}/fail"), Idempotent] public Task<DeliveryTaskDto> Fail(Guid id, ReasonRequest r, CancellationToken ct) => svc.FailAsync(id, r, ct);
}

[Route("api/v1/admin/deliveries"), Authorize(Roles = "Admin,OrderManager,Supervisor,InventoryStaff,ProductionTailor,QualityChecker")]
public class DeliveriesAdminController(DeliveryService svc, IPermissionService perms, ICurrentUser user) : ApiBase
{
    [HttpGet, Permission("deliveries.view")]
    public async Task<DeliveryBoard> Board(CancellationToken ct) =>
        await svc.BoardAsync(user.Role is { } r && (await perms.ForRoleAsync(r, ct)).Contains("deliveries.assign"), ct);
    [HttpGet("agents"), Permission("deliveries.assign")] public Task<List<DeliveryAgentDto>> Agents(CancellationToken ct) => svc.AgentsAsync(ct);
    [HttpPost("assign"), Permission("deliveries.assign")] public async Task<object> Assign(AssignDeliveryRequest r, CancellationToken ct) => new { id = await svc.AssignAsync(r, ct) };
    [HttpPost("{id:guid}/cancel"), Permission("deliveries.assign")] public async Task<IActionResult> Cancel(Guid id, ReasonRequest r, CancellationToken ct) { await svc.CancelAsync(id, r, ct); return NoContent(); }
}
