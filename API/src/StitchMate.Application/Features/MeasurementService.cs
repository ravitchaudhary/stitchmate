using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record MeasurementInput(string Code, decimal Value, string Unit);
/// <param name="OwnMeasurements">true: the customer has measurements and every required field must be given. false: the customer does not know them; nothing is stored and the field person takes them at the visit.</param>
public record SubmitMeasurementRequest(Guid MeasurementProfileId, Guid GarmentId, List<MeasurementInput> Values, bool OwnMeasurements = true);
public record MeasurementValueDto(string Code, string Label, decimal Value, string Unit, FieldVerificationStatus VerificationStatus, decimal? OriginalValue, string? OriginalUnit, string? Reason, Guid? PhotoId);
public record MeasurementVersionDto(Guid Id, Guid MeasurementSetId, Guid GarmentId, string GarmentName, int VersionNumber, Guid? PreviousVersionId,
    MeasurementSource Source, MeasurementVersionStatus Status, bool IsLocked, DateTime CreatedAtUtc, DateTime? CustomerAcknowledgedAtUtc, List<MeasurementValueDto> Values);
public record FieldVerification(string Code, decimal? Value, string Unit, FieldVerificationStatus Status, string? Reason, Guid? PhotoId = null);
/// <param name="BaseVersionId">The measurement version the tailor was looking at (set by offline clients). If the server has moved on, the save is rejected as a conflict instead of silently overwriting newer data.</param>
public record VerifyMeasurementsRequest(Guid OrderItemId, List<FieldVerification> Fields, Guid? BaseVersionId = null, DateTime? CapturedAtUtc = null);
public record AdminCorrectionRequest(List<FieldVerification> Fields, string Reason);
public record ReviewQueueItemDto(Guid VersionId, Guid? OrderId, string? OrderNumber, string CustomerName, string GarmentName, int VersionNumber, MeasurementVersionStatus Status, DateTime CreatedAtUtc, int ChangedFields);

public static class Units
{
    public static decimal ToCm(decimal v, string unit) => unit.ToLowerInvariant() switch
    {
        "cm" => v, "in" or "inch" or "inches" => v * 2.54m, "mm" => v / 10m,
        _ => throw new AppException($"Unsupported unit '{unit}'. Use cm or in.")
    };
}

public class MeasurementService(IAppDbContext db, ICurrentUser user, Notifier notify, AttachmentService attachments, ISettings settings, OrderService orders)
{
    /// <summary>Customer submission: creates an immutable CustomerEntered version in VerificationPending.</summary>
    public async Task<MeasurementVersionDto> SubmitAsync(SubmitMeasurementRequest r, CancellationToken ct)
    {
        var userId = user.RequireUserId();
        var profile = await db.MeasurementProfiles
            .Where(p => p.Id == r.MeasurementProfileId && db.CustomerProfiles.Any(c => c.Id == p.CustomerProfileId && c.UserId == userId))
            .FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Measurement profile");

        var fields = await db.GarmentMeasurementMappings.Include(m => m.MeasurementMaster)
            .Where(m => m.GarmentId == r.GarmentId).ToListAsync(ct);
        if (fields.Count == 0) throw new AppException("This garment has no measurement configuration.");

        var values = r.OwnMeasurements ? Validate(r.Values, fields, requireAll: true) : new List<MeasurementValue>();

        var set = await db.MeasurementSets.FirstOrDefaultAsync(s => s.MeasurementProfileId == profile.Id && s.GarmentId == r.GarmentId, ct);
        if (set is null) { set = new MeasurementSet { MeasurementProfileId = profile.Id, GarmentId = r.GarmentId }; db.MeasurementSets.Add(set); }
        var next = (await db.MeasurementSetVersions.Where(v => v.MeasurementSetId == set.Id).MaxAsync(v => (int?)v.VersionNumber, ct) ?? 0) + 1;

        var version = new MeasurementSetVersion
        {
            MeasurementSetId = set.Id, VersionNumber = next, Source = MeasurementSource.CustomerEntered,
            Status = MeasurementVersionStatus.VerificationPending, CreatedByUserId = userId, IsLocked = true,
            Values = values
        };
        db.MeasurementSetVersions.Add(version);
        await db.SaveChangesAsync(ct);
        return await GetVersionAsync(version.Id, ct);
    }

