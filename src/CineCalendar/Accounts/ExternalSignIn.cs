using System.Security.Claims;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

using CineCalendar.Data;

namespace CineCalendar.Accounts;

/// <summary>
/// Finishes a Pocket ID sign-in. It never creates an account: the first time, a verified email must match a user made
/// with <c>users add</c>, and after that the provider's own user ID is what counts.
/// </summary>
public sealed partial class ExternalSignIn(SignInManager<AppUser> signIn, UserManager<AppUser> users, ILogger<ExternalSignIn> logger)
{
    public const string EmailVerifiedClaim = "email_verified";

    public async Task<bool> CompleteAsync()
    {
        if (await signIn.GetExternalLoginInfoAsync() is not { } login)
        {
            return false;
        }

        if (await users.FindByLoginAsync(login.LoginProvider, login.ProviderKey) is not { } user)
        {
            var email = login.Principal.FindFirstValue("email");
            var verified = bool.TryParse(login.Principal.FindFirstValue(EmailVerifiedClaim), out var value) && value;
            if (string.IsNullOrEmpty(email) || !verified || await users.FindByEmailAsync(email) is not { } match)
            {
                LogNoAccount(verified);
                return false;
            }

            // One provider user per account, so a second one can't get in later by taking on the same email.
            if ((await users.GetLoginsAsync(match)).Any(l => l.LoginProvider == login.LoginProvider)
                || !(await users.AddLoginAsync(match, login)).Succeeded)
            {
                return false;
            }

            user = match;
        }

        // Not blocked by a password lockout: guessing passwords shouldn't lock the owner out of Pocket ID too.
        await signIn.SignInAsync(user, isPersistent: true, login.LoginProvider);
        await signIn.Context.SignOutAsync(IdentityConstants.ExternalScheme);
        return true;
    }

    [LoggerMessage(LogLevel.Warning, "An external sign-in matched no account (email verified: {Verified})")]
    private partial void LogNoAccount(bool verified);
}

internal static partial class ExternalSignInLog
{
    [LoggerMessage(LogLevel.Warning, "External sign-in failed")]
    public static partial void LogExternalFailure(this ILogger logger, Exception? exception);
}
