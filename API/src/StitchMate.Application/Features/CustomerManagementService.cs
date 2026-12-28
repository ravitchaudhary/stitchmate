using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record CustomerQuery(string? Q, string? Segment, Guid? AreaId, string? Sort, int Page = 1, int PageSize = 15);
public record CustomerListRow(Guid Id, Guid UserId, string FullName, string Email, string Phone, int Orders, int OpenOrders, decimal? LifetimeValue, DateTime? LastOrderAtUtc, DateTime JoinedAtUtc, DateTime? LastLoginUtc, bool IsActive, string? Area, List<string> Tags);
public record CustomerList(IReadOnlyList<CustomerListRow> Items, int Total, int Page, int PageSize);
public record SegmentCounts(int All, int Active, int Disabled, int New30, int Repeat, int WithOpenOrders, int NoOrders, int Lapsed);
public record CustomerAddressDto(Guid Id, string Label, string Line1, string? Line2, string City, string State, string PostalCode, string? Area, bool IsDefault);
public record CustomerMeasurementProfileDto(Guid Id, string Name, string? Relationship, string Gender, int Garments, string? LatestStatus, DateTime? LatestAtUtc);
public record CustomerNoteDto(Guid Id, string Text, string Author, DateTime CreatedAtUtc, bool Mine);
public record CustomerOrderDto(Guid Id, string OrderNumber, string Status, int Items, decimal? Total, decimal? Paid, DateTime CreatedAtUtc);
public record CustomerEvent(DateTime AtUtc, string Kind, string Text, string? By, string? Reason);
public record CustomerDetail(Guid Id, Guid UserId, string FullName, string Email, string Phone, string? Gender, bool IsActive, DateTime JoinedAtUtc, DateTime? LastLoginUtc, bool ConsentGiven, DateTime? ConsentAtUtc, bool PushEnabled, bool SmsEnabled,
    int Orders, int OpenOrders, int CancelledOrders, decimal? LifetimeValue, decimal? AverageOrder, decimal? Outstanding, DateTime? FirstOrderAtUtc, DateTime? LastOrderAtUtc, List<string> Tags,
    List<CustomerAddressDto> Addresses, List<CustomerMeasurementProfileDto> Profiles, List<CustomerOrderDto> RecentOrders, List<CustomerNoteDto> Notes, List<CustomerEvent> Events, bool CanManage, bool CanExport);
public record UpdateCustomerAccountRequest(string FullName, string Phone, string Email, string Reason);
public record SetCustomerActiveRequest(bool Active, string Reason);
public record AddNoteRequest(string Text);

/// <summary>
/// Customer records for the admin app: find, review, correct contact details, disable access, keep private staff notes and export data.
/// Personal data is sensitive, so opening a customer is itself recorded, every change needs a reason, and money is shown only to roles with the sales permission.
/// </summary>
public class CustomerManagementService(IAppDbContext db, ICurrentUser user, IPermissionService perms)
{
    private static readonly OrderStatus[] Closed = [OrderStatus.Draft, OrderStatus.Delivered, OrderStatus.Completed, OrderStatus.Cancelled];
    private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex PhoneRx = new(@"^\+?[0-9][0-9 ()\-]{6,18}$", RegexOptions.Compiled);

    private sealed class CRow
    {
        public Guid Id { get; set; } public Guid UserId { get; set; } public string Name { get; set; } = ""; public string Email { get; set; } = ""; public string Phone { get; set; } = "";
        public bool IsActive { get; set; } public DateTime Joined { get; set; } public DateTime? LastLogin { get; set; }
        public int Orders { get; set; } public int Open { get; set; } public decimal Value { get; set; } public DateTime? Last { get; set; } public Guid? AreaId { get; set; }
    }

    private async Task<HashSet<string>> MineAsync(CancellationToken ct)
    {
        var live = user.UserId is { } id ? await perms.LiveUserAsync(id, ct) : null;
        return live is { Active: true } l ? await perms.ForRoleAsync(l.Role, ct) : [];
    }
    private static async Task Need(HashSet<string> has, string perm) { await Task.CompletedTask; if (!has.Contains(perm)) throw AppException.Forbidden(); }

