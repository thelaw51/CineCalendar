using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

using MudBlazor;

namespace CineCalendar.Services;

/// <summary>The app's colours and type. The header is dark in both modes, because iOS draws white status bar text on it.</summary>
public static class AppTheme
{
    /// <summary>Also in the manifest and the icon.</summary>
    public const string HeaderColour = "#211a33";

    private static readonly string[] SystemFont = ["-apple-system", "BlinkMacSystemFont", "Segoe UI", "Roboto", "Helvetica Neue", "sans-serif"];

    public static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#5b3fa6",
            Secondary = "#8a5a00",
            AppbarBackground = HeaderColour,
            AppbarText = "#ffffff",
            Background = "#f6f4fa",
            Surface = "#ffffff",
            TextPrimary = "#1e1930",
            TextSecondary = "#5d5673",
            LinesDefault = "#ddd7ea",
            Divider = "#ddd7ea",
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#bda7ff",
            PrimaryContrastText = "#1a1429",
            Secondary = "#ffc65c",
            AppbarBackground = HeaderColour,
            AppbarText = "#ffffff",
            Background = "#120e1c",
            Surface = "#1d172b",
            TextPrimary = "#f0ecfa",
            TextSecondary = "#b3aac9",
            LinesDefault = "#393050",
            Divider = "#393050",
        },
        LayoutProperties = new LayoutProperties { DefaultBorderRadius = "12px" },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = SystemFont },
            H1 = new H1Typography { FontSize = "1.25rem", FontWeight = "700", LineHeight = "1.3" },
            H2 = new H2Typography { FontSize = "1.15rem", FontWeight = "700", LineHeight = "1.3" },
            H3 = new H3Typography { FontSize = "1.05rem", FontWeight = "650", LineHeight = "1.3" },
            Button = new ButtonTypography { TextTransform = "none", FontWeight = "600", FontSize = "0.95rem" },
        },
    };
}

/// <summary>
/// A theme provider that applies only when a media query matches. MudBlazor detects dark mode with JavaScript over a
/// live connection, which this app doesn't have, so both palettes are sent and the browser picks.
/// </summary>
public sealed class MediaThemeProvider : MudThemeProvider
{
    [Parameter, EditorRequired]
    public string Media { get; set; } = "";

    protected override void BuildRenderTree(RenderTreeBuilder __builder) =>
        __builder.AddMarkupContent(0, BuildTheme().Replace("<style ", $"<style media=\"{HtmlEncoder.Default.Encode(Media)}\" ", StringComparison.Ordinal));
}
