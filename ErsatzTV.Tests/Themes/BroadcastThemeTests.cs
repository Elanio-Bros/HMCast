using System.Linq;
using ErsatzTV.Themes;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Themes;

[TestFixture]
public class BroadcastThemeTests
{
    [Test]
    public void BroadcastTheme_Should_Have_Dark_Palette_Configured()
    {
        var theme = BroadcastTheme.Theme;
        theme.ShouldNotBeNull();
        theme.PaletteDark.ShouldNotBeNull();

        theme.PaletteDark.Background.Value.ToUpperInvariant().ShouldStartWith("#0E1117");
        theme.PaletteDark.BackgroundGray.Value.ToUpperInvariant().ShouldStartWith("#12151D");
        theme.PaletteDark.Surface.Value.ToUpperInvariant().ShouldStartWith("#1A1E29");
        theme.PaletteDark.DrawerBackground.Value.ToUpperInvariant().ShouldStartWith("#12151D");
        theme.PaletteDark.AppbarBackground.Value.ToUpperInvariant().ShouldStartWith("#0E1117");
        theme.PaletteDark.Divider.Value.ToUpperInvariant().ShouldStartWith("#2A2F3D");
        theme.PaletteDark.TableLines.Value.ToUpperInvariant().ShouldStartWith("#2A2F3D");
        theme.PaletteDark.Primary.Value.ToUpperInvariant().ShouldStartWith("#2196F3");
        theme.PaletteDark.Secondary.Value.ToUpperInvariant().ShouldStartWith("#26A69A");
        theme.PaletteDark.Tertiary.Value.ToUpperInvariant().ShouldStartWith("#00E676");
        theme.PaletteDark.Info.Value.ToUpperInvariant().ShouldStartWith("#00B0FF");
        theme.PaletteDark.Success.Value.ToUpperInvariant().ShouldStartWith("#00C853");
        theme.PaletteDark.Warning.Value.ToUpperInvariant().ShouldStartWith("#FFB300");
        theme.PaletteDark.Error.Value.ToUpperInvariant().ShouldStartWith("#D50000");
        ((int)theme.PaletteDark.TextPrimary.R).ShouldBe(255);
        ((int)theme.PaletteDark.TextPrimary.G).ShouldBe(255);
        ((int)theme.PaletteDark.TextPrimary.B).ShouldBe(255);
        ((int)theme.PaletteDark.TextPrimary.A).ShouldBeInRange(230, 240);

        ((int)theme.PaletteDark.TextSecondary.R).ShouldBe(255);
        ((int)theme.PaletteDark.TextSecondary.G).ShouldBe(255);
        ((int)theme.PaletteDark.TextSecondary.B).ShouldBe(255);
        ((int)theme.PaletteDark.TextSecondary.A).ShouldBeInRange(175, 185);

        ((int)theme.PaletteDark.TextDisabled.R).ShouldBe(255);
        ((int)theme.PaletteDark.TextDisabled.G).ShouldBe(255);
        ((int)theme.PaletteDark.TextDisabled.B).ShouldBe(255);
        ((int)theme.PaletteDark.TextDisabled.A).ShouldBeInRange(90, 100);

        ((int)theme.PaletteDark.ActionDefault.R).ShouldBe(255);
        ((int)theme.PaletteDark.ActionDefault.G).ShouldBe(255);
        ((int)theme.PaletteDark.ActionDefault.B).ShouldBe(255);
        ((int)theme.PaletteDark.ActionDefault.A).ShouldBeInRange(200, 210);

        ((int)theme.PaletteDark.ActionDisabled.R).ShouldBe(255);
        ((int)theme.PaletteDark.ActionDisabled.G).ShouldBe(255);
        ((int)theme.PaletteDark.ActionDisabled.B).ShouldBe(255);
        ((int)theme.PaletteDark.ActionDisabled.A).ShouldBeInRange(70, 80);

        theme.PaletteDark.White.Value.ToUpperInvariant().ShouldStartWith("#FFFFFF");
    }

    [Test]
    public void BroadcastTheme_Should_Have_Light_Palette_Configured()
    {
        var theme = BroadcastTheme.Theme;
        theme.ShouldNotBeNull();
        theme.PaletteLight.ShouldNotBeNull();

        theme.PaletteLight.Primary.Value.ToUpperInvariant().ShouldStartWith("#2196F3");
        theme.PaletteLight.Secondary.Value.ToUpperInvariant().ShouldStartWith("#26A69A");
        theme.PaletteLight.Tertiary.Value.ToUpperInvariant().ShouldStartWith("#00E676");
        theme.PaletteLight.Info.Value.ToUpperInvariant().ShouldStartWith("#00B0FF");
        theme.PaletteLight.Success.Value.ToUpperInvariant().ShouldStartWith("#00C853");
        theme.PaletteLight.Warning.Value.ToUpperInvariant().ShouldStartWith("#FFB300");
        theme.PaletteLight.Error.Value.ToUpperInvariant().ShouldStartWith("#D50000");
    }

    [Test]
    public void BroadcastTheme_Should_Have_Typography_Configured()
    {
        var theme = BroadcastTheme.Theme;
        theme.ShouldNotBeNull();
        theme.Typography.ShouldNotBeNull();

        var expectedFonts = new[] { "Inter", "Roboto", "Helvetica Neue", "Arial", "sans-serif" };

        theme.Typography.Default.FontFamily.ShouldBe(expectedFonts);
        theme.Typography.Body1.FontFamily.ShouldBe(expectedFonts);
        theme.Typography.Body2.FontFamily.ShouldBe(expectedFonts);
        theme.Typography.H1.FontFamily.ShouldBe(expectedFonts);
        theme.Typography.H6.FontFamily.ShouldBe(expectedFonts);
        theme.Typography.Button.FontFamily.ShouldBe(expectedFonts);
        theme.Typography.Caption.FontFamily.ShouldBe(expectedFonts);
    }
}
