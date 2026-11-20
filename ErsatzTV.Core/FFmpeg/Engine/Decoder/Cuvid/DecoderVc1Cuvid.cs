#nullable enable
namespace ErsatzTV.Core.FFmpeg.Engine.Decoder.Cuvid;

public class DecoderVc1Cuvid : CuvidDecoder
{
    public DecoderVc1Cuvid(HardwareAccelerationMode hardwareAccelerationMode) : base(hardwareAccelerationMode)
    {
    }

    public override string Name => "vc1_cuvid";
}
