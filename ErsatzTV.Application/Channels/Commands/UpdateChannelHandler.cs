using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.Subtitles;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using static ErsatzTV.Application.Channels.Mapper;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Channels;

public class UpdateChannelHandler(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IChannelRepository channelRepository,
    IPlayoutRepository playoutRepository,
    ISearchTargets searchTargets)
    : IRequestHandler<UpdateChannel, Either<BaseError, ChannelViewModel>>
{
    public async Task<Either<BaseError, ChannelViewModel>> Handle(
        UpdateChannel request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Channel> validation = await Validate(request, cancellationToken);
        return await validation.Apply(c => ApplyUpdateRequest(c, request, cancellationToken));
    }

    private async Task<ChannelViewModel> ApplyUpdateRequest(
        Channel c,
        UpdateChannel update,
        CancellationToken cancellationToken)
    {
        // don't save mirror when playout exists
        if (c.Playouts.Count > 0)
        {
            update = update with
            {
                PlayoutSource = ChannelPlayoutSource.Generated,
                MirrorSourceChannelId = null
            };
        }

        bool hasEpgChange = c.PlayoutSource != update.PlayoutSource || c.ShowInEpg != update.ShowInEpg;
        bool hasPlayoutChange = hasEpgChange ||
                                c.FFmpegProfileId != update.FFmpegProfileId ||
                                c.PreferredAudioLanguageCode != update.PreferredAudioLanguageCode ||
                                c.PreferredAudioTitle != update.PreferredAudioTitle ||
                                c.PreferredSubtitleLanguageCode != update.PreferredSubtitleLanguageCode ||
                                c.SubtitleMode != update.SubtitleMode;

        c.Name = update.Name;
        c.Number = update.Number;
        c.SortNumber = double.Parse(update.Number, CultureInfo.InvariantCulture);
        c.Group = update.Group;
        c.Categories = update.Categories;
        c.FFmpegProfileId = update.FFmpegProfileId;
        c.SlugSeconds = update.SlugSeconds;
        c.StreamSelectorMode = update.StreamSelectorMode;
        c.StreamSelector = update.StreamSelector;
        c.PreferredAudioLanguageCode = update.PreferredAudioLanguageCode;
        c.PreferredAudioTitle = update.PreferredAudioTitle;
        c.PreferredSubtitleLanguageCode = update.PreferredSubtitleLanguageCode;
        c.SubtitleMode = update.Mode == ChannelMode.Radio ? ChannelSubtitleMode.None : update.SubtitleMode;
        c.ScreenLayoutId = update.Mode == ChannelMode.Radio ? null : update.ScreenLayoutId;
        c.IdleBehavior = update.IdleBehavior;
        c.IsEnabled = update.IsEnabled;
        c.ShowInEpg = update.IsEnabled && update.ShowInEpg;
        c.Mode = update.Mode;
        c.FallbackSlate ??= new ChannelFallbackSlate { ChannelId = c.Id };
        c.FallbackSlate.Mode = update.FallbackSlateMode;
        c.FallbackSlate.MediaItemId = update.FallbackSlateMode == FallbackSlateMode.SingleMedia ? update.FallbackMediaItemId : null;
        c.FallbackSlate.CollectionId = update.FallbackSlateMode == FallbackSlateMode.Collection ? update.FallbackCollectionId : null;
        c.FallbackSlate.PlaylistId = update.FallbackSlateMode == FallbackSlateMode.Playlist ? update.FallbackPlaylistId : null;
        c.FallbackSlate.IsLoop = update.FallbackIsLoop;
        c.Artwork ??= [];

        if (!string.IsNullOrWhiteSpace(update.Logo?.Path))
        {
            string logo = update.Logo.Path;
            if (logo.StartsWith("iptv/logos/", StringComparison.Ordinal))
            {
                logo = logo.Replace("iptv/logos/", string.Empty);
            }

            Option<Artwork> maybeLogo = c.Artwork.Where(a => a.ArtworkKind == ArtworkKind.Logo).HeadOrNone();
            foreach (Artwork artwork in maybeLogo)
            {
                artwork.Path = logo;
                artwork.OriginalContentType = !string.IsNullOrEmpty(update.Logo.ContentType)
                    ? update.Logo.ContentType
                    : null;
                artwork.DateUpdated = DateTime.UtcNow;
            }

            if (maybeLogo.IsNone)
            {
                var artwork = new Artwork
                {
                    Path = logo,
                    OriginalContentType = !string.IsNullOrEmpty(update.Logo.ContentType)
                        ? update.Logo.ContentType
                        : null,
                    DateAdded = DateTime.UtcNow,
                    DateUpdated = DateTime.UtcNow,
                    ArtworkKind = ArtworkKind.Logo
                };
                c.Artwork.Add(artwork);
            }
        }
        else
        {
            foreach (Artwork artwork in c.Artwork.Where(x => x.ArtworkKind is ArtworkKind.Logo).ToList())
            {
                c.Artwork.Remove(artwork);
            }
        }

        c.PlayoutSource = update.PlayoutSource;
        c.PlayoutMode = update.PlayoutMode;

        if (c.PlayoutSource is ChannelPlayoutSource.Mirror)
        {
            c.PlayoutMode = ChannelPlayoutMode.Continuous;
            hasEpgChange |= c.MirrorSourceChannelId != update.MirrorSourceChannelId;
            hasEpgChange |= c.PlayoutOffset != update.PlayoutOffset;
        }
        else
        {
            c.MirrorSourceChannelId = null;
            c.PlayoutOffset = null;
        }

        c.MirrorSourceChannelId = update.MirrorSourceChannelId;
        c.PlayoutOffset = update.PlayoutOffset;
        c.NextEngineTextSubtitleMode = update.NextEngineTextSubtitleMode;

        await channelRepository.Update(c, cancellationToken);

        searchTargets.SearchTargetsChanged();

        if (c.SubtitleMode != ChannelSubtitleMode.None)
        {
            Option<Playout> maybePlayout = await playoutRepository.GetFirstByChannelId(c.Id, cancellationToken);

            foreach (Playout playout in maybePlayout)
            {
                await workerChannel.WriteAsync(new ExtractEmbeddedSubtitles(playout.Id), cancellationToken);
            }
        }

        await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);
        if (hasEpgChange)
        {
            await workerChannel.WriteAsync(new RefreshChannelData(c.Number), cancellationToken);
        }
        if (hasPlayoutChange)
        {
            await workerChannel.WriteAsync(new SyncNextPlayout(c.Number), cancellationToken);
        }

        return ProjectToViewModel(c, c.Playouts?.Count ?? 0);
    }

    private async Task<Validation<BaseError, Channel>> Validate(
        UpdateChannel request,
        CancellationToken cancellationToken) =>
        (await ChannelMustExist(request, cancellationToken),
            ValidateName(request),
            await ValidateNumber(request, cancellationToken),
            await MirrorSourceMustBeValid(request, cancellationToken))
        .Apply((channelToUpdate, _, _, _) => channelToUpdate);

    private async Task<Validation<BaseError, Channel>> ChannelMustExist(
        UpdateChannel updateChannel,
        CancellationToken cancellationToken) =>
        (await channelRepository.GetForUpdate(updateChannel.ChannelId, cancellationToken))
        .ToValidation<BaseError>("Channel does not exist.");

    private async Task<Validation<BaseError, Unit>> MirrorSourceMustBeValid(
        UpdateChannel request,
        CancellationToken cancellationToken)
    {
        if (request.PlayoutSource is not ChannelPlayoutSource.Mirror)
        {
            return Unit.Default;
        }

        Option<Channel> maybeMirrorSource = request.MirrorSourceChannelId.HasValue
            ? await channelRepository.GetChannel(request.MirrorSourceChannelId.Value)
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

        foreach (TimeSpan playoutOffset in Optional(request.PlayoutOffset))
        {
            if (playoutOffset < TimeSpan.FromHours(-12) || playoutOffset > TimeSpan.FromHours(12))
            {
                return BaseError.New("Playout offset must not be greater than 12 hours");
            }
        }

        return Unit.Default;
    }

    private static Validation<BaseError, string> ValidateName(UpdateChannel updateChannel) =>
        updateChannel.NotEmpty(c => c.Name)
            .Bind(_ => updateChannel.NotLongerThan(50)(c => c.Name));

    private async Task<Validation<BaseError, string>> ValidateNumber(
        UpdateChannel updateChannel,
        CancellationToken cancellationToken)
    {
        int matchId = await channelRepository
            .GetIdByNumber(updateChannel.Number, cancellationToken)
            .IfNoneAsync(updateChannel.ChannelId);

        if (matchId == updateChannel.ChannelId)
        {
            if (Regex.IsMatch(updateChannel.Number, Channel.NumberValidator))
            {
                return updateChannel.Number;
            }

            return BaseError.New("Invalid channel number; two decimals are allowed for subchannels");
        }

        return BaseError.New("Channel number must be unique");
    }
}
