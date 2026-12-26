using Microsoft.AspNetCore.Identity;

namespace CineCalendar.Data;

/// <summary>Someone who can sign in. The user name is the email address.</summary>
public class AppUser : IdentityUser<Guid>
{
    public AppUser() => Id = Guid.CreateVersion7();
}
