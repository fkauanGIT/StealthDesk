using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Onboarding;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Web.Server.Permissions;
using StealthDesk.Web.Server.Persistence;

namespace StealthDesk.Web.Server.Onboarding;

/// <summary>The getting-started progress the devices page ticks off while a tenant is still setting up.</summary>
public static class OnboardingEndpoints
{
  public static IEndpointRouteBuilder MapOnboardingEndpoints(this IEndpointRouteBuilder endpoints)
  {
    endpoints.MapGet(Routes.Onboarding, (Guid? tenantId, ClaimsPrincipal caller, StealthDeskDb db, CancellationToken cancellationToken) =>
        Principal.From(caller) is { } actor && actor.TenantFor(tenantId ?? Guid.Empty) is { } tenant
          ? StatusAsync(db, tenant, cancellationToken)
          : Task.FromResult(Results.Forbid()))
      // Shown on the devices page, so it rides the same right that opens the page.
      .RequireAuthorization(PermissionPolicies.For(PermissionNames.DeviceRead));

    return endpoints;
  }

  // Each step counts as done at the first sign of it, so the page can tick it off without any extra click.
  private static async Task<IResult> StatusAsync(StealthDeskDb db, Guid tenant, CancellationToken cancellationToken)
  {
    var hasDevice =
      await db.Devices.IgnoreQueryFilters().AnyAsync(x => x.TenantId == tenant, cancellationToken)
      || await db.InstallerKeys.IgnoreQueryFilters().AnyAsync(x => x.TenantId == tenant, cancellationToken);

    // An invite is deleted once accepted, so a team that's already formed shows only as a second member.
    var hasTeam =
      await db.TenantInvites.IgnoreQueryFilters().AnyAsync(x => x.TenantId == tenant, cancellationToken)
      || await db.Users.IgnoreQueryFilters().Where(x => x.TenantId == tenant).Take(2).CountAsync(cancellationToken) > 1;

    // Registration seeds the owner's own presets, so a real decision shows as access given to a second principal.
    var hasPermissions =
      await db.PermissionAssignments.IgnoreQueryFilters()
        .Where(x => x.OwningTenantId == tenant)
        .Select(x => x.PrincipalId)
        .Distinct()
        .Take(2)
        .CountAsync(cancellationToken) > 1;

    return Results.Ok(new OnboardingStatus { HasDevice = hasDevice, HasTeam = hasTeam, HasPermissions = hasPermissions });
  }
}
