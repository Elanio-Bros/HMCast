#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;
using ErsatzTV.Core.FFmpeg.Engine.Format;

namespace ErsatzTV.Core.FFmpeg.Engine.Encoder.Nvenc;

public class EncoderHevcNvenc : EncoderBase
{
    private readonly bool _bFrames;
    private readonly Option<string> _maybeVideoPreset;
    private readonly bool _allowBFrames;

    public EncoderHevcNvenc(
        IHardwareCapabilities hardwareCapabilities,
        Option<string> maybeVideoPreset,
        int bitDepth,
        bool allowBFrames)
    {
        _maybeVideoPreset = maybeVideoPreset;
        _allowBFrames = allowBFrames;
        if (hardwareCapabilities is NvidiaHardwareCapabilities nvidia)
        {
            _bFrames = nvidia.HevcBFrames(bitDepth);
        }
    }

    public override string Name => "hevc_nvenc";
    public override StreamKind Kind => StreamKind.Video;

    public override string[] OutputOptions
    {
        get
        {
            var result = new List<string>
            {
                "-c:v", "hevc_nvenc",
                "-tag:v", "hvc1",
                "-b_ref_mode", _allowBFrames && _bFrames ? "1" : "0"
            };

            foreach (string videoPreset in _maybeVideoPreset)
            {
                if (!string.IsNullOrWhiteSpace(videoPreset))
                {
                    result.Add("-preset:v");
                    result.Add(NvencPreset.MapPreset(videoPreset));
                }
            }

            return result.ToArray();
        }
    }

    public override FrameState NextState(FrameState currentState) => currentState with
    {
        VideoFormat = VideoFormat.Hevc
    };
}
