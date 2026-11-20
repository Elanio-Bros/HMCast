#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Format;

namespace ErsatzTV.Core.FFmpeg.Engine.Capabilities;

public interface IHardwareCapabilities
{
    FFmpegCapability CanDecode(
        string videoFormat,
        Option<string> videoProfile,
        Option<IPixelFormat> maybePixelFormat,
        ColorParams colorParams);

    FFmpegCapability CanEncode(
        string videoFormat,
        Option<string> videoProfile,
        Option<IPixelFormat> maybePixelFormat);

    Option<RateControlMode> GetRateControlMode(
        string videoFormat,
        Option<IPixelFormat> maybePixelFormat);
}
