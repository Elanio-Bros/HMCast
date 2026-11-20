using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Core.Streaming;

public class ChannelPreCacheService : IChannelPreCacheService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<ChannelPreCacheService> _logger;
    private readonly IPlayoutCalendarEvaluator _playoutCalendarEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, PreCachedChannelSession> _sessions = new();

    public ChannelPreCacheService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<ChannelPreCacheService> logger)
        : this(serviceScopeFactory, logger, null, null)
    {
    }

    public ChannelPreCacheService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<ChannelPreCacheService> logger,
        TimeProvider timeProvider)
        : this(serviceScopeFactory, logger, null, timeProvider)
    {
    }

    // Construtor interno para testes unitários que fornecem evaluator mockado diretamente e/ou timeProvider
    internal ChannelPreCacheService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<ChannelPreCacheService> logger,
        IPlayoutCalendarEvaluator playoutCalendarEvaluator,
        TimeProvider timeProvider = null)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
        _playoutCalendarEvaluator = playoutCalendarEvaluator;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Option<PreCachedChannelSession> GetPreCachedSession(string channelNumber) =>
        GetPreCachedSession(channelNumber, _timeProvider.GetUtcNow());

    public Option<PreCachedChannelSession> GetPreCachedSession(string channelNumber, DateTimeOffset now)
    {
        DateTimeOffset nowUtc = now.ToUniversalTime();

        if (_sessions.TryGetValue(channelNumber, out PreCachedChannelSession session))
        {
            if (nowUtc >= session.ItemStart.ToUniversalTime() && nowUtc < session.Until.ToUniversalTime())
            {
                return session;
            }

            // Sessão expirada ou não cobre o instante atual: remove do cache
            _sessions.TryRemove(channelNumber, out _);
        }

        return Option<PreCachedChannelSession>.None;
    }

    public Task WarmupChannel(string channelNumber, CancellationToken cancellationToken) =>
        WarmupChannel(channelNumber, _timeProvider.GetUtcNow(), cancellationToken);

    public async Task WarmupChannel(string channelNumber, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            using IServiceScope scope = _serviceScopeFactory.CreateScope();
            IChannelRepository channelRepository = scope.ServiceProvider.GetRequiredService<IChannelRepository>();

            Option<Channel> maybeChannel = await channelRepository.GetByNumber(channelNumber);
            if (maybeChannel.IsNone)
            {
                return;
            }

            Channel channel = (Channel)maybeChannel;
            if (channel.IdleBehavior != ChannelIdleBehavior.PreCache)
            {
                return;
            }

            DateTimeOffset nowUtc = now.ToUniversalTime();
            IPlayoutCalendarEvaluator calendarEvaluator = _playoutCalendarEvaluator ?? scope.ServiceProvider.GetService<IPlayoutCalendarEvaluator>();
            Playout activePlayout = calendarEvaluator != null && channel.Playouts != null
                ? calendarEvaluator.SelectActivePlayout(channel.Playouts, nowUtc).Match(p => p, () => null)
                : (channel.Playouts != null
                    ? ChannelScheduleResolver.ResolveActivePlayout(channel.Playouts, nowUtc).Match(p => p, () => null)
                    : null);
            if (activePlayout is null || activePlayout.Items is null || activePlayout.Items.Count == 0)
            {
                Invalidate(channelNumber);
                return;
            }

            // HMCast 3.0 (T11.21): normaliza comparações de data para UTC, evitando que horários salvos em UTC
            // sejam interpretados como locais (-03:00) ao serem comparados com DateTimeOffset.
            DateTime nowUtcDateTime = nowUtc.UtcDateTime;

            PlayoutItem currentItem = activePlayout.Items.FirstOrDefault(i =>
            {
                DateTime itemStartUtc = DateTime.SpecifyKind(i.Start, DateTimeKind.Utc);
                DateTime itemFinishUtc = DateTime.SpecifyKind(i.Finish, DateTimeKind.Utc);
                return itemStartUtc <= nowUtcDateTime && itemFinishUtc > nowUtcDateTime;
            });

            if (currentItem is null)
            {
                // Lacuna (gap) ou sem item cobrindo o instante: invalida sessão antiga (cai no fallback)
                Invalidate(channelNumber);
                return;
            }

            DateTimeOffset currentItemStartOffset = new DateTimeOffset(DateTime.SpecifyKind(currentItem.Start, DateTimeKind.Utc));
            DateTimeOffset currentItemFinishOffset = new DateTimeOffset(DateTime.SpecifyKind(currentItem.Finish, DateTimeKind.Utc));
            DateTimeOffset until = currentItemFinishOffset;

            // HMCast 3.0 (T11.8 / D15): Fim da janela: CortarNoHorario
            if (activePlayout.WindowEndBehavior == PlayoutWindowEndBehavior.CortarNoHorario && calendarEvaluator != null)
            {
                var windows = calendarEvaluator.GetEffectiveWindows(
                    activePlayout,
                    channel.Playouts ?? new List<Playout> { activePlayout },
                    nowUtc.AddDays(-1),
                    nowUtc.AddDays(2));
                var maybeWin = windows.Find(w => w.Contains(nowUtc) || (w.Start <= nowUtc && w.End > nowUtc));
                foreach (var win in maybeWin)
                {
                    if (until > win.End)
                    {
                        until = win.End;
                    }
                }
            }

            PlayoutItem nextItem = activePlayout.Items.FirstOrDefault(i =>
            {
                DateTime itemStartUtc = DateTime.SpecifyKind(i.Start, DateTimeKind.Utc);
                return itemStartUtc >= currentItemFinishOffset.UtcDateTime;
            });

            // Entrando no meio de um item, o deslocamento (seek) é agora - início do item (somando o ponto de entrada)
            TimeSpan seek = (nowUtc - currentItemStartOffset) + currentItem.InPoint;
            if (seek < TimeSpan.Zero)
            {
                seek = TimeSpan.Zero;
            }

            string mediaPath = ExtractMediaPath(currentItem);

            var session = new PreCachedChannelSession(
                channel.Number,
                channel.Id,
                activePlayout.Id,
                currentItem,
                nextItem,
                mediaPath,
                seek,
                nowUtc,
                currentItemStartOffset,
                currentItemFinishOffset,
                until);

            _sessions[channelNumber] = session;
            _logger.LogDebug(
                "PreCache warmed up in RAM for channel {ChannelNumber} at seek {Seek} (valid until {Until})",
                channelNumber,
                seek,
                until);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to warmup PreCache for channel {ChannelNumber}", channelNumber);
        }
    }

    public async Task WarmupAllPreCacheChannels(CancellationToken cancellationToken)
    {
        try
        {
            using IServiceScope scope = _serviceScopeFactory.CreateScope();
            IChannelRepository channelRepository = scope.ServiceProvider.GetRequiredService<IChannelRepository>();

            List<Channel> channels = await channelRepository.GetAll(cancellationToken);
            List<Channel> preCacheChannels = channels
                .Where(c => c.IsEnabled && c.IdleBehavior == ChannelIdleBehavior.PreCache)
                .ToList();

            foreach (Channel channel in preCacheChannels)
            {
                await WarmupChannel(channel.Number, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to warmup all PreCache channels");
        }
    }

    public void UpdateSeek(string channelNumber, TimeSpan newSeek)
    {
        if (_sessions.TryGetValue(channelNumber, out PreCachedChannelSession session))
        {
            _sessions[channelNumber] = session with { CurrentSeek = newSeek };
        }
    }

    public void UpdateAllSeeks()
    {
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        foreach (KeyValuePair<string, PreCachedChannelSession> kvp in _sessions)
        {
            if (nowUtc >= kvp.Value.ItemStart.ToUniversalTime() && nowUtc < kvp.Value.Until.ToUniversalTime())
            {
                TimeSpan newSeek = (nowUtc - kvp.Value.ItemStart.ToUniversalTime()) + kvp.Value.CurrentItem.InPoint;
                if (newSeek < TimeSpan.Zero)
                {
                    newSeek = TimeSpan.Zero;
                }
                _sessions[kvp.Key] = kvp.Value with { CurrentSeek = newSeek };

                // Se faltam menos de 5 segundos para o fim do item, renova o pré-cache preparando o item seguinte
                if (kvp.Value.Until.ToUniversalTime() - nowUtc <= TimeSpan.FromSeconds(5))
                {
                    _ = Task.Run(() => WarmupChannel(kvp.Key, kvp.Value.Until.AddSeconds(1), CancellationToken.None));
                }
            }
            else
            {
                // Sessão expirada: remove e renova para o instante atual
                _sessions.TryRemove(kvp.Key, out _);
                _ = Task.Run(() => WarmupChannel(kvp.Key, nowUtc, CancellationToken.None));
            }
        }
    }

    public void Invalidate(string channelNumber)
    {
        _sessions.TryRemove(channelNumber, out _);
    }

    public void CacheSession(PreCachedChannelSession session)
    {
        if (session != null && !string.IsNullOrWhiteSpace(session.ChannelNumber))
        {
            _sessions[session.ChannelNumber] = session;
        }
    }

    private static string ExtractMediaPath(PlayoutItem item)
    {
        if (item?.MediaItem == null)
        {
            return string.Empty;
        }

        return item.MediaItem switch
        {
            Episode episode => episode.MediaVersions?.FirstOrDefault()?.MediaFiles?.FirstOrDefault()?.Path ?? string.Empty,
            Movie movie => movie.MediaVersions?.FirstOrDefault()?.MediaFiles?.FirstOrDefault()?.Path ?? string.Empty,
            MusicVideo mv => mv.MediaVersions?.FirstOrDefault()?.MediaFiles?.FirstOrDefault()?.Path ?? string.Empty,
            OtherVideo ov => ov.MediaVersions?.FirstOrDefault()?.MediaFiles?.FirstOrDefault()?.Path ?? string.Empty,
            Song song => song.MediaVersions?.FirstOrDefault()?.MediaFiles?.FirstOrDefault()?.Path ?? string.Empty,
            Image image => image.MediaVersions?.FirstOrDefault()?.MediaFiles?.FirstOrDefault()?.Path ?? string.Empty,
            _ => string.Empty
        };
    }
}