    public async Task<MeasurementVersionDto> GetVersionAsync(Guid versionId, CancellationToken ct)
    {
        var v = await db.MeasurementSetVersions.AsNoTracking().Include(x => x.Values).Include(x => x.MeasurementSet!).ThenInclude(s => s.Garment)
            .FirstOrDefaultAsync(x => x.Id == versionId, ct) ?? throw AppException.NotFound("Measurement version");
        await EnsureCanViewAsync(v, ct);
        return await ToDtoAsync(v, ct);
    }

    public async Task<List<MeasurementVersionDto>> HistoryAsync(Guid setId, CancellationToken ct)
    {
        var versions = await db.MeasurementSetVersions.AsNoTracking().Include(x => x.Values).Include(x => x.MeasurementSet!).ThenInclude(s => s.Garment)
            .Where(x => x.MeasurementSetId == setId).OrderBy(x => x.VersionNumber).ToListAsync(ct);
        if (versions.Count == 0) throw AppException.NotFound("Measurement set");
        await EnsureCanViewAsync(versions[0], ct);
        var list = new List<MeasurementVersionDto>();
        foreach (var v in versions) list.Add(await ToDtoAsync(v, ct));
        return list;
    }

    public async Task<List<MeasurementVersionDto>> MySetsAsync(Guid profileId, CancellationToken ct)
    {
        var userId = user.RequireUserId();
        var versions = await db.MeasurementSetVersions.AsNoTracking().Include(x => x.Values).Include(x => x.MeasurementSet!).ThenInclude(s => s.Garment)
            .Where(x => x.MeasurementSet!.MeasurementProfileId == profileId
                && db.MeasurementProfiles.Any(p => p.Id == profileId && db.CustomerProfiles.Any(c => c.Id == p.CustomerProfileId && c.UserId == userId)))
            .OrderByDescending(x => x.CreatedAtUtc).ToListAsync(ct);
        var latest = versions.GroupBy(v => v.MeasurementSetId).Select(g => g.First()).ToList();
        var res = new List<MeasurementVersionDto>();
        foreach (var v in latest) res.Add(await ToDtoAsync(v, ct));
        return res;
    }

    /// <summary>
    /// Assistant Tailor verification/correction. Never mutates the previous version: creates a new locked version,
    /// copies untouched values, and writes before/after history for every changed field.
    /// </summary>
    public async Task<MeasurementVersionDto> VerifyAsync(Guid visitId, VerifyMeasurementsRequest r, CancellationToken ct)
    {
        var tailorId = user.RequireUserId();
        var visit = await db.VisitTasks.FirstOrDefaultAsync(v => v.Id == visitId, ct) ?? throw AppException.NotFound("Visit");
        if (visit.AssistantTailorId != tailorId) throw new AppException("This visit is not assigned to you.", 403, "NOT_ASSIGNED");
        if (visit.Status is not (VisitStatus.Arrived or VisitStatus.InProgress))
            throw new AppException("Mark the visit as arrived before recording measurements.");

        var item = await db.OrderItems.FirstOrDefaultAsync(i => i.Id == r.OrderItemId && i.OrderId == visit.OrderId, ct)
                   ?? throw AppException.NotFound("Order item");
        if (r.BaseVersionId != null && item.MeasurementVersionId != r.BaseVersionId)
            throw new AppException("The measurements changed after you downloaded this visit. Review the latest values before saving.", 409, "MEASUREMENTS_CHANGED") { Extra = { ["currentVersionId"] = item.MeasurementVersionId } };
        var order = await db.Orders.FirstAsync(o => o.Id == visit.OrderId, ct);
        if (order.Status >= OrderStatus.Cutting) throw new AppException("Production has started; changes need supervisor approval.", 409);

        var prev = await db.MeasurementSetVersions.Include(v => v.Values).FirstAsync(v => v.Id == item.MeasurementVersionId, ct);
        if (prev.Source != MeasurementSource.CustomerEntered && prev.Status is MeasurementVersionStatus.Verified or MeasurementVersionStatus.Approved
            && prev.IsLocked)
            throw new AppException("This item has already been verified. Ask a supervisor to reopen it.", 409, "ALREADY_VERIFIED");

        await attachments.LinkAsync(r.Fields.Where(f => f.PhotoId != null).Select(f => f.PhotoId!.Value), AttachmentKind.MeasurementEvidence, visit.OrderId, ct);
        var created = await BuildNewVersionAsync(prev, r.Fields, MeasurementSource.AssistantTailorVerified, tailorId, "AssistantTailor", requireReasonOnChange: true, ct, r.CapturedAtUtc);
        item.MeasurementVersionId = created.Id;
        db.OrderStatusHistory.Add(new OrderStatusHistory { OrderId = order.Id, Status = order.Status, ChangedByUserId = tailorId, Note = "Measurements verified in visit" });
        await db.SaveChangesAsync(ct);
        await orders.RefreshMeasurementSnapshotsAsync(order.Id, ct);

        // Generic wording only: never include measurement values in a notification.
        var corrected = created.Values.Any(v => v.VerificationStatus == FieldVerificationStatus.Corrected);
        await notify.CustomerAsync(order.Id, corrected ? "measurements.corrected.customer" : "measurements.verified.customer");
        return await GetVersionAsync(created.Id, ct);
    }

