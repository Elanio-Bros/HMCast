using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Core;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Services;

/// <summary>
/// Worker em segundo plano que sincroniza as coleções externas (ex: Trakt) periodicamente
/// com base na frequência de sincronização configurada para cada uma.
/// </summary>
public class ExternalCollectionSyncService : BackgroundService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly SystemStartup _systemStartup;
    private readonly ILogger<ExternalCollectionSyncService> _logger;
    private readonly TimeSpan _checkInterval;
    private readonly TimeSpan _initialDelay;

    public ExternalCollectionSyncService(
        IServiceScopeFactory serviceScopeFactory,
        SystemStartup systemStartup,
        ILogger<ExternalCollectionSyncService> logger)
        : this(serviceScopeFactory, systemStartup, logger, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5))
    {
    }

    public ExternalCollectionSyncService(
        IServiceScopeFactory serviceScopeFactory,
        SystemStartup systemStartup,
        ILogger<ExternalCollectionSyncService> logger,
        TimeSpan checkInterval,
        TimeSpan initialDelay)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _systemStartup = systemStartup;
        _logger = logger;
        _checkInterval = checkInterval;
        _initialDelay = initialDelay;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            await _systemStartup.WaitForDatabase(stoppingToken);
            if (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            _logger.LogInformation("External Collection Sync Service started");

            if (_initialDelay > TimeSpan.Zero)
            {
                await Task.Delay(_initialDelay, stoppingToken);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using IServiceScope scope = _serviceScopeFactory.CreateScope();
                    IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

                    await mediator.Send(new SyncDueExternalCollections(), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error while checking external collections for auto-sync");
                }

                await Task.Delay(_checkInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Encerramento gracioso
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "External Collection Sync Service encountered an unhandled exception");
        }
        finally
        {
            _logger.LogInformation("External Collection Sync Service shutting down");
        }
    }
}
