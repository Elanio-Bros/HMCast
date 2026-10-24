using ErsatzTV.Application.Artworks;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.Channels;

public record CreateChannel(
    string Name,
    string Number,
    string Group,
    string Categories,
    int FFmpegProfileId,
    double? SlugSeconds,
    ArtworkContentTypeModel Logo,
    ChannelStreamSelectorMode StreamSelectorMode,
    string StreamSelector,
    string PreferredAudioLanguageCode,
    string PreferredAudioTitle,
    ChannelPlayoutSource PlayoutSource,
    ChannelPlayoutMode PlayoutMode,
    int? MirrorSourceChannelId,
    TimeSpan? PlayoutOffset,
    StreamingEngine StreamingEngine,
    NextEngineTextSubtitleMode NextEngineTextSubtitleMode,
    StreamingMode StreamingMode,
    int? FallbackFillerId,
    string PreferredSubtitleLanguageCode,
    ChannelSubtitleMode SubtitleMode,
    ChannelMusicVideoCreditsMode MusicVideoCreditsMode,
    string MusicVideoCreditsTemplate,
    ChannelSongVideoMode SongVideoMode,
    ChannelTranscodeMode TranscodeMode,
    ChannelIdleBehavior IdleBehavior,
    bool IsEnabled,
    bool ShowInEpg,
    ChannelMode Mode,
    int PreCache = 2,
    FallbackSlateMode FallbackSlateMode = FallbackSlateMode.Disabled,
    string FallbackCustomTitle = null,
    string FallbackCustomMessage = null,
    int? FallbackMediaItemId = null,
    int? FallbackCollectionId = null,
    int? FallbackPlaylistId = null,
    bool FallbackIsLoop = true) : IRequest<Either<BaseError, CreateChannelResult>>;
