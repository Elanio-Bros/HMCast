using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.FFmpegProfiles;

public class
    GetSupportedHardwareAccelerationKindsHandler : IRequestHandler<GetSupportedHardwareAccelerationKinds,
    List<HardwareAccelerationKind>>
{
    private readonly IConfigElementRepository _configElementRepository;
    private readonly IHardwareCapabilitiesFactory _hardwareCapabilitiesFactory;

    public GetSupportedHardwareAccelerationKindsHandler(
        IConfigElementRepository configElementRepository,
        IHardwareCapabilitiesFactory hardwareCapabilitiesFactory)
    {
        _configElementRepository = configElementRepository;
        _hardwareCapabilitiesFactory = hardwareCapabilitiesFactory;
    }

    public async Task<List<HardwareAccelerationKind>> Handle(
        GetSupportedHardwareAccelerationKinds request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> validation = await Validate(cancellationToken);

        return await validation.Match(
            ffmpegPath => GetHardwareAccelerationKinds(ffmpegPath, cancellationToken),
            _ => Task.FromResult(new List<HardwareAccelerationKind> { HardwareAccelerationKind.None }));
    }

    private async Task<List<HardwareAccelerationKind>> GetHardwareAccelerationKinds(
        string ffmpegPath,
        CancellationToken cancellationToken)
    {
        var result = new List<HardwareAccelerationKind> { HardwareAccelerationKind.None };

        IFFmpegCapabilities ffmpegCapabilities =
            await _hardwareCapabilitiesFactory.GetFFmpegCapabilities(ffmpegPath, cancellationToken);

        if (ffmpegCapabilities.HasHardwareAcceleration(HardwareAccelerationMode.Nvenc))
        {
            result.Add(HardwareAccelerationKind.Nvenc);
        }

        if (ffmpegCapabilities.HasHardwareAcceleration(HardwareAccelerationMode.Qsv))
        {
            result.Add(HardwareAccelerationKind.Qsv);
        }

        if (ffmpegCapabilities.HasHardwareAcceleration(HardwareAccelerationMode.Vaapi))
        {
            result.Add(HardwareAccelerationKind.Vaapi);
        }

        if (ffmpegCapabilities.HasHardwareAcceleration(HardwareAccelerationMode.VideoToolbox))
        {
            result.Add(HardwareAccelerationKind.VideoToolbox);
        }

        if (ffmpegCapabilities.HasHardwareAcceleration(HardwareAccelerationMode.Amf))
        {
            result.Add(HardwareAccelerationKind.Amf);
        }

        // TODO: fix and enable V4L2 M2M
        // if (ffmpegCapabilities.HasHardwareAcceleration(HardwareAccelerationMode.V4l2m2m))
        // {
        //     result.Add(HardwareAccelerationKind.V4l2m2m);
        // }

        if (ffmpegCapabilities.HasHardwareAcceleration(HardwareAccelerationMode.Rkmpp))
        {
            result.Add(HardwareAccelerationKind.Rkmpp);
        }

        return result;
    }

    private Task<Validation<BaseError, string>> Validate(CancellationToken cancellationToken) =>
        FFmpegPathMustExist(cancellationToken);

    private Task<Validation<BaseError, string>> FFmpegPathMustExist(CancellationToken cancellationToken) =>
        _configElementRepository.GetValue<string>(ConfigElementKey.FFmpegPath, cancellationToken)
            .FilterT(File.Exists)
            .Map(maybePath => maybePath.ToValidation<BaseError>("FFmpeg path does not exist on filesystem"));
}
