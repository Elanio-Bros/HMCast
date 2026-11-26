using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Application.FFmpegProfiles;

public class CreateFFmpegProfileHandler :
    IRequestHandler<CreateFFmpegProfile, Either<BaseError, CreateFFmpegProfileResult>>
{
    private readonly IFFmpegProfileRepository _ffmpegProfileRepository;
    private readonly IResolutionRepository _resolutionRepository;
    private readonly ISearchTargets _searchTargets;

    public CreateFFmpegProfileHandler(
        IFFmpegProfileRepository ffmpegProfileRepository,
        IResolutionRepository resolutionRepository,
        ISearchTargets searchTargets)
    {
        _ffmpegProfileRepository = ffmpegProfileRepository;
        _resolutionRepository = resolutionRepository;
        _searchTargets = searchTargets;
    }

    public async Task<Either<BaseError, CreateFFmpegProfileResult>> Handle(
        CreateFFmpegProfile request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, FFmpegProfile> validation = await Validate(request, cancellationToken);
        return await validation.Apply(profile => PersistFFmpegProfile(profile, cancellationToken));
    }

    private async Task<CreateFFmpegProfileResult> PersistFFmpegProfile(
        FFmpegProfile ffmpegProfile,
        CancellationToken cancellationToken)
    {
        int id = await _ffmpegProfileRepository.Create(ffmpegProfile, cancellationToken);
        _searchTargets.SearchTargetsChanged();
        return new CreateFFmpegProfileResult(id);
    }

    private async Task<Validation<BaseError, FFmpegProfile>> Validate(
        CreateFFmpegProfile request,
        CancellationToken cancellationToken) =>
        (await ValidateName(request, cancellationToken), ValidateThreadCount(request),
            await ResolutionMustExist(request, cancellationToken))
        .Apply((name, threadCount, resolutionId) =>
        {
            var hwAccel = request.NormalizeVideo
                ? request.HardwareAcceleration
                : HardwareAccelerationKind.None;

            return new FFmpegProfile
            {
                Name = name,
                ThreadCount = threadCount,

                NormalizeAudio = request.NormalizeAudio,
                NormalizeVideo = request.NormalizeVideo,

                HardwareAcceleration = hwAccel,
                VaapiDriver = request.VaapiDriver,
                VaapiDevice = request.VaapiDevice,
                ResolutionId = resolutionId,
                ScalingBehavior = request.ScalingBehavior,

                // av1 encoding requires fmp4 segments, which are no longer produced
                VideoFormat = request.NormalizeVideo
                    ? request.VideoFormat is FFmpegProfileVideoFormat.Av1
                        ? FFmpegProfileVideoFormat.Hevc
                        : request.VideoFormat
                    : FFmpegProfileVideoFormat.Copy,
                VideoPreset = request.EncoderPreset ?? request.VideoPreset,
                FrameRate = request.FrameRate,
                GopSize = request.GopSize,

                // mpeg2video only supports 8-bit content
                BitDepth = request.VideoFormat is FFmpegProfileVideoFormat.Mpeg2Video
                    ? FFmpegProfileBitDepth.EightBit
                    : request.BitDepth,

                VideoBitrate = request.VideoBitrate,
                VideoBufferSize = request.VideoBufferSize,
                TonemapAlgorithm = request.TonemapAlgorithm,
                AudioFormat = request.NormalizeAudio ? request.AudioFormat : FFmpegProfileAudioFormat.Copy,
                AudioBitrate = request.AudioBitrate,
                AudioBufferSize = request.AudioBufferSize,

                NormalizeLoudnessMode = request.NormalizeLoudnessMode,
                TargetLoudness = request.NormalizeLoudnessMode is NormalizeLoudnessMode.LoudNorm
                    ? request.TargetLoudness
                    : null,

                AudioChannels = request.AudioChannels,
                AudioSampleRate = request.AudioSampleRate,
                DeinterlaceVideo = request.DeinterlaceVideo
            };
        });

    private async Task<Validation<BaseError, string>> ValidateName(
        CreateFFmpegProfile createFFmpegProfile,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(createFFmpegProfile.Name) || createFFmpegProfile.Name.Length > 50)
        {
            return BaseError.BadRequest($"FFmpeg profile name \"{createFFmpegProfile.Name}\" is invalid");
        }

        bool exists = await _ffmpegProfileRepository.ExistsByName(createFFmpegProfile.Name, null, cancellationToken);

        return exists
            ? BaseError.Conflict(
                $"An ffmpeg profile named \"{createFFmpegProfile.Name}\" already exists in the database")
            : Success<BaseError, string>(createFFmpegProfile.Name);
    }

    private static Validation<BaseError, int> ValidateThreadCount(CreateFFmpegProfile createFFmpegProfile) =>
        createFFmpegProfile.AtLeast(0)(p => p.ThreadCount);

    private async Task<Validation<BaseError, int>> ResolutionMustExist(
        CreateFFmpegProfile createFFmpegProfile,
        CancellationToken cancellationToken)
    {
        bool exists = await _resolutionRepository.Exists(createFFmpegProfile.ResolutionId, cancellationToken);
        return exists
            ? Success<BaseError, int>(createFFmpegProfile.ResolutionId)
            : BaseError.BadRequest($"[Resolution] {createFFmpegProfile.ResolutionId} does not exist");
    }
}
