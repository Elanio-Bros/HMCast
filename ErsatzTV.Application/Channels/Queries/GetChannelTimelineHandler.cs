using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;
using static LanguageExt.Prelude;

namespace ErsatzTV.Application.Channels;

public class GetChannelTimelineHandler(IDbContextFactory<TvContext> dbContextFactory)
    : IRequestHandler<GetChannelTimeline, PagedChannelTimelineViewModel>
{
    public async Task<PagedChannelTimelineViewModel> Handle(
        GetChannelTimeline request,
        CancellationToken cancellationToken)
    {
        if (request.From >= request.To)
        {
            return new PagedChannelTimelineViewModel(
                0,
                new List<ChannelTimelineItemViewModel>(),
                request.PageNumber,
                request.PageSize);
        }

        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        Channel channel = await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.FallbackSlate)
            .FirstOrDefaultAsync(c => c.Id == request.ChannelId, cancellationToken);

        string fallbackTitle = await GetFallbackTitle(dbContext, channel, cancellationToken);

        // 1. Carregar todos os playouts do canal com regras de calendário
        List<Playout> channelPlayouts = await dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.CalendarRules)
            .Include(p => p.ProgramSchedule)
            .Where(p => p.ChannelId == request.ChannelId)
            .ToListAsync(cancellationToken);

        if (channelPlayouts.Count == 0)
        {
            TimeSpan duration = request.To - request.From;
            var gap = new ChannelTimelineItemViewModel(
                null,
                string.Empty,
                string.Empty,
                fallbackTitle,
                request.From,
                request.To,
                FormatDuration(duration),
                string.Empty,
                IsGap: true,
                FillerKind: Option<FillerKind>.None,
                SchedulingContext: string.Empty,
                IsScheduleNotGenerated: false,
                IsPeriodEnd: true);

            return new PagedChannelTimelineViewModel(
                1,
                new List<ChannelTimelineItemViewModel> { gap },
                request.PageNumber,
                request.PageSize);
        }

        var playoutIds = channelPlayouts.Select(p => p.Id).ToList();

        // 2. Carregar todos os itens dos playouts do canal que possam cobrir a janela
        List<PlayoutItem> allItems = await dbContext.PlayoutItems
            .AsNoTracking()
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).EpisodeMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).Season.Show.ShowMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Episode).Season.SeasonMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Movie).MovieMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).MusicVideoMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as MusicVideo).Artist.ArtistMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as OtherVideo).OtherVideoMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Song).SongMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as Image).ImageMetadata)
            .Include(i => i.MediaItem)
                .ThenInclude(mi => (mi as RemoteStream).RemoteStreamMetadata)
            .Where(i => playoutIds.Contains(i.PlayoutId))
            .Where(i => i.Start < request.To.UtcDateTime && i.Finish > request.From.UtcDateTime)
            .OrderBy(i => i.Start)
            .ToListAsync(cancellationToken);

        // 3. Obter títulos amigáveis de origem para cada playout
        Dictionary<int, string> sourceTitles = await GetSourceTitles(dbContext, channelPlayouts, cancellationToken);

        // 4. Determinar horizonte da programação já gerada para playouts ativos
        DateTimeOffset? scheduleGeneratedUntil = null;
        var activePlayouts = channelPlayouts
            .Where(p => p.IsEnabled && (!p.CompletedAt.HasValue || p.CompletedAt.Value > request.From))
            .ToList();

        if (activePlayouts.Count > 0)
        {
            var activePlayoutIds = activePlayouts.Select(p => p.Id).ToList();
            DateTime? maxItemFinishUtc = await dbContext.PlayoutItems
                .Where(i => activePlayoutIds.Contains(i.PlayoutId))
                .MaxAsync(i => (DateTime?)i.Finish, cancellationToken);

            if (maxItemFinishUtc.HasValue)
            {
                scheduleGeneratedUntil = new DateTimeOffset(maxItemFinishUtc.Value, TimeSpan.Zero).ToOffset(request.From.Offset);
            }
        }

        // 5. Executar o resolvedor da timeline unificada (ou união ingênua se mutação for solicitada)
        IReadOnlyList<ChannelTimelineEntry> entries = request.UseNaiveUnion
            ? ChannelTimelineCalculator.BuildNaiveUnion(channelPlayouts, allItems, request.From, request.To)
            : ChannelTimelineCalculator.Build(
                channelPlayouts,
                allItems,
                request.From,
                request.To,
                scheduleGeneratedUntil: scheduleGeneratedUntil,
                fallbackTitle: fallbackTitle);

        // 6. Projetar para ViewModels preservando o offset do solicitante
        TimeSpan targetOffset = request.From.Offset;

        var viewModels = entries.Select(e =>
        {
            DateTimeOffset itemStart = e.Start.ToOffset(targetOffset);
            DateTimeOffset itemFinish = e.Finish.ToOffset(targetOffset);
            TimeSpan duration = itemFinish - itemStart;

            if (e.IsScheduleNotGenerated)
            {
                return new ChannelTimelineItemViewModel(
                    null,
                    string.Empty,
                    string.Empty,
                    e.CustomTitle ?? "Programação gerada até",
                    itemStart,
                    itemFinish,
                    FormatDuration(duration),
                    string.Empty,
                    IsGap: false,
                    FillerKind: Option<FillerKind>.None,
                    SchedulingContext: string.Empty,
                    IsScheduleNotGenerated: true,
                    IsPeriodEnd: e.IsPeriodEnd);
            }

            if (e.IsGap)
            {
                return new ChannelTimelineItemViewModel(
                    null,
                    string.Empty,
                    string.Empty,
                    e.CustomTitle ?? fallbackTitle,
                    itemStart,
                    itemFinish,
                    FormatDuration(duration),
                    string.Empty,
                    IsGap: true,
                    FillerKind: Option<FillerKind>.None,
                    SchedulingContext: string.Empty,
                    IsScheduleNotGenerated: false,
                    IsPeriodEnd: e.IsPeriodEnd);
            }

            Playout p = e.Playout;
            PlayoutItem item = e.Item;

            string playoutName = GetPlayoutName(p);
            string sourceTitle = sourceTitles.GetValueOrDefault(p.Id, string.Empty);
            string title = string.IsNullOrWhiteSpace(item?.CustomTitle)
                ? (item?.MediaItem != null ? ErsatzTV.Application.Playouts.Mapper.GetDisplayTitle(item.MediaItem, Optional(item.ChapterTitle)) : "Item")
                : item.CustomTitle;

            return new ChannelTimelineItemViewModel(
                p.Id,
                playoutName,
                sourceTitle,
                title,
                itemStart,
                itemFinish,
                FormatDuration(duration),
                item?.CustomTitle ?? string.Empty,
                IsGap: false,
                FillerKind: item != null ? Optional(item.FillerKind) : Option<FillerKind>.None,
                SchedulingContext: item?.SchedulingContext ?? string.Empty,
                IsScheduleNotGenerated: false,
                IsPeriodEnd: e.IsPeriodEnd);
        }).ToList();

        // 6. Paginação limpa e eficiente
        int totalCount = viewModels.Count;
        int pageNum = Math.Max(1, request.PageNumber);
        int skip = (pageNum - 1) * request.PageSize;
        List<ChannelTimelineItemViewModel> page = viewModels.Skip(skip).Take(request.PageSize).ToList();

        return new PagedChannelTimelineViewModel(totalCount, page, pageNum, request.PageSize);
    }

    private static string GetPlayoutName(Playout playout)
    {
        if (playout == null)
        {
            return string.Empty;
        }

        if (playout.ProgramSchedule != null && !string.IsNullOrWhiteSpace(playout.ProgramSchedule.Name))
        {
            return playout.ProgramSchedule.Name;
        }

        if (!string.IsNullOrWhiteSpace(playout.ScheduleFile))
        {
            return Path.GetFileNameWithoutExtension(playout.ScheduleFile);
        }

        return $"Playout {playout.Id}";
    }

    private static async Task<Dictionary<int, string>> GetSourceTitles(
        TvContext dbContext,
        List<Playout> playouts,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, string>();
        foreach (Playout playout in playouts)
        {
            string title = playout.SourceKind switch
            {
                ProgramScheduleSourceKind.Schedule => playout.ProgramSchedule?.Name ?? "Grade",
                ProgramScheduleSourceKind.Folder => !string.IsNullOrWhiteSpace(playout.Folder) ? playout.Folder : "Pasta",
                _ => string.Empty
            };

            if (string.IsNullOrEmpty(title) && playout.SourceId.HasValue)
            {
                int sourceId = playout.SourceId.Value;
                switch (playout.SourceKind)
                {
                    case ProgramScheduleSourceKind.Playlist:
                        string playlistName = await dbContext.Playlists
                            .Where(pl => pl.Id == sourceId)
                            .Select(pl => pl.Name)
                            .FirstOrDefaultAsync(cancellationToken);
                        title = playlistName ?? "Playlist";
                        break;
                    case ProgramScheduleSourceKind.Library:
                        string libName = await dbContext.Libraries
                            .Where(l => l.Id == sourceId)
                            .Select(l => l.Name)
                            .FirstOrDefaultAsync(cancellationToken);
                        title = libName ?? "Biblioteca";
                        break;
                    case ProgramScheduleSourceKind.Collection:
                        string colName = await dbContext.Collections
                            .Where(c => c.Id == sourceId)
                            .Select(c => c.Name)
                            .FirstOrDefaultAsync(cancellationToken);
                        title = colName ?? "Coleção";
                        break;
                    case ProgramScheduleSourceKind.MediaItem:
                        title = "Mídia";
                        break;
                }
            }

            result[playout.Id] = string.IsNullOrWhiteSpace(title) ? playout.SourceKind.ToString() : title;
        }

        return result;
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        if (duration >= TimeSpan.FromHours(24))
        {
            var ms = string.Format(CultureInfo.InvariantCulture, @"{0:mm\:ss}", duration);
            return $"{(int)duration.TotalHours}:{ms}";
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            duration.TotalHours >= 1 ? @"{0:h\:mm\:ss}" : @"{0:mm\:ss}",
            duration);
    }

    private static async Task<string> GetFallbackTitle(
        TvContext dbContext,
        Channel channel,
        CancellationToken cancellationToken)
    {
        if (channel?.FallbackSlate == null || channel.FallbackSlate.Mode == FallbackSlateMode.Disabled)
        {
            return "Sem fallback: o canal mostrará a tela de erro";
        }

        switch (channel.FallbackSlate.Mode)
        {
            case FallbackSlateMode.SingleMedia when channel.FallbackSlate.MediaItemId.HasValue:
                string mediaTitle = await GetMediaItemTitle(dbContext, channel.FallbackSlate.MediaItemId.Value, cancellationToken);
                return $"Fallback: {mediaTitle}";

            case FallbackSlateMode.Collection when channel.FallbackSlate.CollectionId.HasValue:
                string colName = await dbContext.Collections
                    .Where(c => c.Id == channel.FallbackSlate.CollectionId.Value)
                    .Select(c => c.Name)
                    .FirstOrDefaultAsync(cancellationToken);
                return $"Fallback: {colName ?? "Coleção"}";

            case FallbackSlateMode.Playlist when channel.FallbackSlate.PlaylistId.HasValue:
                string plName = await dbContext.Playlists
                    .Where(p => p.Id == channel.FallbackSlate.PlaylistId.Value)
                    .Select(p => p.Name)
                    .FirstOrDefaultAsync(cancellationToken);
                return $"Fallback: {plName ?? "Playlist"}";

            default:
                return "Sem fallback: o canal mostrará a tela de erro";
        }
    }

    private static async Task<string> GetMediaItemTitle(
        TvContext dbContext,
        int mediaItemId,
        CancellationToken cancellationToken)
    {
        string movieTitle = await dbContext.MovieMetadata
            .Where(mm => mm.MovieId == mediaItemId)
            .Select(mm => mm.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(movieTitle))
        {
            return movieTitle;
        }

        string epTitle = await dbContext.EpisodeMetadata
            .Where(em => em.EpisodeId == mediaItemId)
            .Select(em => em.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(epTitle))
        {
            return epTitle;
        }

        string songTitle = await dbContext.SongMetadata
            .Where(sm => sm.SongId == mediaItemId)
            .Select(sm => sm.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(songTitle))
        {
            return songTitle;
        }

        string otherTitle = await dbContext.OtherVideoMetadata
            .Where(ovm => ovm.OtherVideoId == mediaItemId)
            .Select(ovm => ovm.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(otherTitle))
        {
            return otherTitle;
        }

        return "Mídia";
    }
}
