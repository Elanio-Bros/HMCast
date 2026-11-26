using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.FFmpeg.Engine.Preset;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Application.FFmpegProfiles;

public class UpdateFFmpegProfileHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IFFmpegProfileRepository ffmpegProfileRepository,
    IResolutionRepository resolutionRepository,
    IChannelRepository channelRepository,
    ISearchTargets searchTargets)
    : IRequestHandler<UpdateFFmpegProfile, Either<BaseError, UpdateFFmpegProfileResult>>
{
    public async Task<Either<BaseError, UpdateFFmpegProfileResult>> Handle(
        UpdateFFmpegProfile request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, FFmpegProfile> validation = await Validate(request, cancellationToken);
        return await validation.Apply(p => ApplyUpdateRequest(p, request, cancellationToken));
    }

    private async Task<UpdateFFmpegProfileResult> ApplyUpdateRequest(
        FFmpegProfile p,
        UpdateFFmpegProfile update,
        CancellationToken cancellationToken)
    {
        // next playouts carry graphics, which depend on video copy and the canvas resolution
        var nextPlayoutSettings = (p.VideoFormat is FFmpegProfileVideoFormat.Copy, p.ResolutionId);

        var hwAccel = update.NormalizeVideo
            ? update.HardwareAcceleration
            : HardwareAccelerationKind.None;

        p.Name = update.Name;
        p.ThreadCount = update.ThreadCount;
        p.NormalizeAudio = update.NormalizeAudio;
        p.NormalizeVideo = update.NormalizeVideo;
        p.HardwareAcceleration = hwAccel;
        p.VaapiDisplay = update.VaapiDisplay;
        p.VaapiDriver = update.VaapiDriver;
        p.VaapiDevice = update.VaapiDevice;
        p.ResolutionId = update.ResolutionId;
        p.ScalingBehavior = update.ScalingBehavior;
        p.VideoFormat = update.NormalizeVideo ? update.VideoFormat : FFmpegProfileVideoFormat.Copy;
        p.VideoPreset = update.VideoPreset;

        // mpeg2video only supports 8-bit content
        p.BitDepth = update.VideoFormat is FFmpegProfileVideoFormat.Mpeg2Video
            ? FFmpegProfileBitDepth.EightBit
            : update.BitDepth;

        // av1 encoding requires fmp4 segments, which are no longer produced
        if (p.VideoFormat is FFmpegProfileVideoFormat.Av1)
        {
            p.VideoFormat = FFmpegProfileVideoFormat.Hevc;
        }

        p.VideoBitrate = update.VideoBitrate;
        p.VideoBufferSize = update.VideoBufferSize;
        p.TonemapAlgorithm = update.TonemapAlgorithm;
        p.AudioFormat = update.NormalizeAudio ? update.AudioFormat : FFmpegProfileAudioFormat.Copy;
        p.AudioBitrate = update.AudioBitrate;
        p.AudioBufferSize = update.AudioBufferSize;

        p.NormalizeLoudnessMode = update.NormalizeLoudnessMode;
        p.TargetLoudness = update.NormalizeLoudnessMode is NormalizeLoudnessMode.LoudNorm
            ? update.TargetLoudness
            : null;

        p.AudioChannels = update.AudioChannels;
        p.AudioSampleRate = update.AudioSampleRate;
        p.DeinterlaceVideo = update.DeinterlaceVideo;
        p.FrameRate = update.FrameRate;
        p.GopSize = update.GopSize;
        if (!string.IsNullOrEmpty(update.EncoderPreset))
        {
            p.VideoPreset = update.EncoderPreset;
        }

        // don't save invalid preset
        ICollection<string> presets = FFmpegLibraryHelper.PresetsForFFmpegProfile(
            p.HardwareAcceleration,
            p.VideoFormat,
            p.BitDepth);

        if (!presets.Contains(p.VideoPreset))
        {
            p.VideoPreset = VideoPreset.Unset;
        }

        await ffmpegProfileRepository.Update(p, cancellationToken);

        searchTargets.SearchTargetsChanged();

        if (nextPlayoutSettings != (p.VideoFormat is FFmpegProfileVideoFormat.Copy, p.ResolutionId))
        {
            List<string> channelNumbers = await channelRepository.GetNumbersByFFmpegProfileId(p.Id, cancellationToken);

            foreach (string channelNumber in channelNumbers)
            {
                await workerChannel.WriteAsync(new SyncNextPlayout(channelNumber), cancellationToken);
            }
        }

        return new UpdateFFmpegProfileResult(p.Id);
    }

    private async Task<Validation<BaseError, FFmpegProfile>> Validate(
        UpdateFFmpegProfile request,
        CancellationToken cancellationToken) =>
        (await FFmpegProfileMustExist(request, cancellationToken),
            await ValidateName(request, cancellationToken),
            ValidateThreadCount(request),
            await ResolutionMustExist(request, cancellationToken))
        .Apply((ffmpegProfileToUpdate, _, _, _) => ffmpegProfileToUpdate);

    private Task<Validation<BaseError, FFmpegProfile>> FFmpegProfileMustExist(
        UpdateFFmpegProfile updateFFmpegProfile,
        CancellationToken cancellationToken) =>
        ffmpegProfileRepository.GetById(updateFFmpegProfile.FFmpegProfileId, cancellationToken)
            .Map(o => o.ToValidation(BaseError.NotFound("FFmpegProfile does not exist.")));

    private async Task<Validation<BaseError, string>> ValidateName(
        UpdateFFmpegProfile updateFFmpegProfile,
        CancellationToken cancellationToken)
    {
        if (updateFFmpegProfile.Name.Length > 50)
        {
            return BaseError.BadRequest($"FFmpeg profile name \"{updateFFmpegProfile.Name}\" is invalid");
        }

        bool exists = await ffmpegProfileRepository.ExistsByName(
            updateFFmpegProfile.Name,
            updateFFmpegProfile.FFmpegProfileId,
            cancellationToken);

        return exists
            ? BaseError.Conflict($"An ffmpeg profile named \"{updateFFmpegProfile.Name}\" already exists in the database")
            : Success<BaseError, string>(updateFFmpegProfile.Name);
    }

    private static Validation<BaseError, int> ValidateThreadCount(UpdateFFmpegProfile updateFFmpegProfile) =>
        updateFFmpegProfile.AtLeast(0)(p => p.ThreadCount);

    private async Task<Validation<BaseError, int>> ResolutionMustExist(
        UpdateFFmpegProfile updateFFmpegProfile,
        CancellationToken cancellationToken)
    {
        bool exists = await resolutionRepository.Exists(updateFFmpegProfile.ResolutionId, cancellationToken);
        return exists
            ? Success<BaseError, int>(updateFFmpegProfile.ResolutionId)
            : BaseError.BadRequest($"[Resolution] {updateFFmpegProfile.ResolutionId} does not exist");
    }
}
