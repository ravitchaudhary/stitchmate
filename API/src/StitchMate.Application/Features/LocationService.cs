using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

/// <param name="ParentId">The country of a state, the state of a district, the district of a city; null for countries.</param>
public record LocationDto(Guid Id, Guid? ParentId, string Name, string? Code, int SortOrder, bool IsActive, int Children);
public record UpsertLocationRequest(Guid? ParentId, string Name, string? Code, int SortOrder, bool IsActive);

/// <summary>The Country, State, District and City masters used by service areas.</summary>
public class LocationService(IAppDbContext db)
{
    public static readonly string[] Kinds = ["countries", "states", "districts", "cities"];

    public async Task<List<LocationDto>> ListAsync(string kind, Guid? parentId, bool includeInactive, CancellationToken ct)
    {
        switch (kind)
        {
            case "countries":
                return await db.GeoCountries.AsNoTracking().Where(x => includeInactive || x.IsActive).OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
                    .Select(x => new LocationDto(x.Id, null, x.Name, x.Code, x.SortOrder, x.IsActive, db.GeoStates.Count(s => s.CountryId == x.Id))).ToListAsync(ct);
            case "states":
                return await db.GeoStates.AsNoTracking().Where(x => (includeInactive || x.IsActive) && (parentId == null || x.CountryId == parentId)).OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
                    .Select(x => new LocationDto(x.Id, x.CountryId, x.Name, x.Code, x.SortOrder, x.IsActive, db.GeoDistricts.Count(s => s.StateId == x.Id))).ToListAsync(ct);
            case "districts":
                return await db.GeoDistricts.AsNoTracking().Where(x => (includeInactive || x.IsActive) && (parentId == null || x.StateId == parentId)).OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
                    .Select(x => new LocationDto(x.Id, x.StateId, x.Name, null, x.SortOrder, x.IsActive, db.GeoCities.Count(s => s.DistrictId == x.Id))).ToListAsync(ct);
            case "cities":
                return await db.GeoCities.AsNoTracking().Where(x => (includeInactive || x.IsActive) && (parentId == null || x.DistrictId == parentId)).OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
                    .Select(x => new LocationDto(x.Id, x.DistrictId, x.Name, null, x.SortOrder, x.IsActive, db.ServiceAreas.Count(s => s.CityId == x.Id))).ToListAsync(ct);
            default: throw AppException.NotFound("Location type");
        }
    }

    public async Task<LocationDto> SaveAsync(string kind, Guid? id, UpsertLocationRequest r, CancellationToken ct)
    {
        var name = (r.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("A name is required.");
        var code = string.IsNullOrWhiteSpace(r.Code) ? null : r.Code.Trim().ToUpperInvariant();
        string Dup(string what) => $"'{name}' already exists{what}.";
        switch (kind)
        {
            case "countries":
            {
                if (await db.GeoCountries.AnyAsync(x => x.Name == name && x.Id != id, ct)) throw AppException.Conflict(Dup(""));
                var e = id == null ? db.GeoCountries.Add(new GeoCountry()).Entity : await db.GeoCountries.FindAsync([id], ct) ?? throw AppException.NotFound("Country");
                e.Name = name; e.Code = code; e.SortOrder = r.SortOrder; e.IsActive = r.IsActive;
                await db.SaveChangesAsync(ct);
                return new LocationDto(e.Id, null, e.Name, e.Code, e.SortOrder, e.IsActive, await db.GeoStates.CountAsync(s => s.CountryId == e.Id, ct));
            }
            case "states":
            {
                var parent = r.ParentId ?? throw new AppException("Choose the country.");
                if (!await db.GeoCountries.AnyAsync(x => x.Id == parent, ct)) throw AppException.NotFound("Country");
                if (await db.GeoStates.AnyAsync(x => x.CountryId == parent && x.Name == name && x.Id != id, ct)) throw AppException.Conflict(Dup(" in this country"));
                var e = id == null ? db.GeoStates.Add(new GeoState()).Entity : await db.GeoStates.FindAsync([id], ct) ?? throw AppException.NotFound("State");
                if (id != null && e.CountryId != parent && await db.GeoDistricts.AnyAsync(x => x.StateId == e.Id, ct)) throw new AppException("This state has districts. Move or remove them before changing its country.", 409);
                e.CountryId = parent; e.Name = name; e.Code = code; e.SortOrder = r.SortOrder; e.IsActive = r.IsActive;
                await db.SaveChangesAsync(ct);
                return new LocationDto(e.Id, e.CountryId, e.Name, e.Code, e.SortOrder, e.IsActive, await db.GeoDistricts.CountAsync(s => s.StateId == e.Id, ct));
            }
            case "districts":
            {
                var parent = r.ParentId ?? throw new AppException("Choose the state.");
                if (!await db.GeoStates.AnyAsync(x => x.Id == parent, ct)) throw AppException.NotFound("State");
                if (await db.GeoDistricts.AnyAsync(x => x.StateId == parent && x.Name == name && x.Id != id, ct)) throw AppException.Conflict(Dup(" in this state"));
                var e = id == null ? db.GeoDistricts.Add(new GeoDistrict()).Entity : await db.GeoDistricts.FindAsync([id], ct) ?? throw AppException.NotFound("District");
                if (id != null && e.StateId != parent && await db.GeoCities.AnyAsync(x => x.DistrictId == e.Id, ct)) throw new AppException("This district has cities. Move or remove them before changing its state.", 409);
                e.StateId = parent; e.Name = name; e.SortOrder = r.SortOrder; e.IsActive = r.IsActive;
                await db.SaveChangesAsync(ct);
                return new LocationDto(e.Id, e.StateId, e.Name, null, e.SortOrder, e.IsActive, await db.GeoCities.CountAsync(s => s.DistrictId == e.Id, ct));
            }
            case "cities":
            {
                var parent = r.ParentId ?? throw new AppException("Choose the district.");
                if (!await db.GeoDistricts.AnyAsync(x => x.Id == parent, ct)) throw AppException.NotFound("District");
                if (await db.GeoCities.AnyAsync(x => x.DistrictId == parent && x.Name == name && x.Id != id, ct)) throw AppException.Conflict(Dup(" in this district"));
                var e = id == null ? db.GeoCities.Add(new GeoCity()).Entity : await db.GeoCities.FindAsync([id], ct) ?? throw AppException.NotFound("City");
                if (id != null && e.DistrictId != parent && await db.ServiceAreas.AnyAsync(x => x.CityId == e.Id, ct)) throw new AppException("A service area uses this city. Change the service area first.", 409);
                e.DistrictId = parent; e.Name = name; e.SortOrder = r.SortOrder; e.IsActive = r.IsActive;
                await db.SaveChangesAsync(ct);
                return new LocationDto(e.Id, e.DistrictId, e.Name, null, e.SortOrder, e.IsActive, await db.ServiceAreas.CountAsync(s => s.CityId == e.Id, ct));
            }
            default: throw AppException.NotFound("Location type");
        }
    }
}
