using ErsatzTV.Core;
using ErsatzTV.Core.Emby;
using ErsatzTV.Core.FFmpeg;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;
using ErsatzTV.Core.FFmpeg.Engine.Pipeline;
using ErsatzTV.Core.FFmpeg.Engine.Runtime;
using ErsatzTV.Core.Health;
using ErsatzTV.Core.Health.Checks;
using ErsatzTV.Core.Interfaces.Database;
using ErsatzTV.Core.Interfaces.Emby;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.GitHub;
using ErsatzTV.Core.Interfaces.Images;
using ErsatzTV.Core.Interfaces.Jellyfin;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Plex;
using ErsatzTV.Core.Interfaces.Rendering;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Scripting;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Interfaces.Trakt;
using ErsatzTV.Core.Interfaces.Troubleshooting;
using ErsatzTV.Core.Jellyfin;
using ErsatzTV.Core.Metadata;
using ErsatzTV.Core.Plex;
using ErsatzTV.Core.Rendering;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Scheduling.Engine;
using ErsatzTV.Core.Scheduling.ScriptedScheduling;
using ErsatzTV.Core.Scheduling.YamlScheduling;
using ErsatzTV.Core.Search;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Core.Trakt;
using ErsatzTV.Core.Troubleshooting;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using ErsatzTV.Infrastructure.Database;
using ErsatzTV.Infrastructure.Emby;
using ErsatzTV.Infrastructure.FFmpeg;
using ErsatzTV.Infrastructure.GitHub;
using ErsatzTV.Infrastructure.Health;
using ErsatzTV.Infrastructure.Health.Checks;
using ErsatzTV.Infrastructure.Images;
using ErsatzTV.Infrastructure.Jellyfin;
using ErsatzTV.Infrastructure.Locking;
using ErsatzTV.Infrastructure.Metadata;
using ErsatzTV.Infrastructure.Plex;
using ErsatzTV.Infrastructure.Runtime;
using ErsatzTV.Infrastructure.Scheduling;
using ErsatzTV.Infrastructure.Scripting;
using ErsatzTV.Infrastructure.Search;
using ErsatzTV.Infrastructure.Streaming;
using ErsatzTV.Infrastructure.Streaming.Graphics;
using ErsatzTV.Infrastructure.Trakt;
using ErsatzTV.Infrastructure.Troubleshooting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Refit;
using Serilog;

namespace ErsatzTV.Infrastructure;

