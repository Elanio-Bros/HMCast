using ErsatzTV.Application.ScreenLayouts;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.ScreenLayouts;

[TestFixture]
public class ScreenLayoutCoordinatesTests
{
    [Test]
    public void NormalizeCoordinates_AtTopLeftCorner_ReturnsZeroZero()
    {
        var (normX, normY) = ScreenLayoutCoordinates.NormalizeCoordinates(0, 0, 1920, 1080);

        normX.ShouldBe(0.0);
        normY.ShouldBe(0.0);
    }

    [Test]
    public void NormalizeCoordinates_AtCenter_ReturnsHalf()
    {
        var (normX, normY) = ScreenLayoutCoordinates.NormalizeCoordinates(960, 540, 1920, 1080);

        normX.ShouldBe(0.5, 0.0001);
        normY.ShouldBe(0.5, 0.0001);
    }

    [Test]
    public void NormalizeCoordinates_AtBottomRight_ReturnsOneOne()
    {
        var (normX, normY) = ScreenLayoutCoordinates.NormalizeCoordinates(1920, 1080, 1920, 1080);

        normX.ShouldBe(1.0);
        normY.ShouldBe(1.0);
    }

    [Test]
    public void NormalizeCoordinates_WhenExceedingUpperBounds_ClampsToOne()
    {
        var (normX, normY) = ScreenLayoutCoordinates.NormalizeCoordinates(2500, 1500, 1920, 1080);

        normX.ShouldBe(1.0);
        normY.ShouldBe(1.0);
    }

    [Test]
    public void NormalizeCoordinates_WhenNegative_ClampsToZero()
    {
        var (normX, normY) = ScreenLayoutCoordinates.NormalizeCoordinates(-150, -50, 1920, 1080);

        normX.ShouldBe(0.0);
        normY.ShouldBe(0.0);
    }

    [Test]
    public void NormalizeCoordinates_WithZeroOrNegativeContainer_ReturnsZeroZero()
    {
        var (normX1, normY1) = ScreenLayoutCoordinates.NormalizeCoordinates(100, 100, 0, 1080);
        normX1.ShouldBe(0.0);
        normY1.ShouldBe(0.0);

        var (normX2, normY2) = ScreenLayoutCoordinates.NormalizeCoordinates(100, 100, 1920, 0);
        normX2.ShouldBe(0.0);
        normY2.ShouldBe(0.0);

        var (normX3, normY3) = ScreenLayoutCoordinates.NormalizeCoordinates(100, 100, -100, -100);
        normX3.ShouldBe(0.0);
        normY3.ShouldBe(0.0);
    }

    [Test]
    public void NormalizeCoordinates_WithClassicResolution_CalculatesCorrectly()
    {
        // 640x480 standard classic resolution
        var (normX, normY) = ScreenLayoutCoordinates.NormalizeCoordinates(320, 240, 640, 480);

        normX.ShouldBe(0.5, 0.0001);
        normY.ShouldBe(0.5, 0.0001);
    }

    [Test]
    public void ToPixelCoordinates_AtNormalizedCenter_ReturnsCenterPixels()
    {
        var (pixX, pixY) = ScreenLayoutCoordinates.ToPixelCoordinates(0.5, 0.5, 1920, 1080);

        pixX.ShouldBe(960.0, 0.0001);
        pixY.ShouldBe(540.0, 0.0001);
    }

    [Test]
    public void ToPixelCoordinates_WhenExceedingBounds_ClampsCorrectly()
    {
        var (pixX, pixY) = ScreenLayoutCoordinates.ToPixelCoordinates(1.5, -0.5, 1920, 1080);

        pixX.ShouldBe(1920.0);
        pixY.ShouldBe(0.0);
    }

    [Test]
    public void Roundtrip_NormalizeAndToPixel_IsReversible()
    {
        const double containerW = 1280.0;
        const double containerH = 720.0;
        const double originalPixelX = 384.0;
        const double originalPixelY = 180.0;

        var (normX, normY) = ScreenLayoutCoordinates.NormalizeCoordinates(originalPixelX, originalPixelY, containerW, containerH);
        var (reconstructedX, reconstructedY) = ScreenLayoutCoordinates.ToPixelCoordinates(normX, normY, containerW, containerH);

        reconstructedX.ShouldBe(originalPixelX, 0.0001);
        reconstructedY.ShouldBe(originalPixelY, 0.0001);
    }
}
