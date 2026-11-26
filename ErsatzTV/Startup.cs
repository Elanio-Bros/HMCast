using ErsatzTV.Core.FFmpeg;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Abstractions;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using BlazorSortable;
using Dapper;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.MediaCollections;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Emby;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Health;
using ErsatzTV.Core.Health.Checks;
using ErsatzTV.Core.Images;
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
using ErsatzTV.Core.Rendering;
using ErsatzTV.Core.Plex;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Scheduling.Engine;
using ErsatzTV.Core.Scheduling.ScriptedScheduling;
using ErsatzTV.Core.Scheduling.YamlScheduling;
using ErsatzTV.Core.Search;
using ErsatzTV.Core.Security;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Core.Trakt;
using ErsatzTV.Core.Troubleshooting;
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;
using ErsatzTV.Core.FFmpeg.Engine.Pipeline;
using ErsatzTV.Core.FFmpeg.Engine.Runtime;
using ErsatzTV.Filters;
using ErsatzTV.Formatters;
using ErsatzTV.Infrastructure;
using ErsatzTV.Security;
using ErsatzTV.Serialization;
using ErsatzTV.Services;
using ErsatzTV.Services.RunOnce;
using ErsatzTV.Services.Validators;
using FluentValidation;
using FluentValidation.AspNetCore;
using Ganss.Xss;
using MediatR.Courier.DependencyInjection;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IO;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using MudBlazor.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Refit;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;
using Testably.Abstractions;

namespace ErsatzTV;

public class Startup
{
    public Startup(IConfiguration configuration, IWebHostEnvironment env)
    {
        Configuration = configuration;
        CurrentEnvironment = env;
    }

    public IConfiguration Configuration { get; }

    private IWebHostEnvironment CurrentEnvironment { get; }

    private bool IsApiOnly =>
        Configuration.GetValue<bool>("ApiOnly") ||
        Configuration.GetValue<bool>("ETV_API_ONLY");

    [SuppressMessage("Performance", "CA1861:Avoid constant arrays as arguments")]
    public void ConfigureServices(IServiceCollection services)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.All;
            options.ForwardLimit = 2;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        services.Configure<RouteOptions>(options =>
        {
            options.ConstraintMap.Add("hex", typeof(HexConstraint));
        });