public static class InfrastructureModule
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration,
        string etvVersion,
        Action<DbContextOptionsBuilder, string> configureSqlite,
        Action<DbContextOptionsBuilder, string> configureMySql,
        Action onSqliteConfigured = null)
    {
        string databaseProvider = configuration["provider"] ?? "Sqlite";
        var sqliteConnectionString = $"Data Source={FileSystemLayout.DatabasePath};foreign keys=true;";
        string mySqlConnectionString = configuration["MySql:ConnectionString"];
        if (string.IsNullOrWhiteSpace(mySqlConnectionString))
        {
            mySqlConnectionString = "Server=localhost;Database=ersatztv;Uid=root;Pwd=password;";
        }

        bool isSqlite = string.Equals(databaseProvider, "Sqlite", StringComparison.OrdinalIgnoreCase);
        bool isMySql = string.Equals(databaseProvider, "MySql", StringComparison.OrdinalIgnoreCase);

        services.AddDbContext<TvContext>(
            options =>
            {
                if (isSqlite)
                {
                    TvContext.IsSqlite = true;
                    configureSqlite(options, sqliteConnectionString);
                }
                else if (isMySql)
                {
                    TvContext.IsSqlite = false;
                    configureMySql(options, mySqlConnectionString);
                }
            },
            ServiceLifetime.Scoped,
            ServiceLifetime.Singleton);

        services.AddDbContextFactory<TvContext>(options =>
        {
            if (isSqlite)
            {
                configureSqlite(options, sqliteConnectionString);
            }
            else if (isMySql)
            {
                configureMySql(options, mySqlConnectionString);
            }
        });

        if (isSqlite)
        {
            Log.Logger.Information("Database is at {DatabasePath}", FileSystemLayout.DatabasePath);

            TvContext.LastInsertedRowId = "last_insert_rowid()";
            TvContext.CaseInsensitiveCollation = "NOCASE";

            onSqliteConfigured?.Invoke();
        }
        else if (isMySql)
        {
            TvContext.LastInsertedRowId = "last_insert_id()";
            TvContext.CaseInsensitiveCollation = "utf8mb4_general_ci";
        }

        services.AddRefitGeneratedClient<IPlexTvApi>()
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("https://plex.tv/api/v2"));

        services.AddRefitGeneratedClient<ITraktApi>(
                new RefitSettings
                {
                    ContentSerializer = new NewtonsoftJsonContentSerializer(
                        new JsonSerializerSettings
                        {
                            ContractResolver = new SnakeCasePropertyNamesContractResolver()
                        })
                })
            .ConfigureHttpClient(c =>
            {
                c.BaseAddress = new Uri("https://api.trakt.tv");
                c.DefaultRequestHeaders.Add("User-Agent", $"ErsatzTV/{etvVersion}");
            });

        services.AddHttpClient("RefitCustomClient").AddHttpMessageHandler<SlowApiHandler>();
        services.AddHttpClient(
            TroubleshootingUploadClient.HttpClientName,
            client => client.Timeout = TimeSpan.FromMinutes(10));

        services.Configure<TraktConfiguration>(options =>
        {
            IConfigurationSection section = configuration.GetSection("Trakt");
            if (int.TryParse(section["ClientId"], out int _))
            {
                // Keep compatibility with string binding
            }

            options.ClientId = section["ClientId"];
        });

        services.AddSingleton<IDatabaseMigrations, DatabaseMigrations>();
        services.AddSingleton<IPlexSecretStore, PlexSecretStore>();
        services.AddSingleton<IPlexTvApiClient, PlexTvApiClient>();
        services.AddSingleton<ITraktApiClient, TraktApiClient>();
        services.AddSingleton<IEntityLocker, EntityLocker>();
        services.AddSingleton<ISearchTargets, SearchTargets>();
        services.AddSingleton<ISmartCollectionCache, SmartCollectionCache>();
        services.AddSingleton<SearchQueryParser>();
        services.AddSingleton<ITroubleshootingNotifier, TroubleshootingNotifier>();
        services.AddSingleton<ITroubleshootingPlayoutItemStore, TroubleshootingPlayoutItemStore>();
        services.AddSingleton<IAgeEncryptor, AgeEncryptor>();
        services.AddSingleton<ITroubleshootingUploadClient, TroubleshootingUploadClient>();
        services.AddSingleton<CustomFontMapper>();
        services.AddSingleton<GraphicsEngineFonts>();

        string elasticSearchUri = configuration["ElasticSearch:Uri"];
        string elasticSearchIndexName = configuration["ElasticSearch:IndexName"];
        if (string.IsNullOrWhiteSpace(elasticSearchIndexName))
        {
            elasticSearchIndexName = "ersatztv";
        }

        if (!string.IsNullOrWhiteSpace(elasticSearchUri))
        {
            Log.Logger.Information("Using Elasticsearch (external) search index backend");

            ElasticSearchIndex.Uri = new Uri(elasticSearchUri);
            ElasticSearchIndex.IndexName = elasticSearchIndexName;
            services.AddSingleton<ISearchIndex, ElasticSearchIndex>();
        }
        else
        {
            Log.Logger.Information("Using Lucene (embedded) search index backend");

            services.AddSingleton<ISearchIndex, LuceneSearchIndex>();
        }

        services.AddSingleton<IScannerProxyService, ScannerProxyService>();
        services.AddSingleton<IScriptedPlayoutBuilderService, ScriptedPlayoutBuilderService>();
        services.AddSingleton<IFFmpegSegmenterService, FFmpegSegmenterService>();
        services.AddSingleton<ITempFilePool, TempFilePool>();
        services.AddSingleton<ILanguageCodeCache, LanguageCodeCache>();
        services.AddSingleton<IHealthCheckService, HealthCheckService>();

        services.AddScoped<IMacOsConfigFolderHealthCheck, MacOsConfigFolderHealthCheck>();
        services.AddScoped<IFFmpegVersionHealthCheck, FFmpegVersionHealthCheck>();
        services.AddScoped<IFFmpegCapabilitiesHealthCheck, FFmpegCapabilitiesHealthCheck>();
        services.AddScoped<IFFmpegReportsHealthCheck, FFmpegReportsHealthCheck>();
        services.AddScoped<IHardwareAccelerationHealthCheck, HardwareAccelerationHealthCheck>();
        services.AddScoped<IMovieMetadataHealthCheck, MovieMetadataHealthCheck>();
        services.AddScoped<IEpisodeMetadataHealthCheck, EpisodeMetadataHealthCheck>();
        services.AddScoped<IZeroDurationHealthCheck, ZeroDurationHealthCheck>();
        services.AddScoped<IFileNotFoundHealthCheck, FileNotFoundHealthCheck>();
        services.AddScoped<IUnavailableHealthCheck, UnavailableHealthCheck>();
        services.AddScoped<IVaapiDriverHealthCheck, VaapiDriverHealthCheck>();
        services.AddScoped<IUnifiedDockerHealthCheck, UnifiedDockerHealthCheck>();
        services.AddScoped<IDowngradeHealthCheck, DowngradeHealthCheck>();
        services.AddScoped<IEmptyScheduleHealthCheck, EmptyScheduleHealthCheck>();

        services.AddScoped<IChannelRepository, ChannelRepository>();
        services.AddScoped<IPlayoutRepository, PlayoutRepository>();
        services.AddScoped<IProgramScheduleRepository, ProgramScheduleRepository>();
        services.AddScoped<IResolutionRepository, ResolutionRepository>();
        services.AddScoped<IFFmpegProfileRepository, FFmpegProfileRepository>();
        services.AddScoped<IMediaSourceRepository, MediaSourceRepository>();
        services.AddScoped<IMediaItemRepository, MediaItemRepository>();
        services.AddScoped<IMediaCollectionRepository, MediaCollectionRepository>();
        services.AddScoped<IConfigElementRepository, ConfigElementRepository>();
        services.AddScoped<ITelevisionRepository, TelevisionRepository>();
        services.AddScoped<ISearchRepository, SearchRepository>();
        services.AddScoped<IMovieRepository, MovieRepository>();
        services.AddScoped<IArtistRepository, ArtistRepository>();
        services.AddScoped<IMusicVideoRepository, MusicVideoRepository>();
        services.AddScoped<IOtherVideoRepository, OtherVideoRepository>();
        services.AddScoped<ISongRepository, SongRepository>();
        services.AddScoped<IImageRepository, ImageRepository>();
        services.AddScoped<IRemoteStreamRepository, RemoteStreamRepository>();
        services.AddScoped<ILibraryRepository, LibraryRepository>();
        services.AddScoped<IMetadataRepository, MetadataRepository>();
        services.AddScoped<IArtworkRepository, ArtworkRepository>();
        services.AddScoped<ICommercialPresetRepository, CommercialPresetRepository>();
        services.AddScoped<IScreenLayoutRepository, ScreenLayoutRepository>();
        services.AddScoped<ISubtitleRepository, SubtitleRepository>();
        services.AddScoped<ITroubleshootingRepository, TroubleshootingRepository>();
        services.AddScoped<ICollectionEtag, CollectionEtag>();
        services.AddScoped<IFFmpegLocator, FFmpegLocator>();
        services.AddScoped<IFallbackMetadataProvider, FallbackMetadataProvider>();
        services.AddScoped<ILocalStatisticsProvider, LocalStatisticsProvider>();
        services.AddScoped<IExternalJsonPlayoutItemProvider, ExternalJsonPlayoutItemProvider>();
        services.AddScoped<IPlayoutBuilder, PlayoutBuilder>();
        services.AddScoped<ISequentialPlayoutBuilder, SequentialPlayoutBuilder>();
        services.AddScoped<IScriptedPlayoutBuilder, ScriptedPlayoutBuilder>();
        services.AddScoped<ISchedulingEngine, SchedulingEngine>();
        services.AddScoped<IExternalJsonPlayoutBuilder, ExternalJsonPlayoutBuilder>();
        services.AddScoped<IDirectSourcePlayoutBuilder, DirectSourcePlayoutBuilder>();
        services.AddScoped<IUniversalPlayoutRouter, UniversalPlayoutRouter>();
        services.AddScoped<IPlayoutCalendarEvaluator, PlayoutCalendarEvaluator>();
        services.AddScoped<IChannelScheduleResolver, ChannelScheduleResolverService>();
        services.AddSingleton<ICustomPageRenderer, CustomPageRenderer>();
        services.AddSingleton<IScreenLayoutPngRenderer, ScreenLayoutPngRenderer>();
        services.AddScoped<IScreenLayoutEngine, ScreenLayoutEngine>();
        services.AddScoped<IChannelFallbackSlateService, ChannelFallbackSlateService>();
        services.AddScoped<IPlayoutTimeShifter, PlayoutTimeShifter>();
        services.AddScoped<IPlayoutGapInserter, PlayoutGapInserter>();
        services.AddScoped<IImageCache, ImageCache>();
        services.AddScoped<ILocalFileSystem, LocalFileSystem>();
        services.AddScoped<IPlexServerApiClient, PlexServerApiClient>();
        services.AddScoped<IPlexMovieRepository, PlexMovieRepository>();
        services.AddScoped<IPlexTelevisionRepository, PlexTelevisionRepository>();
        services.AddScoped<IPlexCollectionRepository, PlexCollectionRepository>();
        services.AddScoped<IPlexMetadataRepository, PlexMetadataRepository>();
        services.AddScoped<IJellyfinApiClient, JellyfinApiClient>();
        services.AddScoped<IJellyfinPathReplacementService, JellyfinPathReplacementService>();
        services.AddScoped<IJellyfinTelevisionRepository, JellyfinTelevisionRepository>();
        services.AddScoped<IJellyfinCollectionRepository, JellyfinCollectionRepository>();
        services.AddScoped<IJellyfinMovieRepository, JellyfinMovieRepository>();
        services.AddScoped<IEmbyApiClient, EmbyApiClient>();
        services.AddScoped<IEmbyPathReplacementService, EmbyPathReplacementService>();
        services.AddScoped<IEmbyTelevisionRepository, EmbyTelevisionRepository>();
        services.AddScoped<IEmbyCollectionRepository, EmbyCollectionRepository>();
        services.AddScoped<IEmbyMovieRepository, EmbyMovieRepository>();
        services.AddScoped<IRuntimeInfo, RuntimeInfo>();
        services.AddScoped<IPlexPathReplacementService, PlexPathReplacementService>();
        services.AddScoped<ICustomStreamSelector, CustomStreamSelector>();
        services.AddScoped<IFFmpegStreamSelector, FFmpegStreamSelector>();
        services.AddScoped<IStreamSelectorRepository, StreamSelectorRepository>();
        services.AddScoped<IHardwareCapabilitiesFactory, HardwareCapabilitiesFactory>();
        services.AddScoped<IMultiEpisodeShuffleCollectionEnumeratorFactory,
            MultiEpisodeShuffleCollectionEnumeratorFactory>();
        services.AddScoped<IGraphicsEngine, GraphicsEngine>();
        services.AddScoped<ITemplateDataRepository, TemplateDataRepository>();
        services.AddScoped<IGraphicsElementLoader, GraphicsElementLoader>();
        services.AddScoped<IGraphicsEngineContextFactory, GraphicsEngineContextFactory>();
        services.AddScoped<TemplateFunctions>();
        services.AddScoped<IHlsInitSegmentCache, HlsInitSegmentCache>();
        services.AddScoped<IMpegTsScriptService, MpegTsScriptService>();
        services.AddScoped<ILanguageCodeService, LanguageCodeService>();
        services.AddScoped<IPlayoutItemConverter, PlayoutItemConverter>();
        services.AddScoped<DynamicPlayoutItemService>();
        services.AddScoped<IDynamicPlayoutItemService>(sp => sp.GetRequiredService<DynamicPlayoutItemService>());
        services.AddScoped<IFallbackPlayoutService>(sp => sp.GetRequiredService<DynamicPlayoutItemService>());

        services.AddScoped<IPipelineBuilderFactory, PipelineBuilderFactory>();

        services.AddScoped<IMusicVideoCreditsGenerator, MusicVideoCreditsGenerator>();
        services.AddScoped<IGitHubApiClient, GitHubApiClient>();
        services.AddScoped<IJellyfinSecretStore, JellyfinSecretStore>();
        services.AddScoped<IEmbySecretStore, EmbySecretStore>();
        services.AddScoped<IScriptEngine, ScriptEngine>();
        services.AddScoped<ISequentialScheduleValidator, SequentialScheduleValidator>();

        services.AddScoped<PlexEtag>();

        services.AddTransient<SlowApiHandler>();
        services.AddTransient<SlowQueryInterceptor>();

        return services;
    }
}
