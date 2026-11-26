using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Channels;

public class CreateChannelHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IChannelRepository channelRepository,
    IFFmpegProfileRepository ffmpegProfileRepository,
    ISearchTargets searchTargets)
    : IRequestHandler<CreateChannel, Either<BaseError, CreateChannelResult>>
{
    public async Task<Either<BaseError, CreateChannelResult>> Handle(
        CreateChannel request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Channel> validation = await Validate(request, cancellationToken);
        return await validation.Apply(c => PersistChannel(c, cancellationToken));
    }

    private async Task<CreateChannelResult> PersistChannel(Channel channel, CancellationToken cancellationToken)
    {
        int id = await channelRepository.Create(channel, cancellationToken);
        searchTargets.SearchTargetsChanged();
        await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);
        return new CreateChannelResult(id);
    }

    private async Task<Validation<BaseError, Channel>> Validate(CreateChannel request, CancellationToken cancellationToken) =>
        (ValidateName(request), await ValidateNumber(request, cancellationToken),
            await FFmpegProfileMustExist(request, cancellationToken),
            await MirrorSourceMustBeValid(request, cancellationToken))
        .Apply((
            name,
            number,
            ffmpegProfileId,
            _) =>
        {
            var artwork = new List<Artwork>();
            if (!string.IsNullOrWhiteSpace(request.Logo?.Path))
            {
                string logo = request.Logo.Path;
                if (logo.StartsWith("iptv/logos/", StringComparison.Ordinal))
                {
                    logo = logo.Replace("iptv/logos/", string.Empty);
                }

                artwork.Add(
                    new Artwork
                    {
                        Path = logo,
                        ArtworkKind = ArtworkKind.Logo,
                        OriginalContentType = !string.IsNullOrEmpty(request.Logo.ContentType)
                            ? request.Logo.ContentType
                            : null,
                        DateAdded = DateTime.UtcNow,
                        DateUpdated = DateTime.UtcNow
                    });
            }

            var channel = new Channel(Guid.NewGuid())
            {
                Name = name,
                Number = number,
                SortNumber = double.Parse(number, CultureInfo.InvariantCulture),
                Group = request.Group,
                Categories = request.Categories,
                FFmpegProfileId = ffmpegProfileId,
                SlugSeconds = request.SlugSeconds,
                PlayoutSource = request.PlayoutSource,
                PlayoutMode = request.PlayoutMode,
                MirrorSourceChannelId = request.MirrorSourceChannelId,
                PlayoutOffset = request.PlayoutOffset,
                NextEngineTextSubtitleMode = request.NextEngineTextSubtitleMode,
                Artwork = artwork,
                StreamSelectorMode = request.StreamSelectorMode,
                StreamSelector = request.StreamSelector,
                PreferredAudioLanguageCode = request.PreferredAudioLanguageCode,
                PreferredAudioTitle = request.PreferredAudioTitle,
                PreferredSubtitleLanguageCode = request.PreferredSubtitleLanguageCode,
                SubtitleMode = request.Mode == ChannelMode.Radio ? ChannelSubtitleMode.None : request.SubtitleMode,
                ScreenLayoutId = request.Mode == ChannelMode.Radio ? null : request.ScreenLayoutId,
                IdleBehavior = request.IdleBehavior,
                IsEnabled = request.IsEnabled,
                ShowInEpg = request.IsEnabled && request.ShowInEpg,
                Mode = request.Mode
            };

            channel.FallbackSlate = new ChannelFallbackSlate
            {
                Mode = request.FallbackSlateMode,
                MediaItemId = request.FallbackSlateMode == FallbackSlateMode.SingleMedia ? request.FallbackMediaItemId : null,
                CollectionId = request.FallbackSlateMode == FallbackSlateMode.Collection ? request.FallbackCollectionId : null,
                PlaylistId = request.FallbackSlateMode == FallbackSlateMode.Playlist ? request.FallbackPlaylistId : null,
                IsLoop = request.FallbackIsLoop
            };

            if (channel.PlayoutSource is ChannelPlayoutSource.Mirror)
            {
                channel.PlayoutMode = ChannelPlayoutMode.Continuous;
            }
            else
            {
                channel.MirrorSourceChannelId = null;
                channel.PlayoutOffset = null;
            }


            return channel;
        });

    private static Validation<BaseError, string> ValidateName(CreateChannel createChannel) =>
        createChannel.NotEmpty(c => c.Name)
            .Bind(_ => createChannel.NotLongerThan(50)(c => c.Name));

    private async Task<Validation<BaseError, string>> ValidateNumber(
        CreateChannel createChannel,
        CancellationToken cancellationToken)
    {
        bool exists = await channelRepository.ExistsByNumber(createChannel.Number, cancellationToken);
        if (exists)
        {
            return BaseError.New("Channel number must be unique");
        }

        if (Regex.IsMatch(createChannel.Number, Channel.NumberValidator))
        {
            return createChannel.Number;
        }

        return BaseError.New("Invalid channel number; two decimals are allowed for subchannels");
    }

    private async Task<Validation<BaseError, int>> FFmpegProfileMustExist(
        CreateChannel createChannel,
        CancellationToken cancellationToken)
    {
        bool exists = await ffmpegProfileRepository.Exists(createChannel.FFmpegProfileId, cancellationToken);
        return exists
            ? createChannel.FFmpegProfileId
            : BaseError.New($"FFmpegProfile {createChannel.FFmpegProfileId} does not exist.");
    }

    private async Task<Validation<BaseError, Unit>> MirrorSourceMustBeValid(
        CreateChannel createChannel,
        CancellationToken cancellationToken)
    {
        if (createChannel.PlayoutSource is not ChannelPlayoutSource.Mirror)
        {
            return Unit.Default;
        }

        Option<Channel> maybeMirrorSource = createChannel.MirrorSourceChannelId.HasValue
            ? await channelRepository.GetChannel(createChannel.MirrorSourceChannelId.Value)
            : None;

        if (maybeMirrorSource.IsNone)
        {
            return BaseError.New("Mirror source channel does not exist.");
        }

        foreach (var mirrorSource in maybeMirrorSource)
        {
            if (mirrorSource.PlayoutSource is not ChannelPlayoutSource.Generated)
            {
                return BaseError.New(
                    $"Mirror source channel {mirrorSource.Name} must use generated playout source");
            }
        }

        foreach (TimeSpan playoutOffset in Optional(createChannel.PlayoutOffset))
        {
            if (playoutOffset < TimeSpan.FromHours(-12) || playoutOffset > TimeSpan.FromHours(12))
            {
                return BaseError.New("Playout offset must not be greater than 12 hours");
            }
        }

        return Unit.Default;
    }
}
