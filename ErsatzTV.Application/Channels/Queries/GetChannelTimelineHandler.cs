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
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;

namespace ErsatzTV.Application.Channels;

public class GetChannelTimelineHandler(
    IChannelRepository channelRepository,
    IPlayoutRepository playoutRepository)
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

        Option<Channel> maybeChannel = await channelRepository.GetChannel(request.ChannelId);
        Channel channel = maybeChannel.Match(c => c, () => null);

        string fallbackTitle = await GetFallbackTitle(channel, cancellationToken);

        // 1. Carregar todos os playouts do canal com regras de calendário
        List<Playout> channelPlayouts = await playoutRepository
            .GetPlayoutsByChannelIdForTimeline(request.ChannelId, cancellationToken);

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
        List<PlayoutItem> allItems = await playoutRepository.GetPlayoutItemsInWindow(
            playoutIds,
            request.From.UtcDateTime,
            request.To.UtcDateTime,
            cancellationToken);

        // 3. Obter títulos amigáveis de origem para cada playout
        Dictionary<int, string> sourceTitles = await GetSourceTitles(channelPlayouts, cancellationToken);

        // 4. Determinar horizonte da programação já gerada para playouts ativos
        DateTimeOffset? scheduleGeneratedUntil = null;
        var activePlayouts = channelPlayouts
            .Where(p => p.IsEnabled && (!p.CompletedAt.HasValue || p.CompletedAt.Value > request.From))
            .ToList();

        if (activePlayouts.Count > 0)
        {
            var activePlayoutIds = activePlayouts.Select(p => p.Id).ToList();
            DateTime? maxItemFinishUtc = await playoutRepository
                .GetMaxPlayoutItemFinishUtc(activePlayoutIds, cancellationToken);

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

    private async Task<Dictionary<int, string>> GetSourceTitles(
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
                        string playlistName = await channelRepository.GetPlaylistName(sourceId, cancellationToken);
                        title = playlistName ?? "Playlist";
                        break;
                    case ProgramScheduleSourceKind.Library:
                        string libName = await channelRepository.GetLibraryName(sourceId, cancellationToken);
                        title = libName ?? "Biblioteca";
                        break;
                    case ProgramScheduleSourceKind.Collection:
                        string colName = await channelRepository.GetCollectionName(sourceId, cancellationToken);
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

    private async Task<string> GetFallbackTitle(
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
                string mediaTitle = await channelRepository.GetMediaItemTitle(
                    channel.FallbackSlate.MediaItemId.Value,
                    cancellationToken);
                return $"Fallback: {mediaTitle}";

            case FallbackSlateMode.Collection when channel.FallbackSlate.CollectionId.HasValue:
                string colName = await channelRepository.GetCollectionName(
                    channel.FallbackSlate.CollectionId.Value,
                    cancellationToken);
                return $"Fallback: {colName ?? "Coleção"}";

            case FallbackSlateMode.Playlist when channel.FallbackSlate.PlaylistId.HasValue:
                string plName = await channelRepository.GetPlaylistName(
                    channel.FallbackSlate.PlaylistId.Value,
                    cancellationToken);
                return $"Fallback: {plName ?? "Playlist"}";

            default:
                return "Sem fallback: o canal mostrará a tela de erro";
        }
    }
}
