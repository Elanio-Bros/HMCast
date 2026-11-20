#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Format;

public interface IPixelFormat
{
    string Name { get; }
    string FFmpegName { get; }
    int BitDepth { get; }
}
