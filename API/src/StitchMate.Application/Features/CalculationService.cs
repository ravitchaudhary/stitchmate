using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record EstimateRequest(Guid GarmentId, Guid? MeasurementVersionId, Guid? FabricVariantId, decimal? FabricWidthInches, Guid? FabricTypeId,
    List<Guid>? DesignOptionIds, int Quantity = 1);
public record CalcStep(string Label, decimal Meters);
public record EstimateResult(Guid? CalculationId, Guid GarmentId, bool IsProvisional, decimal UnroundedMeters, decimal RoundedMetersPerGarment, decimal TotalMeters,
    string Unit, Guid? RuleId, string? RuleName, int? RuleVersion, List<CalcStep> Steps, string Explanation);
public record UpsertRuleRequest(string Name, Guid GarmentId, decimal? FabricWidthInches, Guid? FabricTypeId, decimal BaseMeters, string? BandMeasurementCode,
    decimal? BandMin, decimal? BandMax, decimal BandAdjustmentMeters, decimal CuttingAllowanceMeters, decimal WastagePercent, decimal RoundingIncrement,
    int Priority, DateTime? EffectiveFromUtc, DateTime? EffectiveToUtc, bool IsActive);

public class CalculationService(IAppDbContext db)
{
    /// <summary>Deterministic, rule-versioned fabric consumption. Provisional unless a verified/approved version is supplied.</summary>
    public async Task<EstimateResult> EstimateAsync(EstimateRequest r, bool persist, Guid? orderItemId, CancellationToken ct)
    {
        if (r.Quantity < 1 || r.Quantity > 50) throw new AppException("Quantity must be between 1 and 50.");
        var garment = await db.Garments.AsNoTracking().FirstOrDefaultAsync(g => g.Id == r.GarmentId, ct) ?? throw AppException.NotFound("Garment");

        decimal? width = r.FabricWidthInches; Guid? typeId = r.FabricTypeId; decimal shrink = 0;
        if (r.FabricVariantId != null)
        {
            var fv = await db.FabricVariants.AsNoTracking().Include(f => f.FabricType).FirstOrDefaultAsync(f => f.Id == r.FabricVariantId, ct) ?? throw AppException.NotFound("Fabric");
            width = fv.WidthInches; typeId = fv.FabricTypeId; shrink = fv.FabricType!.ShrinkagePercent;
        }
        else if (typeId != null)
            shrink = await db.FabricTypes.Where(t => t.Id == typeId).Select(t => t.ShrinkagePercent).FirstOrDefaultAsync(ct);

        var provisional = true; Dictionary<string, decimal> values = new(StringComparer.OrdinalIgnoreCase);
        if (r.MeasurementVersionId != null)
        {
            var ver = await db.MeasurementSetVersions.AsNoTracking().Include(v => v.Values).FirstOrDefaultAsync(v => v.Id == r.MeasurementVersionId, ct)
                      ?? throw AppException.NotFound("Measurement version");
            provisional = ver.Status is not (MeasurementVersionStatus.Verified or MeasurementVersionStatus.Approved);
            foreach (var v in ver.Values) values[v.MeasurementCode] = v.NormalizedValueCm / 2.54m; // rules defined in inches
        }

        var now = DateTime.UtcNow;
        var rules = await db.ConsumptionRules.AsNoTracking().Where(x => x.IsActive && x.GarmentId == r.GarmentId && x.EffectiveFromUtc <= now && (x.EffectiveToUtc == null || x.EffectiveToUtc >= now)).ToListAsync(ct);
        var matches = rules.Where(x =>
                (x.FabricWidthInches == null || (width != null && x.FabricWidthInches == width)) &&
                (x.FabricTypeId == null || x.FabricTypeId == typeId))
            .Select(x => new { Rule = x, BandOk = BandMatch(x, values), Score = (x.FabricWidthInches != null ? 1 : 0) + (x.FabricTypeId != null ? 1 : 0) + (x.BandMeasurementCode != null ? 1 : 0) })
            .Where(x => x.BandOk).OrderByDescending(x => x.Score).ThenBy(x => x.Rule.Priority).ToList();
        if (matches.Count == 0) throw new AppException("No active consumption rule matches this garment/fabric. Manual review is required.", 422);
        if (matches.Count > 1 && matches[0].Score == matches[1].Score && matches[0].Rule.Priority == matches[1].Rule.Priority
            && (matches[0].Rule.BaseMeters != matches[1].Rule.BaseMeters || matches[0].Rule.BandAdjustmentMeters != matches[1].Rule.BandAdjustmentMeters))
            throw new AppException("Conflicting consumption rules with equal priority. Manual review is required.", 422);
        var rule = matches[0].Rule;

        var steps = new List<CalcStep> { new($"Base ({rule.Name} v{rule.Version})", rule.BaseMeters) };
        var bandAdj = rule.BandMeasurementCode != null ? rule.BandAdjustmentMeters : 0;
        if (bandAdj != 0) steps.Add(new CalcStep($"Measurement adjustment ({rule.BandMeasurementCode})", bandAdj));
        decimal design = 0;
        if (r.DesignOptionIds is { Count: > 0 })
        {
            design = await db.DesignOptions.AsNoTracking().Where(d => r.DesignOptionIds.Contains(d.Id) && d.GarmentId == r.GarmentId).SumAsync(d => d.FabricAdjustment, ct);
            if (design != 0) steps.Add(new CalcStep("Design adjustment", design));
        }
        if (rule.CuttingAllowanceMeters != 0) steps.Add(new CalcStep("Cutting allowance", rule.CuttingAllowanceMeters));
        var subtotal = steps.Sum(s => s.Meters);
        var wastage = subtotal * rule.WastagePercent / 100m;
        steps.Add(new CalcStep($"Wastage {rule.WastagePercent}%", Math.Round(wastage, 4)));
        var shrinkAdd = shrink > 0 ? (subtotal + wastage) * shrink / 100m : 0;
        if (shrinkAdd > 0) steps.Add(new CalcStep($"Shrinkage {shrink}%", Math.Round(shrinkAdd, 4)));
        var unrounded = subtotal + wastage + shrinkAdd;
        var inc = rule.RoundingIncrement <= 0 ? 0.25m : rule.RoundingIncrement;
        var rounded = Math.Ceiling(unrounded / inc) * inc;

        var explanation = $"Rule '{rule.Name}' v{rule.Version} (priority {rule.Priority}). " + string.Join(" + ", steps.Select(s => $"{s.Label}: {s.Meters:0.###}m")) +
                          $". Unrounded {unrounded:0.###}m, rounded up to {rounded:0.###}m per garment" + (provisional ? " (PROVISIONAL – based on unverified measurements)." : ".");
        Guid? calcId = null;
        if (persist)
        {
            var h = new CalculationHistory
            {
                OrderItemId = orderItemId, GarmentId = r.GarmentId, MeasurementVersionId = r.MeasurementVersionId, IsProvisional = provisional, RuleId = rule.Id, RuleVersion = rule.Version,
                UnroundedMeters = unrounded, RoundedMeters = rounded, Explanation = explanation, InputSnapshot = JsonSerializer.Serialize(new { r, width, shrink, values })
            };
            db.CalculationHistory.Add(h); await db.SaveChangesAsync(ct); calcId = h.Id;
        }
        return new EstimateResult(calcId, r.GarmentId, provisional, Math.Round(unrounded, 3), rounded, rounded * r.Quantity, "m", rule.Id, rule.Name, rule.Version, steps, explanation);
    }

