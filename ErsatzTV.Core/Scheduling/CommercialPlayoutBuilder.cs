using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Extensions;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Core.Scheduling;

public record MediaSegment(TimeSpan InPoint, TimeSpan Duration, bool IsChapterEnd);

public record CommercialQueueItem(MediaItem MediaItem, FillerKind FillerKind, TimeSpan InPoint, TimeSpan Duration);

public static class CommercialPlayoutBuilder
{
    public static CommercialBreakPlacement GetEffectivePlacement(
        CommercialBreakPlacement placement,
        CommercialKind? kind)
    {
        if (placement == CommercialBreakPlacement.MidrollChapters || kind == CommercialKind.Midroll)
        {
            return CommercialBreakPlacement.MidrollChapters;
        }

        if (placement == CommercialBreakPlacement.BeforeItem || kind == CommercialKind.Preroll)
        {
            return CommercialBreakPlacement.BeforeItem;
        }

        if (placement == CommercialBreakPlacement.AfterItem || kind == CommercialKind.Postroll)
        {
            return CommercialBreakPlacement.AfterItem;
        }

        if (placement == CommercialBreakPlacement.GapFiller || kind == CommercialKind.Filler)
        {
            return CommercialBreakPlacement.GapFiller;
        }

        if (kind == CommercialKind.Pad)
        {
            return placement == CommercialBreakPlacement.BeforeItem
                ? CommercialBreakPlacement.BeforeItem
                : CommercialBreakPlacement.AfterItem;
        }

        return placement;
    }

    public static async Task<List<MediaItem>> ResolveCommercialMediaItems(
        CommercialPreset preset,
        IMediaCollectionRepository repository,
        CancellationToken cancellationToken)
    {
        if (preset == null)
        {
            return [];
        }

        if (preset.MediaItem != null)
        {
            return [preset.MediaItem];
        }

        if (preset.MediaItemId.HasValue && repository != null)
        {
            int mid = preset.MediaItemId.Value;
            List<Movie> movies = await repository.GetMovie(mid);
            if (movies.Count > 0) return movies.Cast<MediaItem>().ToList();
            List<Episode> episodes = await repository.GetEpisode(mid);
            if (episodes.Count > 0) return episodes.Cast<MediaItem>().ToList();
            List<OtherVideo> other = await repository.GetOtherVideo(mid);
            if (other.Count > 0) return other.Cast<MediaItem>().ToList();
            List<MusicVideo> musicVideos = await repository.GetMusicVideo(mid);
            if (musicVideos.Count > 0) return musicVideos.Cast<MediaItem>().ToList();
            List<Song> songs = await repository.GetSong(mid);
            if (songs.Count > 0) return songs.Cast<MediaItem>().ToList();
        }

        if (preset.Collection?.MediaItems != null && preset.Collection.MediaItems.Count > 0)
        {
            return ApplyPlaybackOrderAndDuration(preset.Collection.MediaItems.ToList(), preset);
        }

        if (preset.CollectionId.HasValue && repository != null)
        {
            List<MediaItem> collectionItems = await repository.GetItems(preset.CollectionId.Value);
            if (collectionItems.Count > 0)
            {
                return ApplyPlaybackOrderAndDuration(collectionItems, preset);
            }
        }

        if (preset.PadSeconds.HasValue && preset.PadSeconds.Value > 0)
        {
            return [CreatePadMediaItem(preset.PadSeconds.Value)];
        }

        return [];
    }

