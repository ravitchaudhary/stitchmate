using StitchMate.Domain.Common;

namespace StitchMate.Domain.Entities;

public class AppUser : BaseEntity
{
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? LastLoginUtc { get; set; }
    public bool PushEnabled { get; set; } = true;
    public bool SmsEnabled { get; set; } = true;
    /// <summary>True once the customer has entered the code mailed to this address. Accounts that existed before verification was added are treated as verified.</summary>
    public bool EmailVerified { get; set; }
    public CustomerProfile? CustomerProfile { get; set; }
    public StaffProfile? StaffProfile { get; set; }
}

/// <summary>A one-time code mailed to a user, for verifying their email address or resetting a forgotten password. Only a hash of the code is kept.</summary>
public class EmailOtp : BaseEntity
{
    public Guid UserId { get; set; }
    /// <summary>"VerifyEmail" or "ResetPassword".</summary>
    public string Purpose { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime? UsedAtUtc { get; set; }
}

public class RefreshToken : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string? ReplacedByTokenHash { get; set; }
    public bool IsActive => RevokedAtUtc == null && ExpiresAtUtc > DateTime.UtcNow;
}

public class StaffProfile : BaseEntity
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public string EmployeeCode { get; set; } = "";
    public string? ServiceArea { get; set; }
    public int MaxDailyVisits { get; set; } = 8;
    public bool IsAvailable { get; set; } = true;
}

public class AuditLog : BaseEntity
{
    public Guid? UserId { get; set; }
    public string? UserRole { get; set; }
    public string Action { get; set; } = "";
    public string EntityName { get; set; } = "";
    public string? EntityId { get; set; }
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? Reason { get; set; }
    public string? CorrelationId { get; set; }
    public string? IpAddress { get; set; }
    /// <summary>Keyed hash of the entry. If someone edits a row directly in the database, the hash no longer matches.</summary>
    public string? Seal { get; set; }
}

public class SystemSetting : BaseEntity
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public class DeviceToken : BaseEntity
{
    public Guid UserId { get; set; }
    public string Token { get; set; } = "";
    public string Platform { get; set; } = "";
    public string App { get; set; } = "";
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>In-app inbox entry. Always created, regardless of push/SMS delivery.</summary>
public class UserNotification : BaseEntity
{
    public Guid UserId { get; set; }
    public NotificationType Type { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? DataJson { get; set; }
    public DateTime? ReadAtUtc { get; set; }
    /// <summary>Which template produced it (null for ad-hoc messages).</summary>
    public string? TemplateKey { get; set; }
    /// <summary>Channels it actually went out on, e.g. "inapp,push,sms". Null until delivery has been attempted.</summary>
    public string? Channels { get; set; }
}

/// <summary>Remembers the outcome of a mutating request so a retried (offline-queued) request is applied exactly once.</summary>
public class IdempotencyRecord : BaseEntity
{
    public Guid UserId { get; set; }
    public string Key { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>SHA-256 of the request body, so a key reused with different content is rejected rather than replaying an unrelated result.</summary>
    public string RequestHash { get; set; } = "";
    public int StatusCode { get; set; }
    public string? ResponseJson { get; set; }
}

/// <summary>An admin's customised wording for one notification. No row = the catalogue default is used.</summary>
public class NotificationTemplate : BaseEntity
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>When false, this notification is not sent at all.</summary>
    public bool IsEnabled { get; set; } = true;
    public bool SmsEnabled { get; set; } = true;
}

/// <summary>An admin change to what a role may do, relative to the built-in default. Only differences from the default are stored.</summary>
public class RolePermission
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public UserRole Role { get; set; }
    public string Permission { get; set; } = "";
    public bool Granted { get; set; }
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? ChangedByUserId { get; set; }
}
