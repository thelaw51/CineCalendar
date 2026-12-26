using Microsoft.AspNetCore.Identity;

using CineCalendar.Data;

namespace CineCalendar.Accounts;

/// <summary>Creates users and resets passwords. There is no sign-up page, so the <c>users</c> command is the only way in.</summary>
public sealed class UserAdmin(UserManager<AppUser> users)
{
    public Task<IdentityResult> CreateAsync(string email, string password) =>
        users.CreateAsync(new AppUser { UserName = email, Email = email }, password);

    /// <summary>
    /// Sets a new password, clears any lockout, unlinks Pocket ID and changes the security stamp, which signs out existing
    /// sessions. A rejected password changes nothing.
    /// </summary>
    public async Task<IdentityResult> ResetPasswordAsync(string email, string password)
    {
        if (await users.FindByEmailAsync(email) is not { } user)
        {
            return IdentityResult.Failed(new IdentityError { Code = "UserNotFound", Description = $"No user has the email {email}." });
        }

        foreach (var validator in users.PasswordValidators)
        {
            var validation = await validator.ValidateAsync(users, user, password);
            if (!validation.Succeeded)
            {
                return validation;
            }
        }

        foreach (var login in await users.GetLoginsAsync(user))
        {
            var removed = await users.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
            if (!removed.Succeeded)
            {
                return removed;
            }
        }

        user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        return await users.UpdateSecurityStampAsync(user);
    }

    /// <summary>Signs out every session of every user within a few minutes.</summary>
    public async Task EndAllSessionsAsync()
    {
        foreach (var user in users.Users.ToList())
        {
            await users.UpdateSecurityStampAsync(user);
        }
    }
}