    public static List<MediaItem> ResolveCommercialMediaItemsSync(
        CommercialPreset preset,
        IMediaCollectionRepository repository = null,
        Random random = null)
    {
        if (preset == null)
        {
            return [];
        }

        if (preset.MediaItem != null)
        {
            return [preset.MediaItem];
        }

        if (preset.Collection?.MediaItems != null && preset.Collection.MediaItems.Count > 0)
        {
            return ApplyPlaybackOrderAndDuration(preset.Collection.MediaItems.ToList(), preset, random);
        }

        if (preset.MediaItemId.HasValue && repository != null)
        {
            try
            {
                int mid = preset.MediaItemId.Value;
                var movies = repository.GetMovie(mid).GetAwaiter().GetResult();
                if (movies.Count > 0) return movies.Cast<MediaItem>().ToList();
                var episodes = repository.GetEpisode(mid).GetAwaiter().GetResult();
                if (episodes.Count > 0) return episodes.Cast<MediaItem>().ToList();
                var other = repository.GetOtherVideo(mid).GetAwaiter().GetResult();
                if (other.Count > 0) return other.Cast<MediaItem>().ToList();
                var musicVideos = repository.GetMusicVideo(mid).GetAwaiter().GetResult();
                if (musicVideos.Count > 0) return musicVideos.Cast<MediaItem>().ToList();
                var songs = repository.GetSong(mid).GetAwaiter().GetResult();
                if (songs.Count > 0) return songs.Cast<MediaItem>().ToList();
            }
            catch
            {
                // repository query failed or not supported synchronously
            }
        }

        if (preset.CollectionId.HasValue && repository != null)
        {
            try
            {
                var collectionItems = repository.GetItems(preset.CollectionId.Value).GetAwaiter().GetResult();
                if (collectionItems.Count > 0)
                {
                    return ApplyPlaybackOrderAndDuration(collectionItems, preset, random);
                }
            }
            catch
            {
                // repository query failed or not supported synchronously
            }
        }

        if (preset.PadSeconds.HasValue && preset.PadSeconds.Value > 0)
        {
            return [CreatePadMediaItem(preset.PadSeconds.Value)];
        }

        return [];
    }

