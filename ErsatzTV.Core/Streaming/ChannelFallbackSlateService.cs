using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using LanguageExt;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Core.Streaming;

public class ChannelFallbackSlateService : IChannelFallbackSlateService
{
    private readonly IMediaCollectionRepository _mediaCollectionRepository;
    private readonly IChannelRepository _channelRepository;
    private readonly ILogger<ChannelFallbackSlateService> _logger;

    public ChannelFallbackSlateService(
        IMediaCollectionRepository mediaCollectionRepository,
        ILogger<ChannelFallbackSlateService> logger)
        : this(mediaCollectionRepository, null, logger)
    {
    }

    public ChannelFallbackSlateService(
        IMediaCollectionRepository mediaCollectionRepository,
        IChannelRepository channelRepository,
        ILogger<ChannelFallbackSlateService> logger)
    {
        _mediaCollectionRepository = mediaCollectionRepository;
        _channelRepository = channelRepository;
        _logger = logger;
    }

    public async Task<List<MediaItem>> GetFallbackMediaItems(Channel channel, CancellationToken cancellationToken)
    {
        if (channel == null)
        {
            return new List<MediaItem>();
        }

        ChannelFallbackSlate slate = channel.FallbackSlate;
        if (slate == null && _channelRepository != null && channel.Id > 0)
        {
            Option<Channel> reloaded = await _channelRepository.GetChannel(channel.Id);
            foreach (Channel c in reloaded)
            {
                slate = c.FallbackSlate;
            }
        }

        if (slate == null || slate.Mode == FallbackSlateMode.Disabled)
        {
            return new List<MediaItem>();
        }

        switch (slate.Mode)
        {
            case FallbackSlateMode.SingleMedia:
                if (slate.MediaItemId.HasValue)
                {
                    List<MediaItem> single = await LoadSingleMediaItem(slate.MediaItemId.Value);
                    if (single.Count > 0)
                    {
                        return single;
                    }
                }
                break;

            case FallbackSlateMode.Collection:
                if (slate.CollectionId.HasValue)
                {
                    List<MediaItem> items = await _mediaCollectionRepository.GetItems(slate.CollectionId.Value);
                    if (items.Count > 0)
                    {
                        return items;
                    }
                }
                break;

            case FallbackSlateMode.Playlist:
                if (slate.PlaylistId.HasValue)
                {
                    List<MediaItem> items = await _mediaCollectionRepository.GetPlaylistItems(slate.PlaylistId.Value, cancellationToken);
                    if (items.Count > 0)
                    {
                        return items;
                    }
                }
                break;
        }

        _logger.LogWarning("Fallback slate for channel {ChannelNumber} could not resolve any media item", channel.Number);
        return new List<MediaItem>();
    }

    public async Task<Option<MediaItem>> GetFallbackMediaItem(Channel channel, CancellationToken cancellationToken)
    {
        List<MediaItem> items = await GetFallbackMediaItems(channel, cancellationToken);
        if (items.Count > 0)
        {
            return Option<MediaItem>.Some(items[0]);
        }

        return Option<MediaItem>.None;
    }

    public async Task<Option<PlayoutItem>> CreateFallbackPlayoutItem(
        Channel channel,
        DateTimeOffset start,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        Option<MediaItem> maybeMedia = await GetFallbackMediaItem(channel, cancellationToken);
        foreach (MediaItem media in maybeMedia)
        {
            var playoutItem = new PlayoutItem
            {
                MediaItemId = media.Id,
                MediaItem = media,
                Start = start.UtcDateTime,
                Finish = start.Add(duration).UtcDateTime,
                FillerKind = FillerKind.Fallback
            };

            return Option<PlayoutItem>.Some(playoutItem);
        }

        return Option<PlayoutItem>.None;
    }

    private async Task<List<MediaItem>> LoadSingleMediaItem(int mediaItemId)
    {
        List<Movie> movies = await _mediaCollectionRepository.GetMovie(mediaItemId);
        if (movies?.Count > 0) return movies.Cast<MediaItem>().ToList();

        List<Episode> episodes = await _mediaCollectionRepository.GetEpisode(mediaItemId);
        if (episodes?.Count > 0) return episodes.Cast<MediaItem>().ToList();

        List<MusicVideo> musicVideos = await _mediaCollectionRepository.GetMusicVideo(mediaItemId);
        if (musicVideos?.Count > 0) return musicVideos.Cast<MediaItem>().ToList();

        List<OtherVideo> otherVideos = await _mediaCollectionRepository.GetOtherVideo(mediaItemId);
        if (otherVideos?.Count > 0) return otherVideos.Cast<MediaItem>().ToList();

        List<Song> songs = await _mediaCollectionRepository.GetSong(mediaItemId);
        if (songs?.Count > 0) return songs.Cast<MediaItem>().ToList();

        List<Image> images = await _mediaCollectionRepository.GetImage(mediaItemId);
        if (images?.Count > 0) return images.Cast<MediaItem>().ToList();

        List<RemoteStream> remoteStreams = await _mediaCollectionRepository.GetRemoteStream(mediaItemId);
        if (remoteStreams?.Count > 0) return remoteStreams.Cast<MediaItem>().ToList();

        return new List<MediaItem>();
    }
}
