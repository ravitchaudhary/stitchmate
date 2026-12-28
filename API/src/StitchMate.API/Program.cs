using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using StitchMate.API.Infrastructure;
using StitchMate.Application.Common;
using StitchMate.Application.Features;
using StitchMate.Infrastructure;
using StitchMate.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
// Real secrets for this machine (database password, keys): a git-ignored file, so they never reach the repository.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
var cfg = builder.Configuration;

var jwtKey = cfg["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
    throw new InvalidOperationException("Jwt:Key must be configured (min 32 chars). Use user-secrets or an environment variable.");

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(cfg);

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    // A disabled or deleted account stops working at once, not when its access token expires.
    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            if (!Guid.TryParse(ctx.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id)) return;
            var live = await ctx.HttpContext.RequestServices.GetRequiredService<IPermissionService>().LiveUserAsync(id, ctx.HttpContext.RequestAborted);
            if (live is not { Active: true }) ctx.Fail("This account is disabled.");
        }
    };
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = cfg["Jwt:Issuer"], ValidateAudience = true, ValidAudience = cfg["Jwt:Audience"],
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30), RoleClaimType = System.Security.Claims.ClaimTypes.Role
    };
});
builder.Services.AddAuthorization();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, PermissionHandler>();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("uploads", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
    // Payment callbacks are protected by an HMAC signature, so this limit only guards against floods (and tolerates carrier NAT).
    o.AddPolicy("payments", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

var origins = cfg.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("X-Correlation-Id")));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "StitchMate API", Version = "v1" });
    c.CustomSchemaIds(t => t.FullName!.Replace("+", "."));
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { { new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }, Array.Empty<string>() } });
});
builder.Services.AddHealthChecks();

// Outside development the API refuses to start with test-only providers, unless this is switched on on purpose
// (Production:AllowDevelopmentProviders=true), e.g. to try a deployment before the payment and SMS accounts exist.
var allowDevProviders = cfg.GetValue("Production:AllowDevelopmentProviders", false);
var mockPayments = string.Equals(cfg["Payments:Provider"], "Mock", StringComparison.OrdinalIgnoreCase);
var logSms = string.Equals(cfg["Notifications:Sms:Provider"] ?? "Log", "Log", StringComparison.OrdinalIgnoreCase);
if (!builder.Environment.IsDevelopment() && !allowDevProviders)
{
    if (mockPayments) throw new InvalidOperationException("Payments:Provider=Mock is for development only. Configure Razorpay, or set Production:AllowDevelopmentProviders=true to run with fake payments for testing.");
    if (logSms) throw new InvalidOperationException("Notifications:Sms:Provider=Log is for development only (it writes OTPs to the log). Configure Msg91, or set Production:AllowDevelopmentProviders=true for testing.");
}

var app = builder.Build();

app.UseMiddleware<ErrorHandlingMiddleware>();
if (!app.Environment.IsDevelopment()) { app.UseHsts(); app.UseHttpsRedirection(); }
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseSwagger();
// Relative address, so Swagger also works when the API is hosted in a sub-folder (https://host/api/swagger).
app.UseSwaggerUI(c => c.SwaggerEndpoint("v1/swagger.json", "StitchMate API v1"));
if (!app.Environment.IsDevelopment() && allowDevProviders && (mockPayments || logSms))
    app.Logger.LogWarning("Production:AllowDevelopmentProviders is on: payments are {Payments} and SMS is {Sms}. Do not take real orders like this.", mockPayments ? "FAKE (mock gateway)" : "real", logSms ? "NOT sent (log only)" : "real");
// Development only: lets tests read the code that would have been emailed (the Log email provider keeps the last mail per address).
if (app.Environment.IsDevelopment())
    app.MapGet("/api/v1/dev/last-email", (string to) => StitchMate.Infrastructure.Services.DevMailbox.Get(to) is { } m ? Results.Ok(new { m.Subject, m.Body, m.AtUtc }) : Results.NotFound());
app.MapControllers();
app.MapHealthChecks("/health");

// Schema updates are applied on start-up (Database:AutoMigrate, on by default). Demo accounts and sample data are created only
// when Seed:Enabled is true AND the database has no users at all; leave it off against a production database.
if (cfg.GetValue("Database:AutoMigrate", true) || cfg.GetValue("Seed:Enabled", false))
    await DbSeeder.SeedAsync(app.Services.CreateScope().ServiceProvider, cfg.GetValue("Seed:Enabled", false));

app.Run();
