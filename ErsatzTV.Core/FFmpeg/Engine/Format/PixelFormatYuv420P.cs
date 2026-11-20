#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Format;

public class PixelFormatYuv420P : IPixelFormat
{
    public string Name => PixelFormat.YUV420P;
    public string FFmpegName => FFmpegFormat.YUV420P;
    public int BitDepth => 8;
}