    /// <summary>Admin/supervisor correction after submission (elevated permission + mandatory reason).</summary>
    public async Task<MeasurementVersionDto> AdminCorrectAsync(Guid versionId, AdminCorrectionRequest r, CancellationToken ct)
    {
        var adminId = user.RequireUserId();
        if (string.IsNullOrWhiteSpace(r.Reason)) throw new AppException("A reason is required for admin corrections.");
        var prev = await db.MeasurementSetVersions.Include(v => v.Values).FirstOrDefaultAsync(v => v.Id == versionId, ct)
                   ?? throw AppException.NotFound("Measurement version");
        var items = await db.OrderItems.Where(i => i.MeasurementVersionId == versionId).ToListAsync(ct);
        foreach (var i in items)
        {
            var o = await db.Orders.FirstAsync(x => x.Id == i.OrderId, ct);
            if (o.Status >= OrderStatus.Cutting && user.Role is not (UserRole.Admin or UserRole.Supervisor))
                throw AppException.Forbidden("Changes after cutting require supervisor approval.");
        }
        var fields = r.Fields.Select(f => f with { Reason = string.IsNullOrWhiteSpace(f.Reason) ? r.Reason : f.Reason }).ToList();
        var created = await BuildNewVersionAsync(prev, fields, MeasurementSource.AdminCorrected, adminId, user.Role?.ToString() ?? "Admin", true, ct);
        foreach (var i in items) i.MeasurementVersionId = created.Id;
        db.AuditLogs.Add(Audit("AdminMeasurementCorrection", created.Id, null, null, r.Reason));
        await db.SaveChangesAsync(ct);
        foreach (var oid in items.Select(i => i.OrderId).Distinct()) await orders.RefreshMeasurementSnapshotsAsync(oid, ct);
        return await GetVersionAsync(created.Id, ct);
    }