    private IQueryable<CRow> Base() => db.CustomerProfiles.AsNoTracking().Select(c => new CRow
    {
        Id = c.Id, UserId = c.UserId, Name = c.User!.FullName, Email = c.User.Email, Phone = c.User.Phone, IsActive = c.User.IsActive, Joined = c.CreatedAtUtc, LastLogin = c.User.LastLoginUtc,
        Orders = db.Orders.Count(o => o.CustomerProfileId == c.Id && o.Status != OrderStatus.Draft),
        Open = db.Orders.Count(o => o.CustomerProfileId == c.Id && !Closed.Contains(o.Status)),
        Value = db.Orders.Where(o => o.CustomerProfileId == c.Id && o.ConfirmedAtUtc != null && o.Status != OrderStatus.Cancelled).Sum(o => (decimal?)o.TotalAmount) ?? 0,
        Last = db.Orders.Where(o => o.CustomerProfileId == c.Id && o.Status != OrderStatus.Draft).Max(o => (DateTime?)o.CreatedAtUtc),
        AreaId = c.Addresses.OrderByDescending(a => a.IsDefault).Select(a => a.ServiceAreaId).FirstOrDefault(),
    });

    private static IQueryable<CRow> Segment(IQueryable<CRow> q, string? seg, DateTime now) => seg switch
    {
        "active" => q.Where(c => c.IsActive),
        "disabled" => q.Where(c => !c.IsActive),
        "new" => q.Where(c => c.Joined >= now.AddDays(-30)),
        "repeat" => q.Where(c => c.Orders >= 2),
        "open" => q.Where(c => c.Open > 0),
        "noorders" => q.Where(c => c.Orders == 0),
        "lapsed" => q.Where(c => c.Orders > 0 && c.Open == 0 && c.Last < now.AddDays(-90)),
        _ => q,
    };

    private static List<string> TagsOf(int orders, int open, DateTime joined, DateTime? last, bool active, DateTime now)
    {
        var t = new List<string>();
        if (!active) t.Add("Disabled");
        if (joined >= now.AddDays(-30)) t.Add("New");
        if (orders >= 2) t.Add("Repeat");
        if (open > 0) t.Add("Open order");
        if (orders > 0 && open == 0 && last < now.AddDays(-90)) t.Add("Lapsed");
        return t;
    }

