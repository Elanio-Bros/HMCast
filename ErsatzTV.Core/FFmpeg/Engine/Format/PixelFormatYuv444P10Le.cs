#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Format;

public class PixelFormatYuv444P10Le : IPixelFormat
{
    public string Name => PixelFormat.YUV444P10LE;
    public string FFmpegName => FFmpegFormat.P010LE;
    public int BitDepth => 10;
}