    // ---------------- internals ----------------
    private async Task<MeasurementSetVersion> BuildNewVersionAsync(MeasurementSetVersion prev, List<FieldVerification> fields,
        MeasurementSource source, Guid actorId, string actorRole, bool requireReasonOnChange, CancellationToken ct, DateTime? capturedAt = null)
    {
        var when = Clock.Clamp(capturedAt, DateTime.UtcNow);
        var mappings = await db.GarmentMeasurementMappings.Include(m => m.MeasurementMaster)
            .Where(m => db.MeasurementSets.Any(s => s.Id == prev.MeasurementSetId && s.GarmentId == m.GarmentId)).ToListAsync(ct);
        var byCode = mappings.ToDictionary(m => m.MeasurementMaster!.Code, StringComparer.OrdinalIgnoreCase);
        var next = (await db.MeasurementSetVersions.Where(v => v.MeasurementSetId == prev.MeasurementSetId).MaxAsync(v => v.VersionNumber, ct)) + 1;

        var version = new MeasurementSetVersion
        {
            MeasurementSetId = prev.MeasurementSetId, VersionNumber = next, PreviousVersionId = prev.Id, Source = source,
            CreatedByUserId = actorId, IsLocked = true, CreatedAtUtc = when
        };
        var changes = new List<MeasurementChangeHistory>();
        var prevByCode = prev.Values.ToDictionary(v => v.MeasurementCode, StringComparer.OrdinalIgnoreCase);
        var submitted = fields.ToDictionary(f => f.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var f in fields)
            if (!byCode.ContainsKey(f.Code)) throw new AppException($"Unknown measurement '{f.Code}' for this garment.");

        foreach (var m in mappings.OrderBy(m => m.SortOrder))
        {
            var code = m.MeasurementMaster!.Code;
            prevByCode.TryGetValue(code, out var old);
            submitted.TryGetValue(code, out var f);

            var status = f?.Status ?? FieldVerificationStatus.Verified;
            if (status == FieldVerificationStatus.Unverified) status = FieldVerificationStatus.Verified;
            decimal value = old?.Value ?? 0; string unit = old?.Unit ?? m.MeasurementMaster.DefaultUnit;
            var changed = false;

            if (f is { Value: not null })
            {
                var newUnit = string.IsNullOrWhiteSpace(f.Unit) ? unit : f.Unit;
                var newCm = Units.ToCm(f.Value.Value, newUnit);
                CheckRange(m.MeasurementMaster, newCm);
                changed = old is null || Math.Abs(newCm - old.NormalizedValueCm) > 0.01m;
                if (changed) { value = f.Value.Value; unit = newUnit; if (status == FieldVerificationStatus.Verified && old is not null) status = FieldVerificationStatus.Corrected; }
            }
            else if (old is null && status is FieldVerificationStatus.Verified)
                throw new AppException($"A value is required for '{m.MeasurementMaster.Label}'.");

            // A first reading (the customer gave nothing for this field) is not a correction, so it needs no reason.
            if ((changed && old is not null) || status is FieldVerificationStatus.NotMeasurable or FieldVerificationStatus.NeedsFollowUp)
            {
                if (requireReasonOnChange && string.IsNullOrWhiteSpace(f?.Reason))
                    throw new AppException($"A reason is required for '{m.MeasurementMaster.Label}'.");
            }
            if (changed)
            {
                changes.Add(new MeasurementChangeHistory
                {
                    PreviousVersionId = prev.Id, MeasurementCode = code, PreviousValue = old?.Value, PreviousUnit = old?.Unit,
                    NewValue = value, NewUnit = unit, ChangedByUserId = actorId, ChangedByRole = actorRole, ChangedAtUtc = when,
                    Reason = f!.Reason ?? "", VerificationStatus = status, PhotoId = f.PhotoId
                });
            }
            version.Values.Add(new MeasurementValue
            {
                MeasurementCode = code, Value = value, Unit = unit, NormalizedValueCm = Units.ToCm(value, unit), VerificationStatus = status
            });
        }

        // The field person's verification is final: there is no supervisor approval step.
        version.Status = source == MeasurementSource.AdminCorrected ? MeasurementVersionStatus.Approved : MeasurementVersionStatus.Verified;
        if (source == MeasurementSource.AdminCorrected) { version.ApprovedByUserId = actorId; version.ApprovedAtUtc = DateTime.UtcNow; }
        prev.Status = MeasurementVersionStatus.Superseded;
        db.MeasurementSetVersions.Add(version);
        foreach (var c in changes) { c.VersionId = version.Id; db.MeasurementChanges.Add(c); }
        db.AuditLogs.Add(Audit("MeasurementVersionCreated", version.Id, null, $"v{next}, {changes.Count} change(s)", null));
        return version;
    }

    private static List<MeasurementValue> Validate(List<MeasurementInput> inputs, List<GarmentMeasurementMapping> fields, bool requireAll)
    {
        var map = fields.ToDictionary(f => f.MeasurementMaster!.Code, StringComparer.OrdinalIgnoreCase);
        var dup = inputs.GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new AppException($"Duplicate value for '{dup.Key}'.");
        foreach (var i in inputs) if (!map.ContainsKey(i.Code)) throw new AppException($"Unknown measurement '{i.Code}'.");
        var result = new List<MeasurementValue>();
        foreach (var f in fields.OrderBy(f => f.SortOrder))
        {
            var m = f.MeasurementMaster!;
            var input = inputs.FirstOrDefault(i => string.Equals(i.Code, m.Code, StringComparison.OrdinalIgnoreCase));
            if (input is null)
            {
                if (f.IsRequired && requireAll) throw new AppException($"'{m.Label}' is required.");
                continue;
            }
            var cm = Units.ToCm(input.Value, input.Unit);
            CheckRange(m, cm);
            result.Add(new MeasurementValue { MeasurementCode = m.Code, Value = input.Value, Unit = input.Unit.ToLowerInvariant(), NormalizedValueCm = cm });
        }
        return result;
    }