    private static bool BandMatch(ConsumptionRule r, Dictionary<string, decimal> values)
    {
        if (r.BandMeasurementCode == null) return true;
        if (values.Count == 0) return false; // not measured yet: only rules that need no measurement apply
        if (!values.TryGetValue(r.BandMeasurementCode, out var v)) return false;
        return (r.BandMin == null || v >= r.BandMin) && (r.BandMax == null || v <= r.BandMax);
    }

    public async Task<List<ConsumptionRule>> RulesAsync(Guid? garmentId, CancellationToken ct) =>
        await db.ConsumptionRules.AsNoTracking().Where(r => garmentId == null || r.GarmentId == garmentId).OrderBy(r => r.GarmentId).ThenBy(r => r.Priority).ToListAsync(ct);

    /// <summary>Editing a rule creates a new version; the previous one is end-dated so historical calculations stay reproducible.</summary>
    public async Task<Guid> SaveRuleAsync(Guid? id, UpsertRuleRequest r, CancellationToken ct)
    {
        if (r.BaseMeters <= 0) throw new AppException("Base consumption must be greater than zero.");
        if (r.WastagePercent is < 0 or > 50) throw new AppException("Wastage must be 0–50%.");
        var version = 1;
        if (id != null)
        {
            var old = await db.ConsumptionRules.FindAsync([id], ct) ?? throw AppException.NotFound("Rule");
            old.IsActive = false; old.EffectiveToUtc = DateTime.UtcNow; version = old.Version + 1;
        }
        var e = new ConsumptionRule
        {
            Name = r.Name, GarmentId = r.GarmentId, FabricWidthInches = r.FabricWidthInches, FabricTypeId = r.FabricTypeId, BaseMeters = r.BaseMeters,
            BandMeasurementCode = r.BandMeasurementCode, BandMin = r.BandMin, BandMax = r.BandMax, BandAdjustmentMeters = r.BandAdjustmentMeters,
            CuttingAllowanceMeters = r.CuttingAllowanceMeters, WastagePercent = r.WastagePercent, RoundingIncrement = r.RoundingIncrement, Priority = r.Priority,
            EffectiveFromUtc = r.EffectiveFromUtc ?? DateTime.UtcNow.Date, EffectiveToUtc = r.EffectiveToUtc, IsActive = r.IsActive, Version = version
        };
        db.ConsumptionRules.Add(e);
        await db.SaveChangesAsync(ct);
        return e.Id;
    }
}
