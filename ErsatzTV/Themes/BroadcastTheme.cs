using MudBlazor;

namespace ErsatzTV.Themes;

/// <summary>
/// MudBlazor theme escuro "Broadcast Control Center" com paleta e tipografia centralizadas.
/// </summary>
public static class BroadcastTheme
{
    public static readonly string[] BroadcastFontFamilies =
    [
        "Inter",
        "Roboto",
        "Helvetica Neue",
        "Arial",
        "sans-serif"
    ];

    public static readonly MudTheme Theme = new()
    {
        PaletteDark = new PaletteDark
        {
            Background = "#0E1117",
            BackgroundGray = "#12151D",
            Surface = "#1A1E29",
            DrawerBackground = "#12151D",
            DrawerText = "rgba(255, 255, 255, 0.80)",
            DrawerIcon = "rgba(255, 255, 255, 0.70)",
            AppbarBackground = "#0E1117",
            AppbarText = "rgba(255, 255, 255, 0.92)",
            Divider = "#2A2F3D",
            LinesDefault = "#2A2F3D",
            LinesInputs = "#2A2F3D",
            TableLines = "#2A2F3D",
            TableHover = "rgba(255, 255, 255, 0.05)",
            Primary = "#2196F3",
            Secondary = "#26A69A",
            Tertiary = "#00E676",
            Info = "#00B0FF",
            Success = "#00C853",
            Warning = "#FFB300",
            Error = "#D50000",
            TextPrimary = "rgba(255, 255, 255, 0.92)",
            TextSecondary = "rgba(255, 255, 255, 0.70)",
            TextDisabled = "rgba(255, 255, 255, 0.38)",
            ActionDefault = "rgba(255, 255, 255, 0.80)",
            ActionDisabled = "rgba(255, 255, 255, 0.30)",
            White = "#FFFFFF"
        },
        PaletteLight = new PaletteLight
        {
            Background = "#F5F5F5",
            BackgroundGray = "#EEEEEE",
            Surface = "#FFFFFF",
            DrawerBackground = "#FFFFFF",
            DrawerText = "#424242",
            DrawerIcon = "#424242",
            AppbarBackground = "#ECEFF1",
            AppbarText = "#424242",
            Divider = "rgba(0, 0, 0, 0.12)",
            LinesDefault = "rgba(0, 0, 0, 0.12)",
            LinesInputs = "rgba(0, 0, 0, 0.12)",
            TableLines = "rgba(0, 0, 0, 0.08)",
            TableHover = "rgba(0, 0, 0, 0.02)",
            Primary = "#2196F3",
            Secondary = "#26A69A",
            Tertiary = "#00E676",
            Info = "#00B0FF",
            Success = "#00C853",
            Warning = "#FFB300",
            Error = "#D50000",
            TextPrimary = "#212121",
            TextSecondary = "rgba(0, 0, 0, 0.7)",
            TextDisabled = "rgba(0, 0, 0, 0.5)",
            ActionDefault = "#546E7A",
            ActionDisabled = "rgba(0, 0, 0, 0.3)"
        },
        Typography = CreateTypography()
    };

    private static Typography CreateTypography()
    {
        return new Typography
        {
            Default = new DefaultTypography { FontFamily = BroadcastFontFamilies },
            H1 = new H1Typography { FontFamily = BroadcastFontFamilies },
            H2 = new H2Typography { FontFamily = BroadcastFontFamilies },
            H3 = new H3Typography { FontFamily = BroadcastFontFamilies },
            H4 = new H4Typography { FontFamily = BroadcastFontFamilies },
            H5 = new H5Typography { FontFamily = BroadcastFontFamilies },
            H6 = new H6Typography { FontFamily = BroadcastFontFamilies },
            Subtitle1 = new Subtitle1Typography { FontFamily = BroadcastFontFamilies },
            Subtitle2 = new Subtitle2Typography { FontFamily = BroadcastFontFamilies },
            Body1 = new Body1Typography { FontFamily = BroadcastFontFamilies },
            Body2 = new Body2Typography { FontFamily = BroadcastFontFamilies },
            Button = new ButtonTypography { FontFamily = BroadcastFontFamilies },
            Caption = new CaptionTypography { FontFamily = BroadcastFontFamilies },
            Overline = new OverlineTypography { FontFamily = BroadcastFontFamilies }
        };
    }
}
