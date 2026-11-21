using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Services;

/// <summary>
/// Serviço de background responsável pelo Modo Preditivo e PreCache Zero-Delay (HMCast 3.0).
/// Mantém canais com IdleBehavior = PreCache e canais de Rádio aquecidos em RAM com 0% GPU em repouso.
/// </summary>
public class PredictiveWarmupService(
    IServiceScopeFactory serviceScopeFactory,
    IFFmpegSegmenterService ffmpegSegmenterService,
    IChannelPreCacheService channelPreCacheService,
    ILogger<PredictiveWarmupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        logger.LogInformation("Predictive Warmup Service started");

        try
        {
            // Aquecimento imediato de canais PreCache Zero-Delay na inicialização
            await channelPreCacheService.WarmupAllPreCacheChannels(stoppingToken);
        }
        catch (Exception ex) when (ex is not (TaskCanceledException or OperationCanceledException))
        {
            logger.LogWarning(ex, "Error during initial pre-cache warmup");
        }

        // Aguarda o sistema inicializar antes de começar a varrer
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        int secondsCounter = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // HMCast 3.0: Loop de 1Hz para atualização contínua e precisa de seek em RAM (Zero-Delay < 200ms)
                channelPreCacheService.UpdateAllSeeks();

                // A cada 10 segundos: ciclo de varredura preditiva de novos canais e burst de rádio
                if (secondsCounter % 10 == 0)
                {
                    await WarmUpPredictiveChannels(stoppingToken);
                }

                secondsCounter = (secondsCounter + 1) % 60;
            }
            catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Error during predictive warmup cycle");
            }

            // Loop de 1Hz (1 segundo)
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }

        logger.LogInformation("Predictive Warmup Service shutting down");
    }

    private async Task WarmUpPredictiveChannels(CancellationToken cancellationToken)
    {
        using IServiceScope scope = serviceScopeFactory.CreateScope();
        IChannelRepository channelRepository = scope.ServiceProvider.GetRequiredService<IChannelRepository>();

        List<Channel> allChannels = await channelRepository.GetAll(cancellationToken);

        // PreCache Zero-Delay em memória RAM para canais configurados com PreCache (0% GPU em repouso)
        await channelPreCacheService.WarmupAllPreCacheChannels(cancellationToken);

        List<Channel> predictiveChannels = allChannels
            .Where(c => c.IsEnabled && c.PlayoutMode == ChannelPlayoutMode.Predictive)
            .ToList();

        if (predictiveChannels.Count == 0)
        {
            return;
        }

        foreach (Channel channel in predictiveChannels)
        {
            // Apenas dispara a sessão de warmup se não houver ninguém assistindo
            if (ffmpegSegmenterService.IsActive(channel.Number))
            {
                logger.LogDebug(
                    "Predictive channel {ChannelNumber} already has an active HLS session, skipping warmup",
                    channel.Number);
                continue;
            }

            logger.LogInformation(
                "Starting predictive warmup for channel {ChannelNumber} ({ChannelName})",
                channel.Number,
                channel.Name);

            if (!ffmpegSegmenterService.TryGetWorker(channel.Number, out _))
            {
                logger.LogDebug("No active worker for predictive channel {Channel}, triggering warmup session", channel.Number);
                
                IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var request = new ErsatzTV.Application.Streaming.StartFFmpegNextSession(
                    channel.Number,
                    "segmenter",
                    "http",
                    "localhost:8409",
                    "",
                    "",
                    false);
                
                await mediator.Send(request, cancellationToken);
            }
        }

        // Logic for Radio Mode "Burst"
        List<Channel> radioChannels = allChannels
            .Where(c => c.IsEnabled && c.Mode == ChannelMode.Radio)
            .ToList();

        if (radioChannels.Count > 0)
        {
            DateTime now = DateTime.UtcNow;
            DateTime next30s = now.AddSeconds(30);

            // In a real scenario we'd query dbContext.PlayoutItems
            // For the sake of the skeleton, we log the Burst execution
            foreach (Channel radio in radioChannels)
            {
                if (ffmpegSegmenterService.IsActive(radio.Number)) continue;

                logger.LogInformation("Checking Radio Burst for channel {ChannelNumber} up to {Next30s}", radio.Number, next30s);
                // Trigger burst session proactively
                IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var request = new ErsatzTV.Application.Streaming.StartFFmpegNextSession(
                    radio.Number,
                    "segmenter",
                    "http",
                    "localhost:8409",
                    "",
                    "",
                    false);
                
                await mediator.Send(request, cancellationToken);
            }
        }
    }
}
