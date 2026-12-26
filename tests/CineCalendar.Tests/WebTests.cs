using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

using CineCalendar.Accounts;
using CineCalendar.Data;

using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CineCalendar.Tests;

/// <summary>The whole app over HTTP: who gets in, and what the pages need for a phone.</summary>
public sealed partial class WebTests : IDisposable
{
    private const string Email = "you@example.com";
    private const string Password = "a long enough password";

    private readonly string _data = Directory.CreateTempSubdirectory("cinecalendar-").FullName;
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    [Fact]
    public async Task Pages_need_a_sign_in_but_the_icon_and_manifest_dont()
    {
        var client = await StartAsync();
        foreach (var path in new[] { "/", "/cinemas", "/settings" })
        {
            var response = await client.GetAsync(path, Token);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("/account/login", response.Headers.Location!.ToString());
        }

        foreach (var path in new[] { "/account/login", "/manifest.webmanifest", "/icons/apple-touch-icon.png", "/icons/icon-192.png", "/icons/icon-512.png", "/app.css", "/health" })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path, Token)).StatusCode);
        }
    }

    [Fact]
    public async Task A_password_signs_in_and_stays_signed_in()
    {
        var client = await StartAsync();
        var wrong = await PostFormAsync(client, "/account/login", "login", new() { ["Input.Email"] = Email, ["Input.Password"] = "not the password" });
        Assert.Contains("Email or password is incorrect", await wrong.Content.ReadAsStringAsync(Token));

        var response = await SignInAsync(client);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("cinecalendar.auth=", StringComparison.Ordinal));
        Assert.Contains("expires=", cookie);
        Assert.Contains("httponly", cookie);

        var page = await client.GetStringAsync("/", Token);
        Assert.Contains("viewport-fit=cover", page);
        Assert.Contains("<style media=\"(prefers-color-scheme: dark)\"", page);
        Assert.Contains("--mud-native-html-color-scheme: dark", page);
        Assert.DoesNotContain("blazor.web.js", page);
        Assert.Contains("No API token is set", page);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var client = await StartAsync();
        for (var i = 0; i < AccountSetup.MaxFailedAccessAttempts; i++)
        {
            await PostFormAsync(client, "/account/login", "login", new() { ["Input.Email"] = Email, ["Input.Password"] = "wrong" });
        }

        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(client)).StatusCode);
    }

    [Fact]
    public async Task Forms_need_an_antiforgery_token()
    {
        var client = await StartAsync();
        await SignInAsync(client);
        foreach (var (path, form) in new[] { ("/cinemas/choose", new Dictionary<string, string> { ["id"] = "92" }), ("/settings", new() { ["_handler"] = "sign-in-mode", ["Input.Mode"] = "Off" }) })
        {
            using var content = new FormUrlEncodedContent(form);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path, content, Token)).StatusCode);
        }
    }

    [Fact]
    public async Task Sign_in_can_be_turned_off_and_back_on()
    {
        var client = await StartAsync();
        await SignInAsync(client);
        var saved = await SetModeAsync(client, SignInMode.Off);
        Assert.EndsWith("/settings?Saved=true", saved.Headers.Location!.ToString());

        var stranger = NewClient(_factories[^1]);
        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync("/", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await stranger.GetAsync("/account/login", Token)).StatusCode);

        await SetModeAsync(stranger, SignInMode.PasswordOrExternal);
        Assert.Equal(HttpStatusCode.Redirect, (await stranger.GetAsync("/", Token)).StatusCode);
    }

    [Fact]
    public async Task A_signed_out_visitor_cant_change_the_mode()
    {
        var client = await StartAsync();
        var response = await client.GetAsync("/settings", Token);
        Assert.Contains("/account/login", response.Headers.Location!.ToString());
        Assert.Equal(SignInMode.PasswordOrExternal, await _factories[^1].Services.GetRequiredService<SignInModes>().GetAsync(Token));
    }

    [Fact]
    public async Task Pocket_id_signs_in_an_existing_user_and_can_then_be_the_only_way()
    {
        using var provider = new FakeProvider();
        var client = await StartAsync(provider);

        // Refused until Pocket ID has been used once, so nobody locks themselves out.
        await SignInAsync(client);
        Assert.Contains("once first", await (await SetModeAsync(client, SignInMode.ExternalOnly)).Content.ReadAsStringAsync(Token));

        client = NewClient(_factories[^1]);
        Assert.Equal("/", await SignInWithPocketIdAsync(client, provider));
        Assert.Equal(HttpStatusCode.Redirect, (await SetModeAsync(client, SignInMode.ExternalOnly)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/", Token)).StatusCode);

        var other = NewClient(_factories[^1]);
        var page = await other.GetStringAsync("/account/login", Token);
        Assert.Contains("Continue with Pocket ID", page);
        Assert.DoesNotContain("type=\"password\"", page);

        // Posting the hidden password form anyway doesn't work.
        await _factories[^1].Services.GetRequiredService<SignInModes>().SaveAsync(SignInMode.PasswordOrExternal, Token);
        var form = await FormAsync(other, "/account/login", "login", new() { ["Input.Email"] = Email, ["Input.Password"] = Password });
        await _factories[^1].Services.GetRequiredService<SignInModes>().SaveAsync(SignInMode.ExternalOnly, Token);
        await other.PostAsync("/account/login", form, Token);
        Assert.Equal(HttpStatusCode.Redirect, (await other.GetAsync("/", Token)).StatusCode);

        // Once linked, the provider's user ID is what counts, not the email.
        provider.Email = "changed@example.com";
        Assert.Equal("/", await SignInWithPocketIdAsync(NewClient(_factories[^1]), provider));

        // A different Pocket ID user with the same verified email is refused, until a password reset clears the link.
        (provider.Email, provider.Subject) = (Email, "user-2");
        Assert.Equal("/account/login?Problem=no-account", await SignInWithPocketIdAsync(NewClient(_factories[^1]), provider));
        await using var scope = _factories[^1].Services.CreateAsyncScope();
        Assert.True((await scope.ServiceProvider.GetRequiredService<UserAdmin>().ResetPasswordAsync(Email, Password)).Succeeded);
        Assert.Equal("/", await SignInWithPocketIdAsync(NewClient(_factories[^1]), provider));
    }

    [Theory]
    [InlineData("stranger@example.com", true)]
    [InlineData(Email, false)]
    public async Task Pocket_id_refuses_unknown_or_unverified_emails(string email, bool verified)
    {
        using var provider = new FakeProvider { Email = email, Verified = verified };
        var client = await StartAsync(provider);
        Assert.Equal("/account/login?Problem=no-account", await SignInWithPocketIdAsync(client, provider));
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/", Token)).StatusCode);
    }

    [Fact]
    public async Task Pocket_id_only_falls_back_to_passwords_if_its_settings_are_removed()
    {
        var client = await StartAsync();
        await _factories[^1].Services.GetRequiredService<SignInModes>().SaveAsync(SignInMode.ExternalOnly, Token);
        Assert.Equal(HttpStatusCode.Redirect, (await SignInAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/", Token)).StatusCode);
    }

    public void Dispose()
    {
        _factories.ForEach(f => f.Dispose());
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_data, recursive: true);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<HttpClient> StartAsync(FakeProvider? provider = null)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");
            web.UseSetting("DataDirectory", _data);
            web.UseSetting("Showtimes:ApiToken", "");
            if (provider is not null)
            {
                web.UseSetting("Oidc:Authority", FakeProvider.Issuer);
                web.UseSetting("Oidc:ClientId", FakeProvider.ClientId);
                web.UseSetting("Oidc:ClientSecret", "secret");
                web.ConfigureTestServices(s => s.Configure<OpenIdConnectOptions>(OidcOptions.Scheme, o => o.BackchannelHttpHandler = provider));
            }
        });
        _factories.Add(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.True((await scope.ServiceProvider.GetRequiredService<UserAdmin>().CreateAsync(Email, Password)).Succeeded);
        return NewClient(factory);
    }

    private static HttpClient NewClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client) =>
        PostFormAsync(client, "/account/login", "login", new() { ["Input.Email"] = Email, ["Input.Password"] = Password });

    private static Task<HttpResponseMessage> SetModeAsync(HttpClient client, SignInMode mode) =>
        PostFormAsync(client, "/settings", "sign-in-mode", new() { ["Input.Mode"] = mode.ToString() });

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, string handler, Dictionary<string, string> fields) =>
        await client.PostAsync(path, await FormAsync(client, path, handler, fields), Token);

    private static async Task<FormUrlEncodedContent> FormAsync(HttpClient client, string path, string handler, Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync(path, Token);
        fields["__RequestVerificationToken"] = AntiforgeryToken().Match(page).Groups[1].Value;
        fields["_handler"] = handler;
        return new FormUrlEncodedContent(fields);
    }

    /// <summary>Follows the whole round trip and returns where it ends.</summary>
    private static async Task<string> SignInWithPocketIdAsync(HttpClient client, FakeProvider provider)
    {
        var challenge = await PostFormAsync(client, "/account/login", "", new() { ["returnUrl"] = "/" }, "/account/external");
        var query = HttpUtility.ParseQueryString(challenge.Headers.Location!.Query);
        Assert.Equal("https://localhost/signin-oidc", query["redirect_uri"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        provider.Nonce = query["nonce"];

        var back = await client.GetAsync($"/signin-oidc?code=abc&state={Uri.EscapeDataString(query["state"]!)}", Token);
        Assert.StartsWith("/account/external-callback", back.Headers.Location!.ToString());
        return (await client.GetAsync(back.Headers.Location, Token)).Headers.Location!.ToString();
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string page, string handler, Dictionary<string, string> fields, string target) =>
        await client.PostAsync(target, await FormAsync(client, page, handler, fields), Token);

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    /// <summary>Just enough of an OpenID Connect provider for the server-to-server half of a sign-in.</summary>
    private sealed class FakeProvider : HttpMessageHandler
    {
        public const string Issuer = "https://id.example.com";
        public const string ClientId = "cinecalendar";

        private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };

        public string Email { get; set; } = WebTests.Email;
        public string Subject { get; set; } = "user-1";
        public bool Verified { get; set; } = true;
        public string? Nonce { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            object body = request.RequestUri!.AbsolutePath switch
            {
                "/.well-known/openid-configuration" => new
                {
                    issuer = Issuer,
                    authorization_endpoint = Issuer + "/authorize",
                    token_endpoint = Issuer + "/token",
                    userinfo_endpoint = Issuer + "/userinfo",
                    jwks_uri = Issuer + "/jwks",
                },
                "/jwks" => new { keys = new[] { PublicKey() } },
                "/token" => new { access_token = "access", token_type = "Bearer", id_token = IdToken() },
                "/userinfo" => new { sub = Subject, email = Email, email_verified = Verified },
                _ => throw new InvalidOperationException(request.RequestUri.ToString()),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json"),
            });
        }

        private object PublicKey()
        {
            var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(_key);
            return new { kty = jwk.Kty, kid = jwk.Kid, use = "sig", n = jwk.N, e = jwk.E };
        }

        private string IdToken() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = ClientId,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Subject = new ClaimsIdentity([new Claim("sub", Subject), new Claim("nonce", Nonce!)]),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
    }
}
