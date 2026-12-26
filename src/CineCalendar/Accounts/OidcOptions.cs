namespace CineCalendar.Accounts;

/// <summary>An optional OpenID Connect provider, from the <c>Oidc</c> section. Off until these are set.</summary>
public sealed class OidcOptions
{
    public const string Section = "Oidc";
    public const string Scheme = "oidc";

    /// <summary>The provider's base address, such as <c>https://id.example.com</c>.</summary>
    public string? Authority { get; set; }

    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Shown on the button: "Continue with ...".</summary>
    public string DisplayName { get; set; } = "Pocket ID";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(ClientId);
}
