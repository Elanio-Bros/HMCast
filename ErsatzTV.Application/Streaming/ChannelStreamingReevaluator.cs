using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Streaming;

public class ChannelStreamingReevaluator : IChannelStreamingReevaluator
{
    private readonly IDbContextFactory<TvContext> _dbContextFactory;
    private readonly IFFmpegSegmenterService _ffmpegSegmenterService;
    private readonly ILogger<ChannelStreamingReevaluator> _logger;

    public ChannelStreamingReevaluator(
        IDbContextFactory<TvContext> dbContextFactory,
        IFFmpegSegmenterService ffmpegSegmenterService,
        ILogger<ChannelStreamingReevaluator> logger)
    {
        _dbContextFactory = dbContextFactory;
        _ffmpegSegmenterService = ffmpegSegmenterService;
        _logger = logger;
    }

    public async Task<bool> ReevaluateChannelIfNeeded(string channelNumber, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(channelNumber) ||
            _ffmpegSegmenterService == null ||
            !_ffmpegSegmenterService.TryGetWorker(channelNumber, out INextSessionWorker worker) ||
            worker == null)
        {
            _logger.LogDebug("Canal {ChannelNumber} não possui worker ativo no segmenter; nenhuma reavaliação necessária.", channelNumber);
            return false;
        }

        DateTimeOffset now = DateTimeOffset.Now;
        ChannelAirState expected = await CalculateExpectedAirState(channelNumber, now, cancellationToken);
        ChannelAirState current = worker.CurrentAirState;

        if (current == null)
        {
            worker.CurrentAirState = expected;
            return false;
        }

        bool changed = ChannelAirState.HasAirChanged(current, expected);
        if (changed)
        {
            _logger.LogInformation(
                "Conteúdo no ar mudou para o canal {ChannelNumber}. Atual: {@Current}, Esperado: {@Expected}. Invocando ReevaluateChannel.",
                channelNumber, current, expected);

            await _ffmpegSegmenterService.ReevaluateChannel(channelNumber, cancellationToken);
            worker.CurrentAirState = expected;
            return true;
        }

        _logger.LogDebug(
            "Conteúdo no ar do canal {ChannelNumber} permanece idêntico. Mantendo ersatztv-channel em execução ininterrupta.",
            channelNumber);

        return false;
    }

    public async Task<ChannelAirState> CalculateExpectedAirState(string channelNumber, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        Channel channel = await dbContext.Channels
            .AsNoTracking()
            .Include(c => c.MirrorSourceChannel)
            .FirstOrDefaultAsync(c => c.Number == channelNumber, cancellationToken);

        if (channel == null)
        {
            return ChannelAirState.Fallback();
        }

        string targetChannelNumber = channelNumber;
        if (channel.PlayoutSource == ChannelPlayoutSource.Mirror && channel.MirrorSourceChannel != null)
        {
            targetChannelNumber = channel.MirrorSourceChannel.Number;
        }

        List<Playout> channelPlayouts = await dbContext.Playouts
            .AsNoTracking()
            .Where(p => p.Channel.Number == targetChannelNumber && p.IsEnabled)
            .Include(p => p.CalendarRules)
            .ToListAsync(cancellationToken);

        channelPlayouts = channelPlayouts
            .Where(p => p.CompletedAt == null || p.CompletedAt.Value > now)
            .ToList();

        if (channelPlayouts.Count == 0)
        {
            return ChannelAirState.Fallback();
        }

        Option<Playout> activePlayout = ChannelScheduleResolver.ResolveActivePlayout(channelPlayouts, now);
        if (activePlayout.IsNone)
        {
            return ChannelAirState.Fallback();
        }

        Playout playout = (Playout)activePlayout;

        List<PlayoutItem> playoutItems = await dbContext.PlayoutItems
            .AsNoTracking()
            .Where(pi => pi.PlayoutId == playout.Id)
            .ToListAsync(cancellationToken);

        DateTime utcNow = now.UtcDateTime;
        PlayoutItem activeItem = playoutItems
            .Where(pi => pi.Start <= utcNow && pi.Finish > utcNow)
            .OrderBy(pi => pi.Start)
            .FirstOrDefault();

        if (activeItem == null)
        {
            return ChannelAirState.Fallback();
        }

        return new ChannelAirState
        {
            PlayoutId = playout.Id,
            MediaItemId = activeItem.MediaItemId,
            Start = activeItem.StartOffset,
            Finish = activeItem.FinishOffset,
            IsFallback = false
        };
    }
}
