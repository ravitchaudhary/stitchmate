using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using StitchMate.Application.Common;

namespace StitchMate.API.Infrastructure;

/// <summary>
/// Protects an endpoint by what the caller's role may do, not by the role's name. Several permissions mean "any of these";
/// a token written <c>role:Customer</c> additionally lets that role through (for endpoints shared with an app role).
/// </summary>
public class PermissionAttribute : AuthorizeAttribute
{
    public const string Prefix = "perm:";
    public PermissionAttribute(params string[] anyOf)
    {
        foreach (var t in anyOf)
            if (!t.StartsWith("role:") && PermissionCatalog.Find(t) == null) throw new ArgumentException($"Unknown permission '{t}'.");
        Policy = Prefix + string.Join('|', anyOf);
    }
}

public class PermissionRequirement(string[] anyOf) : IAuthorizationRequirement
{
    public string[] AnyOf { get; } = anyOf;
}

public class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(PermissionAttribute.Prefix)) return await base.GetPolicyAsync(policyName);
        return new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(policyName[PermissionAttribute.Prefix.Length..].Split('|'))).Build();
    }
}

/// <summary>Uses the person's current role and status from the database, so a demotion or deactivation applies within seconds instead of when their access token expires.</summary>
public class PermissionHandler(IPermissionService perms) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement req)
    {
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return;
        var ct = (context.Resource as HttpContext)?.RequestAborted ?? default;
        var live = await perms.LiveUserAsync(id, ct);
        if (live is not { Active: true }) return;
        var role = live.Value.Role;
        var has = await perms.ForRoleAsync(role, ct);
        if (req.AnyOf.Any(t => t.StartsWith("role:") ? t[5..] == role.ToString() : has.Contains(t))) context.Succeed(req);
    }
}
