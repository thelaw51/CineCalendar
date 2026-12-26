using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

using CineCalendar.Data;

namespace CineCalendar.Accounts;

/// <summary>
/// Reads and changes how people sign in. Read from the database each time, so a change from the command line, which
/// runs as a separate process, applies at once.
/// </summary>
public sealed class SignInModes(IDbContextFactory<AppDbContext> databases, OidcOptions oidc)
{
    public async Task<SignInMode> GetAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var mode = await db.Settings.Where(s => s.Id == AppSettings.SingletonId).Select(s => (SignInMode?)s.SignInMode).FirstOrDefaultAsync(cancellationToken) ?? SignInMode.PasswordOrExternal;

        // Without a provider nobody could sign in at all.
        return mode == SignInMode.ExternalOnly && !oidc.IsConfigured ? SignInMode.PasswordOrExternal : mode;
    }

    public async Task SaveAsync(SignInMode mode, CancellationToken cancellationToken = default)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var settings = await db.Settings.FirstOrDefaultAsync(s => s.Id == AppSettings.SingletonId, cancellationToken) ?? db.Settings.Add(new AppSettings()).Entity;
        settings.SignInMode = mode;
        await db.SaveChangesAsync(cancellationToken);
    }
}

internal sealed class SignedInOrOffRequirement : IAuthorizationRequirement;

/// <summary>Lets a request through if someone is signed in, or if sign-in is turned off.</summary>
internal sealed class SignedInOrOffHandler(SignInModes modes) : AuthorizationHandler<SignedInOrOffRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SignedInOrOffRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true || await modes.GetAsync() == SignInMode.Off)
        {
            context.Succeed(requirement);
        }
    }
}
