using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Services;

/// <summary>
/// Serviço de background responsável pelo Modo Preditivo e PreCache Zero-Delay no Next (HMCast 3.0).
/// Inicia o INextSessionWorker antecipadamente para canais com IdleBehavior = PreCache,
/// PlayoutMode = Predictive e canais de Rádio.
/// </summary>
public class PredictiveWarmupService(
    IServiceScopeFactory serviceScopeFactory,
    IFFmpegSegmenterService ffmpegSegmenterService,
    ILogger<PredictiveWarmupService> logger,
    SystemStartup systemStartup = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        logger.LogInformation("Predictive Warmup Service started");

        if (systemStartup != null)
        {
            await systemStartup.WaitForDatabase(stoppingToken);
            await systemStartup.WaitForDatabaseCleaned(stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }

        try
        {
            // Aquecimento imediato de canais PreCache Zero-Delay na inicialização
            await WarmUpPreCacheChannels(stoppingToken);
        }
        catch (Exception ex) when (ex is not (TaskCanceledException or OperationCanceledException))
        {
            logger.LogWarning(ex, "Error during initial pre-cache warmup");
        }

        // Aguarda antes de começar a varrer periodicamente
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await WarmUpAllEligibleChannels(stoppingToken);
            }
            catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Error during predictive warmup cycle");
            }

            // Loop de 5 segundos para verificação periódica
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }

        logger.LogInformation("Predictive Warmup Service shutting down");
    }

    public async Task WarmUpPreCacheChannels(CancellationToken cancellationToken)
    {
        using IServiceScope scope = serviceScopeFactory.CreateScope();
        IChannelRepository channelRepository = scope.ServiceProvider.GetRequiredService<IChannelRepository>();
        IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        List<Channel> allChannels = await channelRepository.GetAll(cancellationToken);

        List<Channel> preCacheChannels = allChannels
            .Where(c => c.IsEnabled && c.IdleBehavior == ChannelIdleBehavior.PreCache)
            .ToList();

        foreach (Channel channel in preCacheChannels)
        {
            await WarmUpChannel(channel, mediator, cancellationToken);
        }
    }

    public async Task WarmUpAllEligibleChannels(CancellationToken cancellationToken)
    {
        using IServiceScope scope = serviceScopeFactory.CreateScope();
        IChannelRepository channelRepository = scope.ServiceProvider.GetRequiredService<IChannelRepository>();
        IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        List<Channel> allChannels = await channelRepository.GetAll(cancellationToken);

        // 1. Canais com IdleBehavior == PreCache
        List<Channel> preCacheChannels = allChannels
            .Where(c => c.IsEnabled && c.IdleBehavior == ChannelIdleBehavior.PreCache)
            .ToList();

        foreach (Channel channel in preCacheChannels)
        {
            await WarmUpChannel(channel, mediator, cancellationToken);
        }

        // 2. Canais com PlayoutMode == Predictive
        List<Channel> predictiveChannels = allChannels
            .Where(c => c.IsEnabled && c.PlayoutMode == ChannelPlayoutMode.Predictive)
            .ToList();

        foreach (Channel channel in predictiveChannels)
        {
            await WarmUpChannel(channel, mediator, cancellationToken);
        }

        // 3. Canais com Mode == Radio
        List<Channel> radioChannels = allChannels
            .Where(c => c.IsEnabled && c.Mode == ChannelMode.Radio)
            .ToList();

        foreach (Channel radio in radioChannels)
        {
            await WarmUpChannel(radio, mediator, cancellationToken);
        }
    }

    private async Task WarmUpChannel(Channel channel, IMediator mediator, CancellationToken cancellationToken)
    {
        if (ffmpegSegmenterService.TryGetWorker(channel.Number, out _) || ffmpegSegmenterService.IsActive(channel.Number))
        {
            logger.LogDebug(
                "Channel {ChannelNumber} already has an active worker or session, skipping warmup",
                channel.Number);
            return;
        }

        // Em ambiente de teste de fumaça inicializando em banco limpo, aguarda até o playout estar sincronizado
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ETV_SMOKE_MEDIA_DIR")))
        {
            string playoutFolder = Path.Combine(FileSystemLayout.NextPlayoutsFolder, channel.Number, "current");
            if (!Directory.Exists(playoutFolder))
            {
                logger.LogDebug(
                    "Channel {ChannelNumber} playout folder does not exist yet ({Folder}), skipping warmup for now",
                    channel.Number,
                    playoutFolder);
                return;
            }
        }

        logger.LogInformation(
            "Starting warmup session for channel {ChannelNumber} ({ChannelName})",
            channel.Number,
            channel.Name);

        var request = new StartFFmpegNextSession(
            channel.Number,
            "segmenter",
            "http",
            "localhost:8409",
            string.Empty,
            string.Empty,
            false);

        await mediator.Send(request, cancellationToken);
    }
}