    private static void CheckRange(MeasurementMaster m, decimal cm)
    {
        var min = Units.ToCm(m.MinValue, m.DefaultUnit); var max = Units.ToCm(m.MaxValue, m.DefaultUnit);
        if (cm < min || cm > max) throw new AppException($"'{m.Label}' must be between {m.MinValue} and {m.MaxValue} {m.DefaultUnit}.");
    }

    private async Task EnsureCanViewAsync(MeasurementSetVersion v, CancellationToken ct)
    {
        var uid = user.RequireUserId();
        if (user.Role is UserRole.Admin or UserRole.OrderManager or UserRole.Supervisor) { return; }
        if (user.Role == UserRole.Customer)
        {
            var owns = await db.MeasurementProfiles.AnyAsync(p => p.Id == v.MeasurementSet!.MeasurementProfileId
                && db.CustomerProfiles.Any(c => c.Id == p.CustomerProfileId && c.UserId == uid), ct);
            if (!owns) throw AppException.Forbidden();
            return;
        }
        if (user.Role == UserRole.AssistantTailor)
        {
            var set = v.MeasurementSetId;
            var assigned = await db.VisitTasks.AnyAsync(t => t.AssistantTailorId == uid
                && db.OrderItems.Any(i => i.OrderId == t.OrderId && i.MeasurementSetId == set), ct);
            if (!assigned) throw AppException.Forbidden("This measurement is not part of your assigned visits.");
            return;
        }
        if (user.Role == UserRole.ProductionTailor)
        {
            var ok = await db.ProductionTasks.AnyAsync(t => t.ProductionTailorId == uid && t.OrderItem!.MeasurementVersionId == v.Id, ct);
            if (ok && v.Status is MeasurementVersionStatus.Verified or MeasurementVersionStatus.Approved) return;
        }
        throw AppException.Forbidden();
    }

    private async Task<MeasurementVersionDto> ToDtoAsync(MeasurementSetVersion v, CancellationToken ct)
    {
        var codes = v.Values.Select(x => x.MeasurementCode).ToList();
        var labels = await db.MeasurementMasters.AsNoTracking().Where(m => codes.Contains(m.Code)).ToDictionaryAsync(m => m.Code, m => m.Label, ct);
        var changes = await db.MeasurementChanges.AsNoTracking().Where(c => c.VersionId == v.Id).ToDictionaryAsync(c => c.MeasurementCode, ct);
        var dtos = v.Values.Select(x =>
        {
            changes.TryGetValue(x.MeasurementCode, out var c);
            return new MeasurementValueDto(x.MeasurementCode, labels.GetValueOrDefault(x.MeasurementCode, x.MeasurementCode), x.Value, x.Unit,
                x.VerificationStatus, c?.PreviousValue, c?.PreviousUnit, c?.Reason, c?.PhotoId);
        }).ToList();
        return new MeasurementVersionDto(v.Id, v.MeasurementSetId, v.MeasurementSet?.GarmentId ?? Guid.Empty, v.MeasurementSet?.Garment?.Name ?? "",
            v.VersionNumber, v.PreviousVersionId, v.Source, v.Status, v.IsLocked, v.CreatedAtUtc, v.CustomerAcknowledgedAtUtc, dtos);
    }

    private AuditLog Audit(string action, Guid entityId, string? oldV, string? newV, string? reason) => new()
    {
        UserId = user.UserId, UserRole = user.Role?.ToString(), Action = action, EntityName = nameof(MeasurementSetVersion),
        EntityId = entityId.ToString(), OldValues = oldV, NewValues = newV, Reason = reason, CorrelationId = user.CorrelationId
    };
}
