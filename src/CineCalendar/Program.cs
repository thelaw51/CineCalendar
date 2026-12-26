using System.Globalization;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MudBlazor.Services;

using CineCalendar.Accounts;
using CineCalendar.Components;
using CineCalendar.Data;
using CineCalendar.Listings;
using CineCalendar.Services;
using CineCalendar.Showtimes;
using CineCalendar.Sync;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-GB");

// "users ..." manages accounts from a shell instead of starting the server. Its arguments aren't configuration.
var isUserCommand = args is [UserCommands.Name, ..];
var builder = WebApplication.CreateBuilder(isUserCommand ? [] : args);

// The database and the sign-in keys. /data in the container.
var dataDirectory = Directory.CreateDirectory(builder.Configuration["DataDirectory"] ?? ".local/data").FullName;

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<UkClock>();
builder.Services.AddDbContextFactory<AppDbContext>(options => options
    .UseSqlite($"Data Source={Path.Combine(dataDirectory, "cinecalendar.db")}")
    .AddInterceptors(new SqlitePragmaInterceptor()));

builder.Services.Configure<ShowtimesOptions>(builder.Configuration.GetSection(ShowtimesOptions.Section));
builder.Services.AddSingleton<RequestQuota>();
builder.Services.AddHttpClient<ShowtimesClient>((services, http) =>
    {
        http.BaseAddress = new Uri(services.GetRequiredService<IOptions<ShowtimesOptions>>().Value.BaseUrl.TrimEnd('/') + "/");
        http.Timeout = TimeSpan.FromSeconds(30);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CineCalendar/1.0");
    })
    // The sync keeps one client for the life of the app, so connections are renewed here to follow DNS changes.
    // No redirects: the token must never be sent on to another address.
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15), AllowAutoRedirect = false })
    .RedactLoggedHeaders(["Authorization"]);
builder.Services.AddSingleton<SyncSignal>();
builder.Services.AddSingleton<SyncRunner>();
if (!isUserCommand)
{
    builder.Services.AddHostedService<SyncService>();
}

builder.Services.AddSingleton<ListingsQuery>();
builder.Services.AddSingleton<CinemaDirectory>();
builder.Services.AddSingleton<SyncNotices>();

builder.AddAccounts();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddProxyNetworks(builder.Configuration);
builder.Services.AddDataProtection().SetApplicationName("CineCalendar").PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
builder.Services.AddMudServices();
builder.Services.AddRazorComponents();

var app = builder.Build();

await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
{
    await db.Database.MigrateAsync();
}

if (isUserCommand)
{
    return await UserCommands.RunAsync(app.Services, args);
}

// First, so the scheme is https before anything builds a redirect or sets a cookie.
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseSecurityHeaders();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// The sign-in page needs its CSS, iOS fetches the manifest and icons without cookies, and Docker never signs in.
app.MapStaticAssets().AllowAnonymous();
app.MapHealthChecks("/health").AllowAnonymous();
if (app.Services.GetRequiredService<OidcOptions>().IsConfigured)
{
    app.MapExternalSignIn();
}

app.MapPost("/cinemas/choose", async ([FromForm] int id, CinemaDirectory cinemas, HttpContext context) =>
{
    if (!await cinemas.RecordViewAsync(id, context.RequestAborted))
    {
        return Results.LocalRedirect("/cinemas");
    }

    CinemaCookie.Write(context, id);
    return Results.LocalRedirect("/");
});
app.MapRazorComponents<App>();

app.Run();
return 0;
