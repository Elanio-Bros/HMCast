#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Decoder;

namespace ErsatzTV.Core.FFmpeg.Engine.Capabilities;

public interface IFFmpegCapabilities
{
    string Version { get; }
    bool HasHardwareAcceleration(HardwareAccelerationMode hardwareAccelerationMode);
    bool HasDecoder(FFmpegKnownDecoder decoder);
    bool HasEncoder(FFmpegKnownEncoder encoder);
    bool HasFilter(FFmpegKnownFilter filter);
    bool HasOption(FFmpegKnownOption ffmpegOption);
    bool HasDemuxFormat(FFmpegKnownFormat format);
    Option<IDecoder> SoftwareDecoderForVideoFormat(string videoFormat);
}
