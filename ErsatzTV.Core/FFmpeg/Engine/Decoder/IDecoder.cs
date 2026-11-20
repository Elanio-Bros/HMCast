#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.InputOption;

namespace ErsatzTV.Core.FFmpeg.Engine.Decoder;

public interface IDecoder : IInputOption
{
    string Name { get; }
}
