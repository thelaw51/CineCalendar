using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

using CineCalendar.Data;

namespace CineCalendar.Accounts;

/// <summary>Password sign-in with .NET Identity, plus Pocket ID (or any OpenID Connect provider) when configured.</summary>
public static class AccountSetup
{
    public const int MaxFailedAccessAttempts = 5;
    public const int MinimumPasswordLength = 12;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>Long, and renewed by use, so the home screen icon rarely asks.</summary>
    public static readonly TimeSpan StaySignedInFor = TimeSpan.FromDays(90);

    public static void AddAccounts(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddScoped<UserAdmin>().AddScoped<ExternalSignIn>().AddSingleton<SignInModes>();
        services.AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = MaxFailedAccessAttempts;
                options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;

                // Length only: composition rules push people towards predictable passwords.
                options.Password.RequiredLength = MinimumPasswordLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager();

        var authentication = services.AddAuthentication(IdentityConstants.ApplicationScheme);
        authentication.AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "cinecalendar.auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.LoginPath = "/account/login";
            options.AccessDeniedPath = "/account/login";
            options.ExpireTimeSpan = StaySignedInFor;
            options.SlidingExpiration = true;
        });

        // A password reset signs out other sessions within this time.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));

        // Every endpoint needs a signed-in user, or sign-in turned off, unless it opts out.
        services.AddSingleton<IAuthorizationHandler, SignedInOrOffHandler>();
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().AddRequirements(new SignedInOrOffRequirement()).Build());

        var oidc = builder.Configuration.GetSection(OidcOptions.Section).Get<OidcOptions>() ?? new OidcOptions();
        services.AddSingleton(oidc);
        if (oidc.IsConfigured)
        {
            AddPocketId(authentication, oidc);
        }
    }

    private static void AddPocketId(AuthenticationBuilder authentication, OidcOptions oidc) =>
        authentication.AddOpenIdConnect(OidcOptions.Scheme, oidc.DisplayName, options =>
        {
            options.SignInScheme = IdentityConstants.ExternalScheme;
            options.Authority = oidc.Authority;
            options.ClientId = oidc.ClientId;
            options.ClientSecret = oidc.ClientSecret;
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.UsePkce = true;

            // Coming back as a plain link (not a cross-site form post) lets these cookies be Lax.
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.NonceCookie.SameSite = SameSiteMode.Lax;

            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.Scope.Add("email");
            options.MapInboundClaims = false;
            options.GetClaimsFromUserInfoEndpoint = true;
            options.ClaimActions.MapUniqueJsonKey(ExternalSignIn.EmailVerifiedClaim, ExternalSignIn.EmailVerifiedClaim);

            // Cancelling at Pocket ID, or a sign-in left open too long, lands on the sign-in page and not an error page.
            options.Events.OnRemoteFailure = context =>
            {
                context.HttpContext.RequestServices.GetRequiredService<ILogger<ExternalSignIn>>().LogExternalFailure(context.Failure);
                context.Response.Redirect("/account/login?Problem=external");
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });
}
