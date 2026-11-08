namespace ErsatzTV.Application.ScreenLayouts;

/// <summary>
/// Funções puras utilitárias para conversão e normalização de coordenadas do ScreenLayout Studio.
/// Converte entre coordenadas em pixels absolutos e coordenadas normalizadas relativas (0.0 a 1.0).
/// </summary>
public static class ScreenLayoutCoordinates
{
    /// <summary>
    /// Converte coordenadas de pixel em coordenadas normalizadas (0.0 a 1.0), com clamping estrito.
    /// </summary>
    public static (double NormalizedX, double NormalizedY) NormalizeCoordinates(
        double pixelX,
        double pixelY,
        double containerWidth,
        double containerHeight)
    {
        if (containerWidth <= 0 || containerHeight <= 0)
        {
            return (0.0, 0.0);
        }

        double normX = Math.Clamp(pixelX / containerWidth, 0.0, 1.0);
        double normY = Math.Clamp(pixelY / containerHeight, 0.0, 1.0);

        return (normX, normY);
    }

    /// <summary>
    /// Converte coordenadas normalizadas (0.0 a 1.0) para coordenadas de pixel absolutas no container.
    /// </summary>
    public static (double PixelX, double PixelY) ToPixelCoordinates(
        double normalizedX,
        double normalizedY,
        double containerWidth,
        double containerHeight)
    {
        double clampedX = Math.Clamp(normalizedX, 0.0, 1.0);
        double clampedY = Math.Clamp(normalizedY, 0.0, 1.0);

        double width = Math.Max(0.0, containerWidth);
        double height = Math.Max(0.0, containerHeight);

        return (clampedX * width, clampedY * height);
    }
}
