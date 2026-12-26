using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

using CineCalendar.Data;
using CineCalendar.Services;

namespace CineCalendar.Accounts;

/// <summary>The trip to Pocket ID and back. Mapped only when a provider is configured.</summary>
internal static class ExternalSignInEndpoints
{
    public static void MapExternalSignIn(this IEndpointRouteBuilder app)
    {
        // Binding a form field makes ASP.NET Core check the antiforgery token.
        app.MapPost("/account/external", ([FromForm] string? returnUrl, SignInManager<AppUser> signIn) =>
        {
            var back = "/account/external-callback?returnUrl=" + Uri.EscapeDataString(ReturnUrls.LocalOrHome(returnUrl));
            return Results.Challenge(signIn.ConfigureExternalAuthenticationProperties(OidcOptions.Scheme, back), [OidcOptions.Scheme]);
        }).AllowAnonymous();

        app.MapGet("/account/external-callback", async (string? returnUrl, ExternalSignIn external) =>
            Results.LocalRedirect(await external.CompleteAsync() ? ReturnUrls.LocalOrHome(returnUrl) : "/account/login?Problem=no-account"))
            .AllowAnonymous();
    }
}
