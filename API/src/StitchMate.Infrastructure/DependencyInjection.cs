using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StitchMate.Application.Common;
using StitchMate.Application.Features;
using StitchMate.Infrastructure.Persistence;
using StitchMate.Infrastructure.Services;

namespace StitchMate.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, IConfiguration cfg)
    {
        s.AddDbContext<AppDbContext>(o => o.UseSqlServer(cfg.GetConnectionString("DefaultConnection")));
        s.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        s.Configure<JwtOptions>(cfg.GetSection("Jwt"));
        s.AddSingleton<ITokenService, TokenService>();
        s.Configure<AuditOptions>(cfg.GetSection("Audit"));
        s.AddSingleton<IAuditSealer, AuditSealer>();
        s.AddSingleton<ISettings, DbSettings>();
        s.AddSingleton<INotificationTemplates, DbNotificationTemplates>();
        s.AddSingleton<IPermissionService, DbPermissionService>();
        s.AddSingleton<IDeliveryCode, DeliveryCode>();
        s.AddSingleton<IPasswordHasher, PasswordHasher>();
        s.Configure<PushOptions>(cfg.GetSection("Notifications:Push"));
        s.Configure<SmsOptions>(cfg.GetSection("Notifications:Sms"));
        var push = cfg.GetSection("Notifications:Push").Get<PushOptions>() ?? new PushOptions();
        var sms = cfg.GetSection("Notifications:Sms").Get<SmsOptions>() ?? new SmsOptions();
        if (push.Provider.Equals("Expo", StringComparison.OrdinalIgnoreCase))
            s.AddHttpClient<IPushSender, ExpoPushSender>(c => { c.BaseAddress = new Uri("https://exp.host/--/api/v2/"); c.Timeout = TimeSpan.FromSeconds(20); c.DefaultRequestHeaders.Accept.ParseAdd("application/json"); });
        else s.AddSingleton<IPushSender, NoopPushSender>();
        if (sms.Provider.Equals("Msg91", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(sms.Msg91.AuthKey)) throw new InvalidOperationException("Notifications:Sms:Msg91:AuthKey is required for the Msg91 provider.");
            s.AddHttpClient<ISmsSender, Msg91SmsSender>(c => { c.BaseAddress = new Uri("https://control.msg91.com/"); c.Timeout = TimeSpan.FromSeconds(20); });
        }
        else s.AddSingleton<ISmsSender, LogSmsSender>();
        s.AddSingleton<ISecretProtector, AesSecretProtector>();
        s.AddSingleton<IEmailSender, DbEmailSender>();
        var st = cfg.GetSection("Storage").Get<StorageOptions>() ?? new StorageOptions();
        s.Configure<StorageOptions>(cfg.GetSection("Storage"));
        if (st.Provider.Equals("AzureBlob", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(st.ConnectionString) && string.IsNullOrWhiteSpace(st.AccountUrl)) throw new InvalidOperationException("Storage:ConnectionString or Storage:AccountUrl is required for the AzureBlob provider.");
            s.AddSingleton<IBlobStorage, AzureBlobStorage>();
        }
        else s.AddSingleton<IBlobStorage, LocalFileStorage>();
        s.AddSingleton<IUrlSigner, HmacUrlSigner>();
        s.AddHostedService<AttachmentCleanup>();
        s.AddSingleton<NotificationQueue>();
        s.AddScoped<INotificationSender, QueuedNotificationSender>();
        s.AddHostedService<NotificationDispatcher>();

        var pay = cfg.GetSection("Payments").Get<PaymentOptions>() ?? new PaymentOptions();
        s.Configure<PaymentOptions>(cfg.GetSection("Payments"));
        if (pay.Provider.Equals("Razorpay", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(pay.KeyId) || string.IsNullOrWhiteSpace(pay.KeySecret) || string.IsNullOrWhiteSpace(pay.WebhookSecret))
                throw new InvalidOperationException("Payments:KeyId, KeySecret and WebhookSecret are required for the Razorpay provider.");
            s.AddHttpClient<IPaymentGateway, RazorpayGateway>(c => { c.BaseAddress = new Uri("https://api.razorpay.com/v1/"); c.Timeout = TimeSpan.FromSeconds(20); });
        }
        else s.AddSingleton<MockGateway>().AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<MockGateway>());
        return s;
    }
}
