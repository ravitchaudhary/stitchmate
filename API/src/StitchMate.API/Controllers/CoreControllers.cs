using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StitchMate.API.Infrastructure;
using StitchMate.Application.Features;
using StitchMate.Domain.Common;

namespace StitchMate.API.Controllers;

[ApiController]
public abstract class ApiBase : ControllerBase { }

[Route("api/v1/auth"), EnableRateLimiting("auth")]
public class AuthController(AuthService auth) : ApiBase
{
    [HttpPost("register")] public Task<AuthResponse> Register(RegisterRequest r, CancellationToken ct) => auth.RegisterCustomerAsync(r, ct);
    /// <summary>Customer app login.</summary>
    [HttpPost("login")] public Task<AuthResponse> Login(LoginRequest r, CancellationToken ct) => auth.LoginAsync(r, false, ct);
    /// <summary>Staff login (Admin web app and Assistant Tailor app).</summary>
    [HttpPost("staff/login")] public Task<AuthResponse> StaffLogin(LoginRequest r, CancellationToken ct) => auth.LoginAsync(r, true, ct);
    [HttpPost("refresh-token")] public Task<AuthResponse> Refresh(RefreshRequest r, CancellationToken ct) => auth.RefreshAsync(r.RefreshToken, ct);
    /// <summary>Mails a new verification code to the signed-in customer.</summary>
    [HttpPost("email/send-code"), Authorize] public async Task<IActionResult> SendCode(CancellationToken ct) { await auth.SendVerificationCodeAsync(ct); return NoContent(); }
    [HttpPost("email/verify"), Authorize] public async Task<IActionResult> VerifyEmail(CodeRequest r, CancellationToken ct) { await auth.VerifyEmailAsync(r.Code, ct); return NoContent(); }
    [HttpPost("forgot-password")] public async Task<IActionResult> Forgot(ForgotPasswordRequest r, CancellationToken ct) { await auth.ForgotPasswordAsync(r.Email, ct); return NoContent(); }
    [HttpPost("forgot-password/verify")] public async Task<IActionResult> VerifyReset(VerifyResetCodeRequest r, CancellationToken ct) { await auth.VerifyResetCodeAsync(r, ct); return NoContent(); }
    [HttpPost("reset-password")] public async Task<IActionResult> Reset(ResetPasswordWithCodeRequest r, CancellationToken ct) { await auth.ResetPasswordAsync(r, ct); return NoContent(); }
    [HttpPost("logout")] public async Task<IActionResult> Logout(RefreshRequest r, CancellationToken ct) { await auth.LogoutAsync(r.RefreshToken, ct); return NoContent(); }
}

[Route("api/v1/customers"), Authorize(Roles = Roles.Customer)]
public class CustomersController(CustomerService svc) : ApiBase
{
    [HttpGet("me")] public Task<CustomerMeDto> Me(CancellationToken ct) => svc.GetAsync(ct);
    [HttpPut("me")] public Task<CustomerMeDto> Update(UpdateCustomerRequest r, CancellationToken ct) => svc.UpdateAsync(r, ct);
    [HttpGet("addresses")] public Task<List<AddressDto>> Addresses(CancellationToken ct) => svc.AddressesAsync(ct);
    [HttpPost("addresses")] public Task<AddressDto> AddAddress(UpsertAddressRequest r, CancellationToken ct) => svc.SaveAddressAsync(null, r, ct);
    [HttpPut("addresses/{id:guid}")] public Task<AddressDto> UpdateAddress(Guid id, UpsertAddressRequest r, CancellationToken ct) => svc.SaveAddressAsync(id, r, ct);
    [HttpDelete("addresses/{id:guid}")] public async Task<IActionResult> DeleteAddress(Guid id, CancellationToken ct) { await svc.DeleteAddressAsync(id, ct); return NoContent(); }
}

[Route("api/v1/measurement-profiles"), Authorize(Roles = Roles.Customer)]
public class MeasurementProfilesController(CustomerService svc) : ApiBase
{
    [HttpGet] public Task<List<ProfileDto>> List(CancellationToken ct) => svc.ProfilesAsync(ct);
    [HttpPost] public Task<ProfileDto> Create(UpsertProfileRequest r, CancellationToken ct) => svc.SaveProfileAsync(null, r, ct);
    [HttpPut("{id:guid}")] public Task<ProfileDto> Update(Guid id, UpsertProfileRequest r, CancellationToken ct) => svc.SaveProfileAsync(id, r, ct);
}

