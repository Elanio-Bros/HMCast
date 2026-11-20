using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.FFmpeg.Engine.State;
using SkiaSharp;

namespace ErsatzTV.Infrastructure.Streaming.Graphics;

public abstract class GraphicsElement : IGraphicsElement
{
    public abstract int ZIndex { get; }

    public abstract string DebugKey { get; }

    public bool IsFinished { get; set; }

    public abstract Task InitializeAsync(GraphicsEngineContext context, CancellationToken cancellationToken);

    public abstract ValueTask<Option<PreparedElementImage>> PrepareImage(
        TimeSpan timeOfDay,
        TimeSpan contentTime,
        TimeSpan contentTotalTime,
        TimeSpan channelTime,
        CancellationToken cancellationToken);

    protected static SKPointI CalculatePosition(
        ScreenLocation location,
        int frameWidth,
        int frameHeight,
        int imageWidth,
        int imageHeight,
        int horizontalMargin,
        int verticalMargin) =>
        location switch
        {
            ScreenLocation.BottomLeft => new SKPointI(horizontalMargin, frameHeight - imageHeight - verticalMargin),
            ScreenLocation.TopLeft => new SKPointI(horizontalMargin, verticalMargin),
            ScreenLocation.TopRight => new SKPointI(frameWidth - imageWidth - horizontalMargin, verticalMargin),
            ScreenLocation.TopMiddle => new SKPointI((frameWidth - imageWidth) / 2, verticalMargin),
            ScreenLocation.RightMiddle => new SKPointI(
                frameWidth - imageWidth - horizontalMargin,
                (frameHeight - imageHeight) / 2),
            ScreenLocation.BottomMiddle => new SKPointI(
                (frameWidth - imageWidth) / 2,
                frameHeight - imageHeight - verticalMargin),
            ScreenLocation.LeftMiddle => new SKPointI(horizontalMargin, (frameHeight - imageHeight) / 2),
            ScreenLocation.MiddleCenter => new SKPointI(
                (frameWidth - imageWidth) / 2 + horizontalMargin,
                (frameHeight - imageHeight) / 2 + verticalMargin),
            _ => new SKPointI(
                frameWidth - imageWidth - horizontalMargin,
                frameHeight - imageHeight - verticalMargin)
        };

    protected static ElementMargins NormalMargins(
        Resolution frameSize,
        double horizontalMarginPercent,
        double verticalMarginPercent)
    {
        double horizontalMargin = Math.Round(horizontalMarginPercent / 100.0 * frameSize.Width);
        double verticalMargin = Math.Round(verticalMarginPercent / 100.0 * frameSize.Height);

        return new ElementMargins((int)Math.Round(horizontalMargin), (int)Math.Round(verticalMargin));
    }

    protected static ElementMargins SourceContentMargins(
        Resolution squarePixelFrameSize,
        Resolution frameSize,
        double horizontalMarginPercent,
        double verticalMarginPercent)
    {
        int horizontalPadding = frameSize.Width - squarePixelFrameSize.Width;
        int verticalPadding = frameSize.Height - squarePixelFrameSize.Height;

        double horizontalMargin = Math.Round(
            horizontalMarginPercent / 100.0 * squarePixelFrameSize.Width
            + horizontalPadding / 2.0);
        double verticalMargin = Math.Round(
            verticalMarginPercent / 100.0 * squarePixelFrameSize.Height
            + verticalPadding / 2.0);

        return new ElementMargins((int)Math.Round(horizontalMargin), (int)Math.Round(verticalMargin));
    }

    protected sealed record ElementMargins(int HorizontalMargin, int VerticalMargin);
}
