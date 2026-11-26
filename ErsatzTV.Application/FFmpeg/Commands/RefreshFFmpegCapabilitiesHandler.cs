using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;

namespace ErsatzTV.Application.FFmpeg;

public class RefreshFFmpegCapabilitiesHandler(
    IConfigElementRepository configElementRepository,
    IHardwareCapabilitiesFactory hardwareCapabilitiesFactory,
    ILocalStatisticsProvider localStatisticsProvider)
    : IRequestHandler<RefreshFFmpegCapabilities>
{
    public async Task Handle(RefreshFFmpegCapabilities request, CancellationToken cancellationToken)
    {
        hardwareCapabilitiesFactory.ClearCache();

        Option<string> maybeFFmpegPath = await configElementRepository
            .GetValue<string>(ConfigElementKey.FFmpegPath, cancellationToken)
            .FilterT(File.Exists);

        foreach (string ffmpegPath in maybeFFmpegPath)
        {
            _ = await hardwareCapabilitiesFactory.GetFFmpegCapabilities(ffmpegPath, cancellationToken);

            Option<string> maybeFFprobePath = await configElementRepository
                .GetValue<string>(ConfigElementKey.FFprobePath, cancellationToken)
                .FilterT(File.Exists);

            foreach (string ffprobePath in maybeFFprobePath)
            {
                Either<BaseError, MediaVersion> result = await localStatisticsProvider.GetStatistics(
                    ffprobePath,
                    Path.Combine(FileSystemLayout.ResourcesCacheFolder, "test.avs"));

                hardwareCapabilitiesFactory.SetAviSynthInstalled(result.IsRight);
            }
        }
    }
}