[Route("api/v1/catalog"), Authorize]
public class CatalogController(CatalogService svc) : ApiBase
{
    [HttpGet("categories")] public Task<List<CategoryDto>> Categories([FromQuery] Gender? gender, CancellationToken ct) => svc.CategoriesAsync(gender, ct);
    [HttpGet("subcategories")] public Task<List<SubCategoryDto>> SubCategories([FromQuery] Gender? gender, Guid? categoryId, CancellationToken ct) => svc.SubCategoriesAsync(gender, categoryId, false, ct);
    [HttpGet("garments")] public Task<List<GarmentDto>> Garments([FromQuery] Gender? gender, Guid? categoryId, string? q, Guid? subCategoryId, CancellationToken ct) => svc.GarmentsAsync(gender, categoryId, q, false, ct, subCategoryId);
    /// <summary>Active country / state / district / city choices for the address form.</summary>
    [HttpGet("locations/{kind}")] public Task<List<LocationDto>> Locations(string kind, Guid? parentId, [FromServices] LocationService locations, CancellationToken ct) => locations.ListAsync(kind, parentId, false, ct);
    [HttpGet("garments/{id:guid}")] public Task<GarmentDetailDto> Garment(Guid id, CancellationToken ct) => svc.GarmentDetailAsync(id, ct);
    [HttpGet("garments/{id:guid}/measurements")] public Task<List<MeasurementFieldDto>> Measurements(Guid id, CancellationToken ct) => svc.MeasurementFieldsAsync(id, ct);
    [HttpGet("fabrics")] public Task<List<FabricVariantDto>> Fabrics([FromQuery] string? q, [FromQuery] Guid? brandId, [FromQuery] Guid? categoryId, CancellationToken ct) => svc.FabricsAsync(q, ct, brandId, categoryId);
    /// <summary>Brand and category choices for the fabric picker; the category suited to the garment is suggested.</summary>
    [HttpGet("fabric-filters")] public Task<FabricFilters> FabricFilters([FromQuery] Guid? garmentId, [FromServices] FabricMasterService masters, CancellationToken ct) => masters.FiltersAsync(garmentId, ct);
}

/// <summary>The banners to show the signed-in user (customer, tailor, delivery or admin-panel staff) right now.</summary>
[Route("api/v1/banners"), Authorize]
public class BannersController(BannerService svc) : ApiBase
{
    [HttpGet("active")] public Task<List<ActiveBannerDto>> Active(CancellationToken ct) => svc.ActiveAsync(ct);
}

[Route("api/v1/measurements"), Authorize]
public class MeasurementsController(MeasurementService svc) : ApiBase
{
    [HttpPost("submit"), Authorize(Roles = Roles.Customer)] public Task<MeasurementVersionDto> Submit(SubmitMeasurementRequest r, CancellationToken ct) => svc.SubmitAsync(r, ct);
    [HttpGet("profile/{profileId:guid}"), Authorize(Roles = Roles.Customer)] public Task<List<MeasurementVersionDto>> ForProfile(Guid profileId, CancellationToken ct) => svc.MySetsAsync(profileId, ct);
    [HttpGet("{versionId:guid}/summary")] public Task<MeasurementVersionDto> Summary(Guid versionId, CancellationToken ct) => svc.GetVersionAsync(versionId, ct);
    [HttpGet("sets/{setId:guid}/history")] public Task<List<MeasurementVersionDto>> History(Guid setId, CancellationToken ct) => svc.HistoryAsync(setId, ct);
}

[Route("api/v1/calculations"), Authorize]
public class CalculationsController(CalculationService svc) : ApiBase
{
    /// <summary>Customer calls are always provisional (unverified inputs are labelled as such).</summary>
    [HttpPost("estimate")] public Task<EstimateResult> Estimate(EstimateRequest r, CancellationToken ct) => svc.EstimateAsync(r, false, null, ct);
}