        services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(FileSystemLayout.DataProtectionFolder));

        services.AddOpenApi(
            "v1",
            options =>
            {
                options.ShouldInclude += a => a.GroupName == "general";
                AddApiKeySecurity(options);
            });

        services.AddOpenApi(
            "scripted-schedule-tagged",
            options =>
            {
                options.ShouldInclude += a => a.GroupName == "scripted-schedule";
                AddApiKeySecurity(options);
            });

        services.AddOpenApi(
            "scripted-schedule",
            options =>
            {
                options.ShouldInclude += a => a.GroupName == "scripted-schedule";
                AddApiKeySecurity(options);
                var tag = new OpenApiTag { Name = "ScriptedSchedule" };
                var tagReference = new OpenApiTagReference("ScriptedSchedule");
                options.AddOperationTransformer((operation, _, _) =>
                {
                    operation.Tags.Clear();
                    operation.Tags.Add(tagReference);
                    return Task.CompletedTask;
                });
                options.AddDocumentTransformer((document, _, _) =>
                {
                    document.Tags.Clear();
                    document.Tags.Add(tag);
                    return Task.CompletedTask;
                });
            });

        services
            .AddAuthentication(ApiKeyAuthenticationOptions.DefaultScheme)
            .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationOptions.DefaultScheme,
                _ => { });

        services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
            o.SerializerOptions.Converters.Add(new OptionJsonConverterFactory());
        });

        OidcHelper.Init(Configuration);
        JwtHelper.Init(Configuration);
        SearchHelper.Init(Configuration);

        if (OidcHelper.IsEnabled)
        {
            services.AddAuthentication(options =>
                {
                    options.DefaultScheme = "cookie";
                    options.DefaultChallengeScheme = "oidc";
                })
                .AddCookie(
                    "cookie",
                    options =>
                    {
                        options.CookieManager = new ChunkingCookieManager();

                        options.Cookie.HttpOnly = true;
                        options.Cookie.SameSite = SameSiteMode.None;
                        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    })
                .AddOpenIdConnect(
                    "oidc",
                    options =>
                    {
                        options.Authority = OidcHelper.Authority;
                        options.ClientId = OidcHelper.ClientId;
                        options.ClientSecret = OidcHelper.ClientSecret;

                        options.ResponseType = OpenIdConnectResponseType.Code;
                        options.UsePkce = true;
                        options.ResponseMode = OpenIdConnectResponseMode.Query;

                        options.Scope.Clear();
                        options.Scope.Add("openid");

                        options.CallbackPath = new PathString("/callback");

                        options.SaveTokens = true;

                        options.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;
                        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;

                        if (!string.IsNullOrWhiteSpace(OidcHelper.LogoutUri))
                        {
                            options.Events = new OpenIdConnectEvents
                            {
                                OnRedirectToIdentityProviderForSignOut = context =>
                                {
                                    context.Response.Redirect(OidcHelper.LogoutUri);
                                    context.HandleResponse();

                                    return Task.CompletedTask;
                                }
                            };
                        }
                    });
        }

        if (JwtHelper.IsEnabled)
        {
            services.AddAuthentication().AddJwtBearer(
                "jwt",
                options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = false,
                        ValidateAudience = false,
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = JwtHelper.IssuerSigningKey,
                        ValidateLifetime = true
                    };
                    options.Events = new JwtBearerEvents
                    {
                        OnMessageReceived = static context =>
                        {
                            StringValues token = context.Request.Query["access_token"];
                            if (!string.IsNullOrWhiteSpace(token))
                            {
                                context.Token = token;
                            }

                            return Task.CompletedTask;
                        }
                    };
                });
        }

        if (OidcHelper.IsEnabled || JwtHelper.IsEnabled)
        {
            services.AddAuthorization(options =>
                {
                    if (OidcHelper.IsEnabled)
                    {
                        var defaultAuthorizationPolicyBuilder = new AuthorizationPolicyBuilder(
                            "cookie",
                            "oidc");

                        defaultAuthorizationPolicyBuilder =
                            defaultAuthorizationPolicyBuilder.RequireAuthenticatedUser();

                        options.DefaultPolicy = defaultAuthorizationPolicyBuilder.Build();
                    }

                    if (JwtHelper.IsEnabled)
                    {
                        var onlyJwtSchemePolicyBuilder = new AuthorizationPolicyBuilder("jwt");
                        options.AddPolicy(
                            "JwtOnlyScheme",
                            onlyJwtSchemePolicyBuilder
                                .RequireAuthenticatedUser()
                                .Build());
                    }
                }
            );
        }

        services.AddCors(o => o.AddPolicy(
            "AllowAll",
            builder =>
            {
                builder.AllowAnyOrigin()
                    .AllowAnyMethod()
                    .AllowAnyHeader();
            }));

        services.AddLocalization();
        if (CurrentEnvironment.IsDevelopment())
        {
            ServiceDescriptor descriptor = services.FirstOrDefault(s => s.ServiceType == typeof(IStringLocalizerFactory));
            if (descriptor != null)
            {
                services.Remove(descriptor);
                services.AddSingleton<IStringLocalizerFactory>(sp =>
                {
                    IStringLocalizerFactory inner;
                    if (descriptor.ImplementationFactory != null)
                    {
                        inner = (IStringLocalizerFactory)descriptor.ImplementationFactory(sp);
                    }
                    else if (descriptor.ImplementationInstance != null)
                    {
                        inner = (IStringLocalizerFactory)descriptor.ImplementationInstance;
                    }
                    else
                    {
                        inner = (IStringLocalizerFactory)ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType!);
                    }

                    ILoggerFactory loggerFactory = sp.GetRequiredService<ILoggerFactory>();
                    return new ErsatzTV.Services.DevelopmentLoggingStringLocalizerFactory(inner, loggerFactory);
                });
            }
        }

        services.AddControllers(options =>
            {
                if (JwtHelper.IsEnabled)
                {
                    options.Conventions.Add(new RemoveHdhrConvention());
                }

                options.OutputFormatters.Insert(0, new ChannelPlaylistOutputFormatter());
                options.OutputFormatters.Insert(0, new ChannelGuideOutputFormatter());
                options.OutputFormatters.Insert(0, new DeviceXmlOutputFormatter());
                options.OutputFormatters.Insert(0, new HdhrJsonOutputFormatter());
            })
            .AddNewtonsoftJson(opt =>
            {
                opt.SerializerSettings.NullValueHandling = NullValueHandling.Ignore;
                opt.SerializerSettings.ReferenceLoopHandling = ReferenceLoopHandling.Ignore;
                opt.SerializerSettings.ContractResolver = new CustomContractResolver();
                opt.SerializerSettings.Converters.Add(new StringEnumConverter());
            });

        services.AddScoped(_ => new ConditionalIptvAuthorizeFilter("JwtOnlyScheme"));
        services.AddScoped<ConditionalUiAuthorizeFilter>();

        services.AddFluentValidationAutoValidation();
        services.AddValidatorsFromAssemblyContaining<Startup>();

        services.AddMemoryCache();

        if (!IsApiOnly)
        {
            services.AddRazorPages(options =>
            {
                if (OidcHelper.IsEnabled)
                {
                    options.Conventions.AuthorizeFolder("/");
                }
            });

            services.AddServerSideBlazor()
                .AddHubOptions(hubOptions => hubOptions.MaximumReceiveMessageSize = 1024 * 1024);

            services.AddMudServices();

            services.AddSortable();
        }

        var coreAssembly = Assembly.GetAssembly(typeof(LibraryScanProgress));
        if (coreAssembly != null)
        {
            services.AddCourier(coreAssembly);
        }

        Console.OutputEncoding = Encoding.UTF8;

        string etvVersion = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "unknown";

        Log.Logger.Information("ErsatzTV Legacy version {Version}", etvVersion);

        CopyMacOsConfigFolderIfNeeded();

        List<string> directoriesToCreate =
        [
            FileSystemLayout.AppDataFolder,
            FileSystemLayout.TranscodeFolder,
            FileSystemLayout.TempFilePoolFolder,
            FileSystemLayout.FontsCacheFolder,
            FileSystemLayout.TemplatesFolder,
            FileSystemLayout.MusicVideoCreditsTemplatesFolder,
            FileSystemLayout.ChannelStreamSelectorsFolder,
            FileSystemLayout.ChannelGuideTemplatesFolder,
            FileSystemLayout.GraphicsElementsTemplatesFolder,
            FileSystemLayout.GraphicsElementsTextTemplatesFolder,
            FileSystemLayout.GraphicsElementsImageTemplatesFolder,
            FileSystemLayout.GraphicsElementsScriptTemplatesFolder,
            FileSystemLayout.GraphicsElementsSubtitleTemplatesFolder,
            FileSystemLayout.GraphicsElementsMotionTemplatesFolder,
            FileSystemLayout.ScriptsFolder,
            FileSystemLayout.MultiEpisodeShuffleTemplatesFolder,
            FileSystemLayout.AudioStreamSelectorScriptsFolder,
            FileSystemLayout.MpegTsScriptsFolder,
            FileSystemLayout.DefaultMpegTsScriptFolder,
            FileSystemLayout.NextChannelConfigOverlaysFolder,
            FileSystemLayout.NextPlayoutsFolder,
            FileSystemLayout.TranscodeTroubleshootingPlayoutFolder,
        ];

        foreach (string directory in directoriesToCreate)
        {
            if (directory is not null && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        TroubleshootingUpload.DeleteArchives();

        // until we add a setting for a file-specific scheme://host:port to access
        // stream urls contained in this file, it doesn't make sense to do
        // for now, continue to use scheme and host from incoming requests
        // string xmltvPath = Path.Combine(appDataFolder, "xmltv.xml");
        // Log.Logger.Information("XMLTV is at {XmltvPath}", xmltvPath);

        services.AddInfrastructureServices(
            Configuration,
            etvVersion,
            (options, sqliteConnectionString) =>
            {
                options.UseSqlite(
                    sqliteConnectionString,
                    o =>
                    {
                        o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                        o.MigrationsAssembly(Provider.Sqlite.Assembly);
                    }).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            },
            (options, mySqlConnectionString) =>
            {
                ServerVersion serverVersion;
                try
                {
                    serverVersion = ServerVersion.AutoDetect(mySqlConnectionString);
                }
                catch
                {
                    serverVersion = new MySqlServerVersion(new Version(8, 0, 36));
                }

                options.UseMySql(
                    mySqlConnectionString,
                    serverVersion,
                    o =>
                    {
                        o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                        o.MigrationsAssembly(Provider.MySql.Assembly);
                    }
                ).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            },
            Provider.RegisterSqliteTypeHandlers);

        Log.Logger.Information("Transcode folder is {Folder}", FileSystemLayout.TranscodeFolder);

        services.AddMediatR(config => config.RegisterServicesFromAssemblyContaining<GetAllChannels>());

        services.AddResponseCompression(options => { options.EnableForHttps = true; });

        CustomServices(services);
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
    {
        string baseUrl = SystemEnvironment.BaseUrl;
        if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            try
            {
                app.UsePathBase(baseUrl);

                // for testing - make path base required
                // app.Use(async (context, next) =>
                // {
                //     if (context.Request.PathBase != baseUrl)
                //     {
                //         context.Response.StatusCode = 404;
                //         return;
                //     }
                //
                //     await next(context);
                // });
            }
            catch (Exception ex)
            {
                Log.Error(
                    ex,
                    "Failed to configure ETV_BASE_URL; please check syntax and include leading slash e.g. `/etv`: {BaseUrl}",
                    baseUrl);
            }
        }

        // keep this before `UseForwardedHeaders`
        app.Use(async (context, next) =>
        {
            if (IsInternalPath(context.Request.Path))
            {
                if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote))
                {
                    Log.Warning(
                        "Blocked internal path {Path} from non-loopback {RemoteIp}",
                        context.Request.Path,
                        context.Connection.RemoteIpAddress);
                    context.Response.StatusCode = 404;
                    return;
                }
            }
            else if (!IsIptvPath(context.Request.Path) && context.Connection.LocalPort != Settings.UiPort)
            {
                context.Response.StatusCode = 404;
                return;
            }

            await next(context);
        });

        app.UseCors("AllowAll");
        app.UseForwardedHeaders();

        //app.UseHttpLogging();
        app.UseSerilogRequestLogging(options =>
        {
            options.IncludeQueryInRequestPath = true;

            // Emit debug-level events instead of the defaults
            options.GetLevel = (httpContext, elapsed, ex) =>
            {
                if (ex is not null)
                {
                    return LogEventLevel.Error;
                }

                if (httpContext.Response.StatusCode > 499)
                {
                    return LogEventLevel.Error;
                }

                if (httpContext.Request.Path.ToUriComponent().StartsWith(
                        "/iptv",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return LogEventLevel.Debug;
                }

                if (httpContext.Request.Path.ToUriComponent().StartsWith(
                        "/api",
                        StringComparison.OrdinalIgnoreCase) &&
                    !httpContext.Request.Path.ToUriComponent().StartsWith(
                        "/api/scan",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return LogEventLevel.Debug;
                }

                return LogEventLevel.Verbose;
            };

            options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            {
                diagnosticContext.Set("RemoteIP", httpContext.Connection.RemoteIpAddress);
                diagnosticContext.Set("UserAgent", httpContext.Request.Headers["User-Agent"]);
            };

            options.MessageTemplate =
                "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.00} ms from {UserAgent} at {RemoteIP}";
        });

        // must be inside the request logging middleware so an aborted request is not logged as an error
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // the client is gone, so nothing can be written to the connection; 499 only
                // keeps the request log honest about why the request ended
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = 499;
                }
            }
        });

        app.UseRequestLocalization(options =>
        {
            CultureInfo[] cinfo = CultureInfo.GetCultures(CultureTypes.AllCultures & ~CultureTypes.NeutralCultures);
            string[] supportedCultures = cinfo.Select(t => t.Name).Distinct().ToArray();
            options.AddSupportedCultures(supportedCultures)
                .AddSupportedUICultures(Localization.UiCultures)
                .SetDefaultCulture(Localization.DefaultCulture);
            options.AddInitialRequestCultureProvider(
                new DatabaseRequestCultureProvider(
                    new AcceptLanguageHeaderRequestCultureProvider()));
        });

        app.UseStaticFiles();

        var extensionProvider = new FileExtensionContentTypeProvider();

        // fix static file M3U8 mime type
        extensionProvider.Mappings.Add(".m3u8", "application/vnd.apple.mpegurl");

        // fix static file TS mime type
        extensionProvider.Mappings.Remove(".ts");
        extensionProvider.Mappings.Add(".ts", "video/mp2t");

        extensionProvider.Mappings.TryAdd(".vtt", "text/vtt");

        app.UseStaticFiles(
            new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(FileSystemLayout.TranscodeFolder),
                RequestPath = "/iptv/session",
                ContentTypeProvider = extensionProvider,
                OnPrepareResponse = ctx =>
                {
                    // Log.Logger.Information("Transcode access: {Test}", ctx.File.PhysicalPath);
                    ChannelWriter<IFFmpegWorkerRequest> writer = app.ApplicationServices
                        .GetRequiredService<ChannelWriter<IFFmpegWorkerRequest>>();
                    writer.TryWrite(new TouchFFmpegSession(ctx.File.PhysicalPath));
                },
                // to serve m4s
                ServeUnknownFileTypes = true
            });

        app.UseResponseCompression();

        if (IsApiOnly || CurrentEnvironment.IsDevelopment())
        {
            app.MapWhen(
                ctx => IsOpenApiPath(ctx.Request.Path),
                openapi =>
                {
                    openapi.UseRouting();
                    openapi.UseEndpoints(endpoints => endpoints.MapOpenApi());
                });
        }

        if (!IsApiOnly)
        {
            app.MapWhen(
                ctx => !IsIptvPath(ctx.Request.Path) && !IsInternalPath(ctx.Request.Path) &&
                       !IsApiPath(ctx.Request.Path) && !IsArtworkPath(ctx.Request.Path) &&
                       !IsOpenApiPath(ctx.Request.Path),
                blazor =>
                {
                    blazor.UseRouting();

                    if (OidcHelper.IsEnabled)
                    {
                        blazor.UseAuthentication();
#pragma warning disable ASP0001
                        blazor.UseAuthorization();
#pragma warning restore ASP0001
                    }

                    blazor.UseEndpoints(endpoints =>
                    {
                        endpoints.MapControllers();
                        endpoints.MapBlazorHub();
                        endpoints.MapFallbackToPage("/_Host");

                        endpoints.MapScalarApiReference(
                            "/docs",
                            options =>
                            {
                                options.AddDocument(
                                    "scripted-schedule",
                                    "Scripted Schedule",
                                    "openapi/scripted-schedule-tagged.json");
                                options.AddDocument("v1", "General", "openapi/v1.json");
                                options.HideClientButton = true;
                                options.DocumentDownloadType = DocumentDownloadType.None;
                                options.Title = "ErsatzTV API Reference";
                            });
                    });
                });
        }

        app.MapWhen(
            ctx => IsIptvPath(ctx.Request.Path) || IsInternalPath(ctx.Request.Path) || IsArtworkPath(ctx.Request.Path),
            api =>
            {
                api.UseRouting();
                api.UseEndpoints(endpoints => endpoints.MapControllers());
            });

        app.MapWhen(
            ctx => IsApiPath(ctx.Request.Path),
            api =>
            {
                api.UseRouting();
                api.UseAuthentication();
#pragma warning disable ASP0001
                api.UseAuthorization();
#pragma warning restore ASP0001
                api.UseEndpoints(endpoints => endpoints
                    .MapControllers()
                    .RequireAuthorization(
                        new AuthorizationPolicyBuilder(ApiKeyAuthenticationOptions.DefaultScheme)
                            .RequireAuthenticatedUser().Build()));
            });

        return;

        bool IsIptvPath(PathString path)
        {
            return path.StartsWithSegments("/iptv") ||
                   path.StartsWithSegments("/discover.json") ||
                   path.StartsWithSegments("/device.xml") ||
                   path.StartsWithSegments("/lineup.json") ||
                   path.StartsWithSegments("/lineup_status.json");
        }

        bool IsInternalPath(PathString path) => path.StartsWithSegments("/internal");

        bool IsArtworkPath(PathString path) => path.StartsWithSegments("/artwork");

        bool IsOpenApiPath(PathString path) => path.StartsWithSegments("/openapi");

        // troubleshooting endpoints are requested directly by the browser, so they stay on the blazor
        // branch and authorize with the ui cookie instead of the api key
        bool IsApiPath(PathString path) => path.StartsWithSegments("/api") && !IsTroubleshootPath(path);

        bool IsTroubleshootPath(PathString path) => path.StartsWithSegments("/api/troubleshoot");
    }

    private static void AddApiKeySecurity(OpenApiOptions options) =>
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[ApiKeyAuthenticationOptions.DefaultScheme] =
                new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Header,
                    Name = ApiHelper.HeaderName,
                    Description = "API key from api-secrets.json in the ErsatzTV config folder"
                };

            document.Security =
            [
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(ApiKeyAuthenticationOptions.DefaultScheme, document)] = []
                }
            ];

            return Task.CompletedTask;
        });

    private static void CustomServices(IServiceCollection services)
    {
        services.AddSingleton<IEnvironmentValidator, EnvironmentValidator>();
        services.AddSingleton<IFileSystem, RealFileSystem>();
        services.AddSingleton(Program.InMemoryLogService);
        services.AddSingleton<RecyclableMemoryStreamManager>();
        services.AddSingleton<SystemStartup>();
        services.AddSingleton(TimeProvider.System);
        AddChannel<IBackgroundServiceRequest>(services);
        AddChannel<IPlexBackgroundServiceRequest>(services);
        AddChannel<IJellyfinBackgroundServiceRequest>(services);
        AddChannel<IEmbyBackgroundServiceRequest>(services);
        AddChannel<IFFmpegWorkerRequest>(services);
        AddChannel<ISearchIndexBackgroundServiceRequest>(services);
        AddChannel<IScannerBackgroundServiceRequest>(services);

        services.AddScoped<ISmartCollectionRuleEvaluator, SmartCollectionRuleEvaluator>();
        services.AddScoped<IChannelStreamingReevaluator, ChannelStreamingReevaluator>();
        services.AddScoped<IChannelLogoGenerator, ChannelLogoGenerator>();
        services.AddScoped<IChannelConfigConverter, ChannelConfigConverter>();
        services.AddScoped<IImageResizerService, ImageResizerService>();

        services.AddScoped<IHtmlSanitizer, HtmlSanitizer>(_ =>
        {
            var sanitizer = new HtmlSanitizer();
            sanitizer.AllowedAttributes.Add("class");
            return sanitizer;
        });

        // run-once/blocking startup services
        services.AddHostedService<CreateApiKeyService>();
        services.AddHostedService<EndpointValidatorService>();
        services.AddHostedService<DatabaseMigratorService>();
        services.AddHostedService<SmokeTestInitService>();
        services.AddHostedService<DatabaseCleanerService>();
        services.AddHostedService<LoadLoggingLevelService>();
        services.AddHostedService<CacheCleanerService>();
        services.AddHostedService<ResourceExtractorService>();
        services.AddHostedService<PlatformSettingsService>();
        services.AddHostedService<RebuildSearchIndexService>();
        services.AddHostedService<RunHealthChecksService>();

        // background services
#if !DEBUG_NO_SYNC
        services.AddHostedService<EmbyService>();
        services.AddHostedService<JellyfinService>();
        services.AddHostedService<PlexService>();
        services.AddHostedService<ScannerService>();
#endif
        services.AddHostedService<FFmpegLocatorService>();
        services.AddHostedService<WorkerService>();
        services.AddHostedService<SchedulerService>();
        services.AddHostedService<FFmpegWorkerService>();
        services.AddHostedService<PredictiveWarmupService>(); // HMCast 3.0 - Ponto 9
        services.AddHostedService<SearchIndexService>();
        services.AddHostedService<ExternalCollectionSyncService>();
    }

    private static void AddChannel<TMessageType>(IServiceCollection services)
    {
        services.AddSingleton(
            Channel.CreateUnbounded<TMessageType>(new UnboundedChannelOptions { SingleReader = true }));
        services.AddSingleton(provider => provider.GetRequiredService<Channel<TMessageType>>().Reader);
        services.AddSingleton(provider => provider.GetRequiredService<Channel<TMessageType>>().Writer);
    }

    private static void CopyMacOsConfigFolderIfNeeded()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return;
        }

        bool newDbExists = File.Exists(FileSystemLayout.DatabasePath);
        if (newDbExists)
        {
            return;
        }

        bool oldDbExists = File.Exists(FileSystemLayout.MacOsOldDatabasePath);
        if (!oldDbExists)
        {
            return;
        }

        // safe to move here since
        //   - old db exists
        //   - new db does not exist

        Log.Logger.Information(
            "Migrating config data from {OldFolder} to {NewFolder}",
            FileSystemLayout.MacOsOldAppDataFolder,
            FileSystemLayout.AppDataFolder);

        try
        {
            // delete new config folder
            if (Directory.Exists(FileSystemLayout.AppDataFolder))
            {
                Directory.Delete(FileSystemLayout.AppDataFolder, true);
            }

            // move old config folder to new config folder
            Directory.Move(FileSystemLayout.MacOsOldAppDataFolder, FileSystemLayout.AppDataFolder);
        }
        catch (Exception ex)
        {
            Log.Logger.Warning(ex, "Failed to migrate config data");
        }
    }
}
