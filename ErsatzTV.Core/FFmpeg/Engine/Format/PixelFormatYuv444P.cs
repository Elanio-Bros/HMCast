#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Format;

public class PixelFormatYuv444P : IPixelFormat
{
    public string Name => PixelFormat.YUV444P;
    public string FFmpegName => FFmpegFormat.YUV444P;
    public int BitDepth => 8;
}
