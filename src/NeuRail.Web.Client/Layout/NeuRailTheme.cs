using MudBlazor;

namespace NeuRail.Web.Client.Layout;

/// <summary>
/// NeuRail's own look: its colours in a light and a dark palette (the owner's Figma design, Q10), and the system font
/// stack. No web fonts are loaded, so the strict CSP holds and nothing calls out to a font service. Text and icons on
/// the coloured buttons, and the error red on surfaces, keep the WCAG contrast minimums in both palettes: the dark
/// palette's light colours carry dark text, and the light palette's red is a shade darker than MudBlazor's.
/// </summary>
public static class NeuRailTheme
{
    /// <summary>The theme every page uses; <see cref="NeuRailProviders"/> picks the light or dark palette.</summary>
    public static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#5B3FD1",
            Secondary = "#0F9D8A",
            Error = "#D32F2F",
            AppbarBackground = "#FFFFFF",
            AppbarText = "#1F2335",
            Background = "#F7F7FB",
            Surface = "#FFFFFF",
            DrawerBackground = "#FFFFFF",
            DrawerText = "#1F2335",
            DrawerIcon = "#6B6F85",
            TextPrimary = "#1F2335",
            TextSecondary = "#6B6F85",
            LinesDefault = "#E4E4EC",
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#9D8CF2",
            PrimaryContrastText = "#12131C",
            Secondary = "#3CC7B4",
            SecondaryContrastText = "#12131C",
            AppbarBackground = "#1B1D2A",
            AppbarText = "#E6E7EF",
            DrawerBackground = "#1B1D2A",
            DrawerText = "#E3E4EC",
            DrawerIcon = "#9A9DB0",
            Background = "#12131C",
            Surface = "#1E2030",
            TextPrimary = "#E3E4EC",
            TextSecondary = "#9A9DB0",
            LinesDefault = "#2C2F42",
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["system-ui", "-apple-system", "Segoe UI", "Roboto", "Helvetica Neue", "Arial", "sans-serif"],
            },
        },
    };
}
