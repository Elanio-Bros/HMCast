using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.FFmpeg.Engine.OutputFormat;

namespace ErsatzTV.Application.FFmpegProfiles;

public class GetFFmpegSettingsHandler(IConfigElementRepository configElementRepository)
    : IRequestHandler<GetFFmpegSettings, FFmpegSettingsViewModel>
{
    public async Task<FFmpegSettingsViewModel> Handle(
        GetFFmpegSettings request,
        CancellationToken cancellationToken)
    {
        Option<string> ffmpegPath = await configElementRepository.GetValue<string>(
            ConfigElementKey.FFmpegPath,
            cancellationToken);
        Option<string> ffprobePath = await configElementRepository.GetValue<string>(
            ConfigElementKey.FFprobePath,
            cancellationToken);
        Option<string> channelEnginePath = await configElementRepository.GetValue<string>(
            ConfigElementKey.ChannelEnginePath,
            cancellationToken);
        Option<int> defaultFFmpegProfileId =
            await configElementRepository.GetValue<int>(ConfigElementKey.FFmpegDefaultProfileId, cancellationToken);
        Option<bool> saveReports =
            await configElementRepository.GetValue<bool>(ConfigElementKey.FFmpegSaveReports, cancellationToken);
        Option<string> preferredAudioLanguageCode =
            await configElementRepository.GetValue<string>(
                ConfigElementKey.FFmpegPreferredLanguageCode,
                cancellationToken);
        Option<bool> useEmbeddedSubtitles =
            await configElementRepository.GetValue<bool>(
                ConfigElementKey.FFmpegUseEmbeddedSubtitles,
                cancellationToken);
        Option<bool> extractEmbeddedSubtitles =
            await configElementRepository.GetValue<bool>(
                ConfigElementKey.FFmpegExtractEmbeddedSubtitles,
                cancellationToken);
        Option<bool> probeForInterlacedFrames =
            await configElementRepository.GetValue<bool>(
                ConfigElementKey.FFmpegProbeForInterlacedFrames,
                cancellationToken);
        Option<int> hlsSegmenterIdleTimeout =
            await configElementRepository.GetValue<int>(ConfigElementKey.FFmpegSegmenterTimeout, cancellationToken);
        Option<int> initialSegmentCount =
            await configElementRepository.GetValue<int>(ConfigElementKey.FFmpegInitialSegmentCount, cancellationToken);

        var result = new FFmpegSettingsViewModel
        {
            FFmpegPath = await ffmpegPath.IfNoneAsync(string.Empty),
            FFprobePath = await ffprobePath.IfNoneAsync(string.Empty),
            ChannelEnginePath = channelEnginePath.IsSome ? channelEnginePath.Head() : null,
            DefaultFFmpegProfileId = await defaultFFmpegProfileId.IfNoneAsync(0),
            SaveReports = await saveReports.IfNoneAsync(false),
            UseEmbeddedSubtitles = await useEmbeddedSubtitles.IfNoneAsync(true),
            ExtractEmbeddedSubtitles = await extractEmbeddedSubtitles.IfNoneAsync(false),
            ProbeForInterlacedFrames = await probeForInterlacedFrames.IfNoneAsync(false),
            PreferredAudioLanguageCode = await preferredAudioLanguageCode.IfNoneAsync("eng"),
            HlsSegmenterIdleTimeout = await hlsSegmenterIdleTimeout.IfNoneAsync(60),
            InitialSegmentCount = await initialSegmentCount.IfNoneAsync(1),
        };

        return result;
    }
}