    private static OtherVideo CreatePadMediaItem(int seconds) =>
        new()
        {
            Id = -seconds,
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromSeconds(seconds) }],
            OtherVideoMetadata = [new OtherVideoMetadata { Title = $"Pad {seconds}s" }]
        };

    private static List<MediaItem> ApplyPlaybackOrderAndDuration(
        List<MediaItem> items,
        CommercialPreset preset,
        Random random = null)
    {
        List<MediaItem> ordered = preset.PlaybackOrder switch
        {
            PlaybackOrder.Shuffle or PlaybackOrder.Random => items.OrderBy(_ => random?.Next() ?? Random.Shared.Next()).ToList(),
            PlaybackOrder.Chronological => items.OrderBy(GetItemAiredDate).ToList(),
            _ => items
        };

        if (preset.TargetDuration.HasValue && preset.TargetDuration.Value > TimeSpan.Zero)
        {
            TimeSpan target = preset.TargetDuration.Value;
            var result = new List<MediaItem>();
            TimeSpan total = TimeSpan.Zero;
            foreach (MediaItem item in ordered)
            {
                TimeSpan dur = GetMediaDuration(item);
                if (dur <= TimeSpan.Zero) dur = TimeSpan.FromMinutes(1);
                if (preset.StrictDuration && total + dur > target)
                {
                    break;
                }
                result.Add(item);
                total += dur;
                if (total >= target)
                {
                    break;
                }
            }
            return result.Count > 0 ? result : ordered;
        }

        return ordered;
    }

    private static DateTime GetItemAiredDate(MediaItem item)
    {
        return item switch
        {
            Movie m => m.MovieMetadata?.FirstOrDefault()?.ReleaseDate ?? DateTime.MinValue,
            Episode e => e.EpisodeMetadata?.FirstOrDefault()?.ReleaseDate ?? DateTime.MinValue,
            MusicVideo mv => mv.MusicVideoMetadata?.FirstOrDefault()?.ReleaseDate ?? DateTime.MinValue,
            OtherVideo ov => ov.OtherVideoMetadata?.FirstOrDefault()?.ReleaseDate ?? DateTime.MinValue,
            Song s => s.SongMetadata?.FirstOrDefault()?.ReleaseDate ?? DateTime.MinValue,
            _ => DateTime.MinValue
        };
    }

    public static TimeSpan GetMediaDuration(MediaItem mediaItem)
    {
        return mediaItem switch
        {
            Movie m => m.MediaVersions?.FirstOrDefault()?.Duration ?? TimeSpan.Zero,
            Episode e => e.MediaVersions?.FirstOrDefault()?.Duration ?? TimeSpan.Zero,
            MusicVideo mv => mv.MediaVersions?.FirstOrDefault()?.Duration ?? TimeSpan.Zero,
            OtherVideo ov => ov.MediaVersions?.FirstOrDefault()?.Duration ?? TimeSpan.Zero,
            Song s => s.MediaVersions?.FirstOrDefault()?.Duration ?? TimeSpan.Zero,
            ChapterMediaItem c => c.MediaVersion?.Duration ?? TimeSpan.Zero,
            _ => TimeSpan.Zero
        };
    }

    public static List<MediaSegment> GetMediaSegments(MediaItem mediaItem)
    {
        MediaVersion headVersion = mediaItem switch
        {
            Movie m => m.MediaVersions?.FirstOrDefault(),
            Episode e => e.MediaVersions?.FirstOrDefault(),
            MusicVideo mv => mv.MediaVersions?.FirstOrDefault(),
            OtherVideo ov => ov.MediaVersions?.FirstOrDefault(),
            Song s => s.MediaVersions?.FirstOrDefault(),
            _ => null
        };

        TimeSpan totalDuration = headVersion?.Duration ?? mediaItem.GetDurationForPlayout();
        if (totalDuration <= TimeSpan.Zero)
        {
            totalDuration = TimeSpan.FromMinutes(30);
        }

        // 1. Chapters
        if (headVersion?.Chapters != null && headVersion.Chapters.Count > 0)
        {
            var orderedChapters = headVersion.Chapters.OrderBy(c => c.StartTime).ToList();
            var segments = new List<MediaSegment>();
            for (int i = 0; i < orderedChapters.Count; i++)
            {
                MediaChapter ch = orderedChapters[i];
                TimeSpan start = ch.StartTime;
                TimeSpan end = ch.EndTime > ch.StartTime
                    ? ch.EndTime
                    : (i + 1 < orderedChapters.Count ? orderedChapters[i + 1].StartTime : totalDuration);
                TimeSpan dur = end - start;
                if (dur > TimeSpan.Zero)
                {
                    segments.Add(new MediaSegment(start, dur, IsChapterEnd: true));
                }
            }
            if (segments.Count > 0)
            {
                return segments;
            }
        }

        // 2. MediaSkips
        if (mediaItem.MediaSkips != null && mediaItem.MediaSkips.Count > 0)
        {
            var orderedSkips = mediaItem.MediaSkips.OrderBy(s => s.Start).ToList();
            var segments = new List<MediaSegment>();
            TimeSpan currentIn = TimeSpan.Zero;

            foreach (MediaSkip skip in orderedSkips)
            {
                if (skip.Start > currentIn && skip.Start <= totalDuration)
                {
                    segments.Add(new MediaSegment(currentIn, skip.Start - currentIn, IsChapterEnd: true));
                    currentIn = skip.End > skip.Start ? skip.End : skip.Start;
                }
                else if (skip.End > currentIn)
                {
                    currentIn = skip.End;
                }
            }

            if (currentIn < totalDuration)
            {
                segments.Add(new MediaSegment(currentIn, totalDuration - currentIn, IsChapterEnd: false));
            }

            if (segments.Count > 0)
            {
                return segments;
            }
        }

        return [new MediaSegment(TimeSpan.Zero, totalDuration, IsChapterEnd: false)];
    }

    public static List<PlayoutItem> BuildItemWithCommercials(
        IEnumerable<ProgramScheduleItemCommercial> commercials,
        MediaItem mediaItem,
        DateTimeOffset itemStartTime,
        TimeSpan itemDuration,
        int playoutId,
        int guideGroup,
        string customTitle,
        string schedulingContext,
        IMediaCollectionRepository repository = null,
        Random random = null)
    {
        var commList = commercials?.ToList() ?? [];
        if (commList.Count == 0)
        {
            return
            [
                new PlayoutItem
                {
                    PlayoutId = playoutId,
                    MediaItemId = mediaItem.Id,
                    Start = itemStartTime.UtcDateTime,
                    Finish = (itemStartTime + itemDuration).UtcDateTime,
                    InPoint = TimeSpan.Zero,
                    OutPoint = itemDuration,
                    GuideGroup = guideGroup,
                    FillerKind = FillerKind.None,
                    CustomTitle = customTitle,
                    SchedulingContext = schedulingContext
                }
            ];
        }

        var prerollCommercials = commList
            .Where(c => GetEffectivePlacement(c.Placement, c.CommercialPreset?.Kind) == CommercialBreakPlacement.BeforeItem)
            .ToList();

        var midrollCommercials = commList
            .Where(c => GetEffectivePlacement(c.Placement, c.CommercialPreset?.Kind) == CommercialBreakPlacement.MidrollChapters)
            .ToList();

        var postrollCommercials = commList
            .Where(c => GetEffectivePlacement(c.Placement, c.CommercialPreset?.Kind) == CommercialBreakPlacement.AfterItem)
            .ToList();

        var result = new List<PlayoutItem>();
        DateTimeOffset cur = itemStartTime;

        // 1. Prerolls
        foreach (ProgramScheduleItemCommercial comm in prerollCommercials)
        {
            List<MediaItem> items = ResolveCommercialMediaItemsSync(comm.CommercialPreset, repository, random);
            foreach (MediaItem cItem in items)
            {
                TimeSpan cDur = GetMediaDuration(cItem);
                if (cDur <= TimeSpan.Zero) cDur = TimeSpan.FromMinutes(1);

                result.Add(new PlayoutItem
                {
                    PlayoutId = playoutId,
                    MediaItemId = cItem.Id,
                    Start = cur.UtcDateTime,
                    Finish = (cur + cDur).UtcDateTime,
                    InPoint = TimeSpan.Zero,
                    OutPoint = cDur,
                    GuideGroup = guideGroup,
                    FillerKind = FillerKind.PreRoll,
                    CustomTitle = customTitle,
                    SchedulingContext = schedulingContext
                });

                cur += cDur;
            }
        }

        // 2. Content & Midrolls
        if (midrollCommercials.Count > 0)
        {
            List<MediaSegment> segments = GetMediaSegments(mediaItem);
            if (segments.Count == 1 && !segments[0].IsChapterEnd && itemDuration > TimeSpan.FromMinutes(2))
            {
                TimeSpan half = TimeSpan.FromTicks(itemDuration.Ticks / 2);
                segments =
                [
                    new MediaSegment(TimeSpan.Zero, half, IsChapterEnd: true),
                    new MediaSegment(half, itemDuration - half, IsChapterEnd: false)
                ];
            }

            foreach (MediaSegment seg in segments)
            {
                result.Add(new PlayoutItem
                {
                    PlayoutId = playoutId,
                    MediaItemId = mediaItem.Id,
                    Start = cur.UtcDateTime,
                    Finish = (cur + seg.Duration).UtcDateTime,
                    InPoint = seg.InPoint,
                    OutPoint = seg.InPoint + seg.Duration,
                    GuideGroup = guideGroup,
                    FillerKind = FillerKind.None,
                    CustomTitle = customTitle,
                    SchedulingContext = schedulingContext
                });

                cur += seg.Duration;

                if (seg.IsChapterEnd)
                {
                    foreach (ProgramScheduleItemCommercial comm in midrollCommercials)
                    {
                        List<MediaItem> midItems = ResolveCommercialMediaItemsSync(comm.CommercialPreset, repository, random);
                        foreach (MediaItem mItem in midItems)
                        {
                            TimeSpan mDur = GetMediaDuration(mItem);
                            if (mDur <= TimeSpan.Zero) mDur = TimeSpan.FromMinutes(1);

                            result.Add(new PlayoutItem
                            {
                                PlayoutId = playoutId,
                                MediaItemId = mItem.Id,
                                Start = cur.UtcDateTime,
                                Finish = (cur + mDur).UtcDateTime,
                                InPoint = TimeSpan.Zero,
                                OutPoint = mDur,
                                GuideGroup = guideGroup,
                                FillerKind = FillerKind.MidRoll,
                                CustomTitle = customTitle,
                                SchedulingContext = schedulingContext
                            });

                            cur += mDur;
                        }
                    }
                }
            }
        }
        else
        {
            result.Add(new PlayoutItem
            {
                PlayoutId = playoutId,
                MediaItemId = mediaItem.Id,
                Start = cur.UtcDateTime,
                Finish = (cur + itemDuration).UtcDateTime,
                InPoint = TimeSpan.Zero,
                OutPoint = itemDuration,
                GuideGroup = guideGroup,
                FillerKind = FillerKind.None,
                CustomTitle = customTitle,
                SchedulingContext = schedulingContext
            });

            cur += itemDuration;
        }

        // 3. Postrolls
        foreach (ProgramScheduleItemCommercial comm in postrollCommercials)
        {
            List<MediaItem> items = ResolveCommercialMediaItemsSync(comm.CommercialPreset, repository, random);
            foreach (MediaItem cItem in items)
            {
                TimeSpan cDur = GetMediaDuration(cItem);
                if (cDur <= TimeSpan.Zero) cDur = TimeSpan.FromMinutes(1);

                result.Add(new PlayoutItem
                {
                    PlayoutId = playoutId,
                    MediaItemId = cItem.Id,
                    Start = cur.UtcDateTime,
                    Finish = (cur + cDur).UtcDateTime,
                    InPoint = TimeSpan.Zero,
                    OutPoint = cDur,
                    GuideGroup = guideGroup,
                    FillerKind = FillerKind.PostRoll,
                    CustomTitle = customTitle,
                    SchedulingContext = schedulingContext
                });

                cur += cDur;
            }
        }

        return result;
    }

    public static List<CommercialQueueItem> BuildPlaylistQueueItems(
        PlaylistItem playlistItem,
        List<MediaItem> sortedItems,
        IMediaCollectionRepository repository = null,
        Random random = null)
    {
        var result = new List<CommercialQueueItem>();
        var commList = playlistItem.Commercials ?? [];

        var prerollCommercials = commList
            .Where(c => GetEffectivePlacement(c.Placement, c.CommercialPreset?.Kind) == CommercialBreakPlacement.BeforeItem)
            .ToList();

        var midrollCommercials = commList
            .Where(c => GetEffectivePlacement(c.Placement, c.CommercialPreset?.Kind) == CommercialBreakPlacement.MidrollChapters)
            .ToList();

        var postrollCommercials = commList
            .Where(c => GetEffectivePlacement(c.Placement, c.CommercialPreset?.Kind) == CommercialBreakPlacement.AfterItem)
            .ToList();

        foreach (MediaItem contentItem in sortedItems)
        {
            // Prerolls
            foreach (PlaylistItemCommercial comm in prerollCommercials)
            {
                List<MediaItem> items = ResolveCommercialMediaItemsSync(comm.CommercialPreset, repository, random);
                foreach (MediaItem cItem in items)
                {
                    TimeSpan dur = GetMediaDuration(cItem);
                    if (dur <= TimeSpan.Zero) dur = TimeSpan.FromMinutes(1);
                    result.Add(new CommercialQueueItem(cItem, FillerKind.PreRoll, TimeSpan.Zero, dur));
                }
            }

            // Content & Midrolls
            TimeSpan contentDuration = GetMediaDuration(contentItem);
            if (contentDuration <= TimeSpan.Zero) contentDuration = TimeSpan.FromMinutes(30);

            if (midrollCommercials.Count > 0)
            {
                List<MediaSegment> segments = GetMediaSegments(contentItem);
                if (segments.Count == 1 && !segments[0].IsChapterEnd && contentDuration > TimeSpan.FromMinutes(2))
                {
                    TimeSpan half = TimeSpan.FromTicks(contentDuration.Ticks / 2);
                    segments =
                    [
                        new MediaSegment(TimeSpan.Zero, half, IsChapterEnd: true),
                        new MediaSegment(half, contentDuration - half, IsChapterEnd: false)
                    ];
                }

                foreach (MediaSegment seg in segments)
                {
                    result.Add(new CommercialQueueItem(contentItem, FillerKind.None, seg.InPoint, seg.Duration));

                    if (seg.IsChapterEnd)
                    {
                        foreach (PlaylistItemCommercial comm in midrollCommercials)
                        {
                            List<MediaItem> midItems = ResolveCommercialMediaItemsSync(comm.CommercialPreset, repository, random);
                            foreach (MediaItem mItem in midItems)
                            {
                                TimeSpan mDur = GetMediaDuration(mItem);
                                if (mDur <= TimeSpan.Zero) mDur = TimeSpan.FromMinutes(1);
                                result.Add(new CommercialQueueItem(mItem, FillerKind.MidRoll, TimeSpan.Zero, mDur));
                            }
                        }
                    }
                }
            }
            else
            {
                result.Add(new CommercialQueueItem(contentItem, FillerKind.None, TimeSpan.Zero, contentDuration));
            }

            // Postrolls
            foreach (PlaylistItemCommercial comm in postrollCommercials)
            {
                List<MediaItem> items = ResolveCommercialMediaItemsSync(comm.CommercialPreset, repository, random);
                foreach (MediaItem cItem in items)
                {
                    TimeSpan dur = GetMediaDuration(cItem);
                    if (dur <= TimeSpan.Zero) dur = TimeSpan.FromMinutes(1);
                    result.Add(new CommercialQueueItem(cItem, FillerKind.PostRoll, TimeSpan.Zero, dur));
                }
            }
        }

        return result;
    }
}