[Route("api/v1/orders"), Authorize]
public class OrdersController(OrderService svc, VisitService visits) : ApiBase
{
    [HttpPost, Authorize(Roles = Roles.Customer)] public Task<OrderDetailDto> Create(CreateOrderRequest r, CancellationToken ct) => svc.CreateAsync(r, ct);
    [HttpGet("mine"), Authorize(Roles = Roles.Customer)] public Task<List<OrderSummaryDto>> Mine(CancellationToken ct) => svc.MyOrdersAsync(ct);
    [HttpGet, Permission("orders.view")] public Task<PagedResult> Search([FromQuery] OrderStatus? status, string? q, int page = 1, int pageSize = 20, CancellationToken ct = default) => Wrap(svc.SearchAsync(status, q, page, pageSize, ct));
    [HttpGet("{id:guid}")] public Task<OrderDetailDto> Get(Guid id, CancellationToken ct) => svc.DetailAsync(id, ct);
    /// <summary>Doorstep delivery progress for the customer's own order, including the code to give the delivery person.</summary>
    [HttpGet("{id:guid}/delivery"), Authorize(Roles = Roles.Customer)] public Task<CustomerDeliveryDto?> Delivery(Guid id, [FromServices] DeliveryService delivery, CancellationToken ct) => delivery.ForCustomerAsync(id, ct);
    [HttpGet("{id:guid}/tracking")] public Task<OrderDetailDto> Tracking(Guid id, CancellationToken ct) => svc.DetailAsync(id, ct);
    [HttpGet("{id:guid}/payments")] public Task<List<PaymentDto>> Payments(Guid id, CancellationToken ct) => svc.PaymentsAsync(id, ct);
    [HttpGet("{id:guid}/handovers")] public Task<List<HandoverReceiptDto>> Handovers(Guid id, CancellationToken ct) => visits.HandoversForOrderAsync(id, ct);

    [HttpPost("{id:guid}/pay"), Permission("orders.payment")] public Task<OrderDetailDto> Pay(Guid id, PayRequest r, CancellationToken ct) => svc.PayAsync(id, r, ct);
    [HttpPost("{id:guid}/cancel"), Permission("orders.cancel", "role:Customer")] public Task<OrderDetailDto> Cancel(Guid id, ReasonRequest r, CancellationToken ct) => svc.CancelAsync(id, r.Reason, ct);
    [HttpPost("{id:guid}/status"), Permission("orders.status")] public Task<OrderDetailDto> SetStatus(Guid id, SetStatusRequest r, CancellationToken ct) => svc.SetStatusAsync(id, r, ct);
    [HttpPost("{id:guid}/verification-exception"), Permission("orders.override")]
    public async Task<IActionResult> Exception(Guid id, ReasonRequest r, CancellationToken ct) { await svc.ApproveExceptionAsync(id, r.Reason, ct); return NoContent(); }

    public record PagedResult(IReadOnlyList<OrderSummaryDto> Items, int Total, int Page, int PageSize);
    private static async Task<PagedResult> Wrap(Task<StitchMate.Application.Common.PagedResult<OrderSummaryDto>> t) { var r = await t; return new PagedResult(r.Items, r.Total, r.Page, r.PageSize); }
}

[Route("api/v1/fabric-handovers"), Authorize]
public class FabricHandoversController(VisitService svc) : ApiBase
{
    [HttpGet("{id:guid}/receipt")] public Task<HandoverReceiptDto> Receipt(Guid id, CancellationToken ct) => svc.ReceiptAsync(id, ct);
    [HttpPost("{id:guid}/acknowledge"), Authorize(Roles = "Customer,AssistantTailor"), Idempotent]
    public async Task<IActionResult> Ack(Guid id, HandoverAckRequest r, CancellationToken ct) { await svc.AcknowledgeHandoverAsync(id, r, ct); return NoContent(); }
    [HttpPost("{id:guid}/otp"), Authorize(Roles = Roles.Field)]
    public async Task<IActionResult> Otp(Guid id, CancellationToken ct) { await svc.RequestHandoverOtpAsync(id, ct); return NoContent(); }
    [HttpPost("{id:guid}/inspect"), Permission("fabric.manage")]
    public async Task<IActionResult> Inspect(Guid id, List<InspectItem> items, CancellationToken ct) { await svc.InspectAsync(id, items, ct); return NoContent(); }
}