    private IQueryable<CRow> Filter(CustomerQuery f, DateTime now)
    {
        var q = Segment(Base(), f.Segment, now);
        if (f.AreaId != null) q = q.Where(c => db.CustomerAddresses.Any(a => a.CustomerProfileId == c.Id && a.ServiceAreaId == f.AreaId));
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var s = f.Q.Trim();
            q = q.Where(c => c.Name.Contains(s) || c.Email.Contains(s) || c.Phone.Contains(s) || db.Orders.Any(o => o.CustomerProfileId == c.Id && o.OrderNumber.Contains(s)));
        }
        return q;
    }

    private static IQueryable<CRow> Sort(IQueryable<CRow> q, string? sort, bool finance) => sort switch
    {
        "name" => q.OrderBy(c => c.Name),
        "orders" => q.OrderByDescending(c => c.Orders).ThenBy(c => c.Name),
        "value" when finance => q.OrderByDescending(c => c.Value).ThenBy(c => c.Name),
        "last" => q.OrderByDescending(c => c.Last != null).ThenByDescending(c => c.Last).ThenBy(c => c.Name),
        _ => q.OrderByDescending(c => c.Joined),
    };

    public async Task<CustomerList> ListAsync(CustomerQuery f, CancellationToken ct)
    {
        var has = await MineAsync(ct); await Need(has, "customers.view");
        var finance = has.Contains("reports.finance");
        var page = Math.Max(1, f.Page); var size = Math.Clamp(f.PageSize, 5, 100); var now = DateTime.UtcNow;
        var q = Filter(f, now);
        var total = await q.CountAsync(ct);
        var rows = await Sort(q, f.Sort, finance).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var areas = await db.ServiceAreas.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var items = rows.Select(r => new CustomerListRow(r.Id, r.UserId, r.Name, r.Email, r.Phone, r.Orders, r.Open, finance ? r.Value : null, r.Last, r.Joined, r.LastLogin, r.IsActive,
            r.AreaId != null ? areas.GetValueOrDefault(r.AreaId.Value) : null, TagsOf(r.Orders, r.Open, r.Joined, r.Last, r.IsActive, now))).ToList();
        return new CustomerList(items, total, page, size);
    }

    public async Task<SegmentCounts> CountsAsync(CancellationToken ct)
    {
        await Need(await MineAsync(ct), "customers.view");
        var now = DateTime.UtcNow; var b = Base();
        return new SegmentCounts(await b.CountAsync(ct), await Segment(b, "active", now).CountAsync(ct), await Segment(b, "disabled", now).CountAsync(ct), await Segment(b, "new", now).CountAsync(ct),
            await Segment(b, "repeat", now).CountAsync(ct), await Segment(b, "open", now).CountAsync(ct), await Segment(b, "noorders", now).CountAsync(ct), await Segment(b, "lapsed", now).CountAsync(ct));
    }

    // ============================================================ detail
    public async Task<CustomerDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var has = await MineAsync(ct); await Need(has, "customers.view");
        var finance = has.Contains("reports.finance");
        var c = await db.CustomerProfiles.AsNoTracking().Include(x => x.User).Include(x => x.Addresses).Include(x => x.MeasurementProfiles).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Customer");
        var u = c.User!; var now = DateTime.UtcNow;

        // Opening a customer's personal data is itself recorded (once per 10 minutes per person, so it is a trail, not noise).
        var me = user.RequireUserId(); var since = now.AddMinutes(-10); var key = id.ToString();
        if (!await db.AuditLogs.AnyAsync(a => a.Action == "CustomerViewed" && a.UserId == me && a.EntityId == key && a.CreatedAtUtc >= since, ct))
        {
            db.AuditLogs.Add(new AuditLog { Action = "CustomerViewed", EntityName = nameof(CustomerProfile), EntityId = key });
            await db.SaveChangesAsync(ct);
        }

        var orders = await db.Orders.AsNoTracking().Where(o => o.CustomerProfileId == id && o.Status != OrderStatus.Draft).OrderByDescending(o => o.CreatedAtUtc)
            .Select(o => new { o.Id, o.OrderNumber, o.Status, o.TotalAmount, o.AmountPaid, o.CreatedAtUtc, o.ConfirmedAtUtc, Items = o.Items.Count }).ToListAsync(ct);
        var booked = orders.Where(o => o.ConfirmedAtUtc != null && o.Status != OrderStatus.Cancelled).ToList();
        var open = orders.Count(o => !Closed.Contains(o.Status));
        var areas = await db.ServiceAreas.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        var profileIds = c.MeasurementProfiles.Select(p => p.Id).ToList();
        var sets = await db.MeasurementSets.AsNoTracking().Where(s => profileIds.Contains(s.MeasurementProfileId))
            .Select(s => new { s.MeasurementProfileId, Latest = s.Versions.OrderByDescending(v => v.CreatedAtUtc).Select(v => new { v.Status, v.CreatedAtUtc }).FirstOrDefault() }).ToListAsync(ct);
        var profiles = c.MeasurementProfiles.Select(p =>
        {
            var mine = sets.Where(s => s.MeasurementProfileId == p.Id).ToList();
            var latest = mine.Where(s => s.Latest != null).OrderByDescending(s => s.Latest!.CreatedAtUtc).FirstOrDefault()?.Latest;
            return new CustomerMeasurementProfileDto(p.Id, p.Name, p.Relationship, p.Gender.ToString(), mine.Count, latest?.Status.ToString(), latest?.CreatedAtUtc);
        }).ToList();

        var noteRows = await db.CustomerNotes.AsNoTracking().Where(n => n.CustomerProfileId == id).OrderByDescending(n => n.CreatedAtUtc).Take(50).ToListAsync(ct);
        var authorIds = noteRows.Select(n => n.AuthorUserId).Distinct().ToList();
        var authors = await db.Users.AsNoTracking().Where(x => authorIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        var audit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityName == nameof(CustomerProfile) && a.EntityId == key && a.Action != "CustomerViewed").OrderByDescending(a => a.CreatedAtUtc).Take(30)
            .Select(a => new { a.CreatedAtUtc, a.Action, a.UserId, a.Reason, a.NewValues }).ToListAsync(ct);
        var byIds = audit.Where(a => a.UserId != null).Select(a => a.UserId!.Value).Distinct().ToList();
        var by = await db.Users.AsNoTracking().Where(x => byIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var events = audit.Select(a => new CustomerEvent(a.CreatedAtUtc, "account", Describe(a.Action), a.UserId != null ? by.GetValueOrDefault(a.UserId.Value) : null, a.Reason)).ToList();
        events.AddRange(orders.Take(15).Select(o => new CustomerEvent(o.CreatedAtUtc, "order", $"Placed order {o.OrderNumber}", null, null)));
        events.Add(new CustomerEvent(c.CreatedAtUtc, "account", "Registered", null, null));
        events = events.OrderByDescending(e => e.AtUtc).Take(40).ToList();

        var last = orders.FirstOrDefault()?.CreatedAtUtc;
        return new CustomerDetail(c.Id, u.Id, u.FullName, u.Email, u.Phone, c.Gender?.ToString(), u.IsActive, c.CreatedAtUtc, u.LastLoginUtc, c.MeasurementConsentGiven, c.ConsentAtUtc, u.PushEnabled, u.SmsEnabled,
            orders.Count, open, orders.Count(o => o.Status == OrderStatus.Cancelled),
            finance ? booked.Sum(o => o.TotalAmount) : null, finance ? (booked.Count == 0 ? 0 : Math.Round(booked.Sum(o => o.TotalAmount) / booked.Count)) : null,
            finance ? booked.Where(o => !Closed.Contains(o.Status)).Sum(o => o.TotalAmount - o.AmountPaid) : null,
            orders.LastOrDefault()?.CreatedAtUtc, last, TagsOf(orders.Count, open, c.CreatedAtUtc, last, u.IsActive, now),
            c.Addresses.OrderByDescending(a => a.IsDefault).ThenBy(a => a.CreatedAtUtc).Select(a => new CustomerAddressDto(a.Id, a.Label, a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.ServiceAreaId != null ? areas.GetValueOrDefault(a.ServiceAreaId.Value) : null, a.IsDefault)).ToList(),
            profiles,
            orders.Take(10).Select(o => new CustomerOrderDto(o.Id, o.OrderNumber, o.Status.ToString(), o.Items, finance ? o.TotalAmount : null, finance ? o.AmountPaid : null, o.CreatedAtUtc)).ToList(),
            noteRows.Select(n => new CustomerNoteDto(n.Id, n.Text, authors.GetValueOrDefault(n.AuthorUserId) ?? "Former staff member", n.CreatedAtUtc, n.AuthorUserId == me)).ToList(),
            events, has.Contains("customers.manage"), has.Contains("customers.export"));
    }

    private static string Describe(string action) => action switch
    {
        "CustomerUpdated" => "Contact details changed",
        "CustomerDisabled" => "Account disabled",
        "CustomerEnabled" => "Account re-enabled",
        "CustomerSessionsRevoked" => "Signed out of all devices",
        "CustomerDataExported" => "Personal data exported",
        "CustomerNoteAdded" => "Staff note added",
        "CustomerNoteDeleted" => "Staff note removed",
        _ => action,
    };

    // ============================================================ changes
    private static string Why(string? r) => string.IsNullOrWhiteSpace(r) || r.Trim().Length < 3 ? throw new AppException("Please say why you are making this change.") : r.Trim();

    private async Task<(CustomerProfile C, AppUser U)> LoadAsync(Guid id, CancellationToken ct)
    {
        await Need(await MineAsync(ct), "customers.manage");
        var c = await db.CustomerProfiles.Include(x => x.User).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Customer");
        return (c, c.User!);
    }

    public async Task UpdateAsync(Guid id, UpdateCustomerAccountRequest r, CancellationToken ct)
    {
        var reason = Why(r.Reason);
        var (c, u) = await LoadAsync(id, ct);
        var name = (r.FullName ?? "").Trim(); var phone = (r.Phone ?? "").Trim(); var email = (r.Email ?? "").Trim().ToLowerInvariant();
        if (name.Length is < 2 or > 100) throw new AppException("Enter the customer's full name (2–100 characters).");
        if (!PhoneRx.IsMatch(phone)) throw new AppException("Enter a valid phone number, for example +91 98765 43210.");
        if (email.Length > 200 || !EmailRx.IsMatch(email)) throw new AppException("Enter a valid email address.");
        if (name == u.FullName && phone == u.Phone && email == u.Email) throw new AppException("Nothing has changed.");
        if (email != u.Email && await db.Users.AnyAsync(x => x.Email == email && x.Id != u.Id, ct)) throw AppException.Conflict("Another account already uses this email.");
        var oldV = new Dictionary<string, string>(); var newV = new Dictionary<string, string>();
        if (name != u.FullName) { oldV["name"] = u.FullName; newV["name"] = name; }
        if (phone != u.Phone) { oldV["phone"] = u.Phone; newV["phone"] = phone; }
        if (email != u.Email) { oldV["email"] = u.Email; newV["email"] = email; }
        u.FullName = name; u.Phone = phone; u.Email = email;
        db.AuditLogs.Add(new AuditLog { Action = "CustomerUpdated", EntityName = nameof(CustomerProfile), EntityId = id.ToString(), OldValues = JsonSerializer.Serialize(oldV), NewValues = JsonSerializer.Serialize(newV), Reason = reason });
        await db.SaveChangesAsync(ct);
    }

    public async Task SetActiveAsync(Guid id, SetCustomerActiveRequest r, CancellationToken ct)
    {
        var reason = Why(r.Reason);
        var (c, u) = await LoadAsync(id, ct);
        if (u.IsActive == r.Active) throw new AppException(r.Active ? "This account is already active." : "This account is already disabled.");
        u.IsActive = r.Active;
        if (!r.Active) foreach (var t in await db.RefreshTokens.Where(t => t.UserId == u.Id && t.RevokedAtUtc == null).ToListAsync(ct)) t.RevokedAtUtc = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { Action = r.Active ? "CustomerEnabled" : "CustomerDisabled", EntityName = nameof(CustomerProfile), EntityId = id.ToString(), Reason = reason });
        await db.SaveChangesAsync(ct);
        perms.InvalidateUser(u.Id);
    }

    public async Task SignOutAsync(Guid id, CancellationToken ct)
    {
        var (c, u) = await LoadAsync(id, ct);
        var live = await db.RefreshTokens.Where(t => t.UserId == u.Id && t.RevokedAtUtc == null).ToListAsync(ct);
        foreach (var t in live) t.RevokedAtUtc = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { Action = "CustomerSessionsRevoked", EntityName = nameof(CustomerProfile), EntityId = id.ToString(), Reason = $"{live.Count} session(s) signed out by staff." });
        await db.SaveChangesAsync(ct);
    }

    public async Task<CustomerNoteDto> AddNoteAsync(Guid id, AddNoteRequest r, CancellationToken ct)
    {
        await LoadAsync(id, ct);
        var text = (r.Text ?? "").Trim();
        if (text.Length is < 2 or > 1000) throw new AppException("A note must be 2–1000 characters.");
        var me = user.RequireUserId();
        var n = new CustomerNote { CustomerProfileId = id, Text = text, AuthorUserId = me };
        db.CustomerNotes.Add(n);
        db.AuditLogs.Add(new AuditLog { Action = "CustomerNoteAdded", EntityName = nameof(CustomerProfile), EntityId = id.ToString() });   // the text itself is not copied into the audit log
        await db.SaveChangesAsync(ct);
        var name = await db.Users.AsNoTracking().Where(x => x.Id == me).Select(x => x.FullName).FirstAsync(ct);
        return new CustomerNoteDto(n.Id, n.Text, name, n.CreatedAtUtc, true);
    }

    public async Task DeleteNoteAsync(Guid id, Guid noteId, CancellationToken ct)
    {
        await LoadAsync(id, ct);
        var n = await db.CustomerNotes.FirstOrDefaultAsync(x => x.Id == noteId && x.CustomerProfileId == id, ct) ?? throw AppException.NotFound("Note");
        n.IsDeleted = true;
        db.AuditLogs.Add(new AuditLog { Action = "CustomerNoteDeleted", EntityName = nameof(CustomerProfile), EntityId = id.ToString() });
        await db.SaveChangesAsync(ct);
    }

    // ============================================================ exports
    /// <summary>One customer's personal data as JSON (profile, addresses, measurements, orders): for access requests. Internal staff notes are not included.</summary>
    public async Task<(string FileName, byte[] Content)> ExportOneAsync(Guid id, CancellationToken ct)
    {
        await Need(await MineAsync(ct), "customers.export");
        var c = await db.CustomerProfiles.AsNoTracking().Include(x => x.User).Include(x => x.Addresses).Include(x => x.MeasurementProfiles).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Customer");
        var pids = c.MeasurementProfiles.Select(p => p.Id).ToList();
        var versions = await db.MeasurementSetVersions.AsNoTracking().Where(v => pids.Contains(v.MeasurementSet!.MeasurementProfileId))
            .Select(v => new { Profile = v.MeasurementSet!.MeasurementProfile!.Name, Garment = v.MeasurementSet.Garment!.Name, v.VersionNumber, Status = v.Status.ToString(), Source = v.Source.ToString(), v.CreatedAtUtc, Values = v.Values.Select(x => new { x.MeasurementCode, x.Value, x.Unit }) }).ToListAsync(ct);
        var orders = await db.Orders.AsNoTracking().Where(o => o.CustomerProfileId == id && o.Status != OrderStatus.Draft)
            .Select(o => new { o.OrderNumber, Status = o.Status.ToString(), o.CreatedAtUtc, o.TotalAmount, o.AmountPaid, Items = o.Items.Select(i => new { Garment = i.Garment!.Name, i.Quantity, i.LineTotal }) }).ToListAsync(ct);
        var data = new
        {
            exportedAtUtc = DateTime.UtcNow,
            profile = new { c.User!.FullName, c.User.Email, c.User.Phone, Gender = c.Gender?.ToString(), c.DateOfBirth, registeredAtUtc = c.CreatedAtUtc, c.MeasurementConsentGiven, c.ConsentAtUtc },
            addresses = c.Addresses.Select(a => new { a.Label, a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.IsDefault }),
            measurementProfiles = c.MeasurementProfiles.Select(p => new { p.Name, p.Relationship, Gender = p.Gender.ToString() }),
            measurements = versions, orders,
        };
        db.AuditLogs.Add(new AuditLog { Action = "CustomerDataExported", EntityName = nameof(CustomerProfile), EntityId = id.ToString(), Reason = "Personal data export" });
        await db.SaveChangesAsync(ct);
        return ($"customer-{c.User.FullName.Replace(' ', '-').ToLowerInvariant()}-{DateTime.UtcNow:yyyyMMdd}.json", JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    /// <summary>The filtered list as CSV for Excel: UTF-8 with BOM, and text cells that could run as formulas are neutralised.</summary>
    public async Task<(string FileName, byte[] Content)> ExportListAsync(CustomerQuery f, CancellationToken ct)
    {
        var has = await MineAsync(ct); await Need(has, "customers.export");
        var finance = has.Contains("reports.finance"); var now = DateTime.UtcNow;
        var rows = await Sort(Filter(f, now), f.Sort, finance).Take(5000).ToListAsync(ct);
        var areas = await db.ServiceAreas.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        static string Esc(string? v, bool numeric = false)
        {
            if (v is null) return "";
            if (!numeric && Regex.IsMatch(v, @"^[=+\-@\t\r]")) v = "'" + v;
            return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
        }
        var sb = new StringBuilder("﻿");
        sb.Append("Name,Email,Phone,Joined,Orders,Open orders,Last order,Status,Service area").Append(finance ? ",Lifetime value" : "").Append("\r\n");
        foreach (var r in rows)
        {
            sb.Append(string.Join(',', Esc(r.Name), Esc(r.Email), Esc(r.Phone), Ist.Day(r.Joined), r.Orders, r.Open, r.Last is { } l ? Ist.Day(l) : "", r.IsActive ? "Active" : "Disabled",
                Esc(r.AreaId != null ? areas.GetValueOrDefault(r.AreaId.Value) : null)));
            if (finance) sb.Append(',').Append(r.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append("\r\n");
        }
        db.AuditLogs.Add(new AuditLog { Action = "CustomersExported", EntityName = nameof(CustomerProfile), NewValues = $"{rows.Count} rows; filter: {JsonSerializer.Serialize(new { f.Q, f.Segment, f.AreaId })}" });
        await db.SaveChangesAsync(ct);
        return ($"customers-{Ist.Day(now)}.csv", Encoding.UTF8.GetBytes(sb.ToString()));
    }
}
