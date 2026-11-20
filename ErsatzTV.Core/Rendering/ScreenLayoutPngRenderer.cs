using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Rendering;
using ErsatzTV.Core.Interfaces.Streaming;
using SkiaSharp;

namespace ErsatzTV.Core.Rendering;

public class ScreenLayoutPngRenderer : IScreenLayoutPngRenderer
{
    private readonly ICustomPageRenderer _customPageRenderer;

    public ScreenLayoutPngRenderer(ICustomPageRenderer customPageRenderer = null)
    {
        _customPageRenderer = customPageRenderer;
    }

    public static string GetOverlayPngPath(ScreenLayoutElement element)
    {
        string baseFolder = FileSystemLayout.NextChannelConfigOverlaysFolder;
        return Path.Combine(
            baseFolder,
            element.ScreenLayoutId.ToString(CultureInfo.InvariantCulture),
            $"{element.Id.ToString(CultureInfo.InvariantCulture)}.png");
    }

    public Task<string> RenderTextElement(ScreenLayoutElement element, int width, int height)
    {
        int w = width;
        if (w <= 0)
        {
            w = element.Width > 1.0
                ? (int)Math.Round(element.Width)
                : (int)Math.Round((element.Width > 0 ? element.Width : 0.2) * 1920);
        }
        if (w <= 0)
        {
            w = 200;
        }

        int h = height;
        if (h <= 0)
        {
            h = element.Height > 1.0
                ? (int)Math.Round(element.Height)
                : (int)Math.Round((element.Height > 0 ? element.Height : 0.05) * 1080);
        }
        if (h <= 0)
        {
            h = 50;
        }

        string targetPath = GetOverlayPngPath(element);
        string dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var bitmap = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);

            string text = element.TextContent ?? string.Empty;
            if (!string.IsNullOrEmpty(text))
            {
                float fontSize = 24.0f;
                SKColor textColor = SKColors.White;

                if (element.Opacity is > 0 and < 1.0)
                {
                    byte alpha = (byte)Math.Clamp((int)Math.Round(element.Opacity * 255), 0, 255);
                    textColor = textColor.WithAlpha(alpha);
                }

                using var font = new SKFont
                {
                    Size = fontSize
                };

                using var paint = new SKPaint
                {
                    Color = textColor,
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill
                };

                font.MeasureText(text, out SKRect textBounds, paint);

                float x = 0;
                float y = (h / 2f) - textBounds.MidY;

                canvas.DrawText(text, x, y, SKTextAlign.Left, font, paint);
            }
        }

        using (var image = SKImage.FromBitmap(bitmap))
        using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
        using (var stream = File.Open(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            data.SaveTo(stream);
        }

        return Task.FromResult(Path.GetFullPath(targetPath));
    }

    public async Task<string> RenderCustomPage(ScreenLayoutElement element, int width, int height)
    {
        if (_customPageRenderer == null)
        {
            return null;
        }

        int w = width > 0 ? width : 1920;
        int h = height > 0 ? height : 1080;
        int fps = element.AnimationFps > 0 ? element.AnimationFps : 30;

        var request = new CustomPageRenderRequest(
            element.HtmlContent,
            element.CssContent,
            element.AnimationDurationSeconds,
            fps,
            w,
            h);

        CustomPageRenderResult result = await _customPageRenderer.RenderAsync(request);
        return result?.ContentPath;
    }
}
