using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using CliWrap;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PuppeteerSharp;

namespace ErsatzTV.Infrastructure.Streaming;

public class CustomPageRenderer : ICustomPageRenderer, IAsyncDisposable
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IConfigElementRepository _configElementRepository;
    private readonly ILogger<CustomPageRenderer> _logger;
    private readonly ConcurrentDictionary<string, CustomPageRenderResult> _renderStates = new();
    private readonly System.Threading.Channels.Channel<CustomPageRenderRequest> _renderQueue =
        System.Threading.Channels.Channel.CreateBounded<CustomPageRenderRequest>(
            new BoundedChannelOptions(100)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true
            });

    private readonly CancellationTokenSource _cts = new();
    private readonly Task _workerTask;

    public CustomPageRenderer(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<CustomPageRenderer> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
        _workerTask = Task.Run(ProcessQueueAsync);
    }

    // Construtor interno para testes unitários que fornecem repositório mockado diretamente
    internal CustomPageRenderer(
        IConfigElementRepository configElementRepository,
        ILogger<CustomPageRenderer> logger)
    {
        _configElementRepository = configElementRepository;
        _logger = logger;
        _workerTask = Task.Run(ProcessQueueAsync);
    }

    public string ComputeHash(CustomPageRenderRequest request)
    {
        string raw = $"html:{request.HtmlContent}|css:{request.CssContent}|dur:{request.AnimationDurationSeconds}|fps:{request.AnimationFps}|w:{request.Width}|h:{request.Height}";
        byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    public CustomPageRenderResult GetCachedResult(CustomPageRenderRequest request)
    {
        string hash = ComputeHash(request);
        return GetStatusByHashInternal(hash, request.AnimationDurationSeconds > 0);
    }

    public CustomPageRenderResult GetStatusByHash(string hash) =>
        GetStatusByHashInternal(hash, isVideoHint: null);

    private CustomPageRenderResult GetStatusByHashInternal(string hash, bool? isVideoHint)
    {
        if (_renderStates.TryGetValue(hash, out CustomPageRenderResult existing))
        {
            if (existing.Status == CustomPageRenderStatus.Ready &&
                !string.IsNullOrEmpty(existing.ContentPath) &&
                File.Exists(existing.ContentPath))
            {
                return existing;
            }

            if (existing.Status == CustomPageRenderStatus.Rendering ||
                existing.Status == CustomPageRenderStatus.Pending ||
                existing.Status == CustomPageRenderStatus.Error)
            {
                return existing;
            }
        }

        // Checar existência de arquivo pronto no disco
        string movPath = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, $"{hash}.mov");
        if (File.Exists(movPath) && new FileInfo(movPath).Length > 0)
        {
            var readyResult = new CustomPageRenderResult(hash, CustomPageRenderStatus.Ready, movPath, IsVideo: true);
            _renderStates[hash] = readyResult;
            return readyResult;
        }

        string pngPath = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, $"{hash}.png");
        if (File.Exists(pngPath) && new FileInfo(pngPath).Length > 0)
        {
            var readyResult = new CustomPageRenderResult(hash, CustomPageRenderStatus.Ready, pngPath, IsVideo: false);
            _renderStates[hash] = readyResult;
            return readyResult;
        }

        bool isVideo = isVideoHint ?? false;
        return new CustomPageRenderResult(hash, CustomPageRenderStatus.Pending, null, isVideo);
    }

    public void EnqueueRender(CustomPageRenderRequest request, bool force = false)
    {
        string hash = ComputeHash(request);
        if (!force)
        {
            CustomPageRenderResult cached = GetCachedResult(request);
            if (cached.Status == CustomPageRenderStatus.Ready)
            {
                return;
            }
        }

        bool isVideo = request.AnimationDurationSeconds.HasValue && request.AnimationDurationSeconds.Value > 0;
        _renderStates[hash] = new CustomPageRenderResult(hash, CustomPageRenderStatus.Pending, null, isVideo);
        _renderQueue.Writer.TryWrite(request);
    }

    private async Task ProcessQueueAsync()
    {
        try
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                if (await _renderQueue.Reader.WaitToReadAsync(_cts.Token))
                {
                    while (_renderQueue.Reader.TryRead(out CustomPageRenderRequest request))
                    {
                        try
                        {
                            await RenderAsync(request, _cts.Token);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Erro ao processar renderização de CustomPage na fila");
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento limpo do worker
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha fatal no loop de renderização de CustomPage");
        }
    }

    public async Task<CustomPageRenderResult> RenderAsync(
        CustomPageRenderRequest request,
        CancellationToken cancellationToken = default)
    {
        string hash = ComputeHash(request);
        bool isAnimated = request.AnimationDurationSeconds.HasValue && request.AnimationDurationSeconds.Value > 0;

        // Se já está pronto no cache e o arquivo existe, retornar imediatamente ("segundo pedido do mesmo conteúdo vem do cache")
        CustomPageRenderResult cached = GetCachedResult(request);
        if (cached.Status == CustomPageRenderStatus.Ready &&
            !string.IsNullOrEmpty(cached.ContentPath) &&
            File.Exists(cached.ContentPath))
        {
            _logger.LogDebug("CustomPage render {Hash} recuperado do cache", hash);
            return cached;
        }

        _renderStates[hash] = new CustomPageRenderResult(hash, CustomPageRenderStatus.Rendering, null, isAnimated);

        Directory.CreateDirectory(FileSystemLayout.ScreenLayoutCacheFolder);
        string ext = isAnimated ? "mov" : "png";
        string targetPath = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, $"{hash}.{ext}");

        try
        {
            string browserPath = await FindBrowserExecutableAsync(cancellationToken);
            if (string.IsNullOrEmpty(browserPath))
            {
                throw new InvalidOperationException("Navegador Chromium/Chrome/Edge não encontrado para renderizar CustomPage.");
            }

            var launchOptions = new LaunchOptions
            {
                Headless = true,
                ExecutablePath = browserPath,
                Args = new[]
                {
                    "--no-sandbox",
                    "--disable-gpu",
                    "--disable-dev-shm-usage"
                }
            };

            await using IBrowser browser = await Puppeteer.LaunchAsync(launchOptions);
            await using IPage page = await browser.NewPageAsync();

            int targetWidth = request.Width > 0 ? request.Width : 1920;
            int targetHeight = request.Height > 0 ? request.Height : 1080;
            await page.SetViewportAsync(new ViewPortOptions { Width = targetWidth, Height = targetHeight });

            // Segurança e determinismo: sem acesso à rede e com JavaScript da página desativado
            await page.SetRequestInterceptionAsync(true);
            page.Request += (_, e) => e.Request.AbortAsync();
            await page.SetJavaScriptEnabledAsync(false);

            string fullHtml = $@"<!DOCTYPE html>
<html>
<head>
<meta charset=""utf-8""/>
<style>
html, body {{
  margin: 0;
  padding: 0;
  width: 100%;
  height: 100%;
  background: transparent !important;
  overflow: hidden;
}}
{request.CssContent}
</style>
</head>
<body>
{request.HtmlContent}
</body>
</html>";

            await page.SetContentAsync(fullHtml);

            if (!isAnimated)
            {
                // Modo estático: gera 1 PNG transparente
                await page.ScreenshotAsync(targetPath, new ScreenshotOptions
                {
                    OmitBackground = true,
                    Type = ScreenshotType.Png
                });

                var readyResult = new CustomPageRenderResult(hash, CustomPageRenderStatus.Ready, targetPath, IsVideo: false);
                _renderStates[hash] = readyResult;
                _logger.LogInformation("CustomPage estático renderizado com sucesso para {Hash}", hash);
                return readyResult;
            }

            // Modo animado: gera quadros e codifica MOV com qtrle
            int fps = request.AnimationFps > 0 ? request.AnimationFps : 30;
            int totalFrames = request.AnimationDurationSeconds.Value * fps;

            string tempFramesDir = Path.Combine(Path.GetTempPath(), "hmcast_frames_" + hash + "_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempFramesDir);

            try
            {
                for (int i = 0; i < totalFrames; i++)
                {
                    double timeMs = (i / (double)fps) * 1000.0;
                    await page.EvaluateExpressionAsync($@"
                        document.getAnimations().forEach(anim => {{
                            anim.pause();
                            anim.currentTime = {timeMs.ToString(CultureInfo.InvariantCulture)};
                        }});
                    ");

                    string framePath = Path.Combine(tempFramesDir, $"frame_{i:D4}.png");
                    await page.ScreenshotAsync(framePath, new ScreenshotOptions
                    {
                        OmitBackground = true,
                        Type = ScreenshotType.Png
                    });
                }

                string ffmpegPath = await FindFFmpegExecutableAsync(cancellationToken);

                await Cli.Wrap(ffmpegPath)
                    .WithArguments(new[]
                    {
                        "-y",
                        "-framerate", fps.ToString(CultureInfo.InvariantCulture),
                        "-i", Path.Combine(tempFramesDir, "frame_%04d.png"),
                        "-c:v", "qtrle",
                        "-pix_fmt", "argb",
                        targetPath
                    })
                    .WithValidation(CommandResultValidation.ZeroExitCode)
                    .ExecuteAsync(cancellationToken);

                var readyResult = new CustomPageRenderResult(hash, CustomPageRenderStatus.Ready, targetPath, IsVideo: true);
                _renderStates[hash] = readyResult;
                _logger.LogInformation("CustomPage animado ({TotalFrames} frames) renderizado com sucesso para {Hash}", totalFrames, hash);
                return readyResult;
            }
            finally
            {
                if (Directory.Exists(tempFramesDir))
                {
                    try
                    {
                        Directory.Delete(tempFramesDir, true);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Falha ao remover diretório temporário de frames {Path}", tempFramesDir);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            var errorResult = new CustomPageRenderResult(hash, CustomPageRenderStatus.Error, null, isAnimated, ex.Message);
            _renderStates[hash] = errorResult;
            _logger.LogError(ex, "Falha na renderização de CustomPage ({Hash}): {Message}", hash, ex.Message);
            return errorResult;
        }
    }

    private async Task<string> FindBrowserExecutableAsync(CancellationToken cancellationToken)
    {
        IConfigElementRepository configRepo = _configElementRepository;
        IServiceScope scope = null;
        if (configRepo == null && _serviceScopeFactory != null)
        {
            scope = _serviceScopeFactory.CreateScope();
            configRepo = scope.ServiceProvider.GetService<IConfigElementRepository>();
        }

        try
        {
            if (configRepo != null)
            {
                var configPath = await configRepo.GetValue<string>(ConfigElementKey.BrowserPath, cancellationToken);
                if (configPath.IsSome && !string.IsNullOrWhiteSpace((string)configPath) && File.Exists((string)configPath))
                {
                    return (string)configPath;
                }
            }
        }
        finally
        {
            scope?.Dispose();
        }

        string envPath = Environment.GetEnvironmentVariable("CHROME_PATH") ??
                         Environment.GetEnvironmentVariable("PUPPETEER_EXECUTABLE_PATH") ??
                         Environment.GetEnvironmentVariable("BROWSER_PATH");

        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return envPath;
        }

        string[] candidates =
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe"),
            "/usr/bin/google-chrome",
            "/usr/bin/google-chrome-stable",
            "/usr/bin/chromium",
            "/usr/bin/chromium-browser",
            "/snap/bin/chromium",
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"
        };

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return string.Empty;
    }

    private async Task<string> FindFFmpegExecutableAsync(CancellationToken cancellationToken)
    {
        IConfigElementRepository configRepo = _configElementRepository;
        IServiceScope scope = null;
        if (configRepo == null && _serviceScopeFactory != null)
        {
            scope = _serviceScopeFactory.CreateScope();
            configRepo = scope.ServiceProvider.GetService<IConfigElementRepository>();
        }

        try
        {
            if (configRepo != null)
            {
                var configPath = await configRepo.GetValue<string>(ConfigElementKey.FFmpegPath, cancellationToken);
                if (configPath.IsSome && !string.IsNullOrWhiteSpace((string)configPath) && File.Exists((string)configPath))
                {
                    return (string)configPath;
                }
            }
        }
        finally
        {
            scope?.Dispose();
        }

        string envPath = Environment.GetEnvironmentVariable("ETV_FFMPEG_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return envPath;
        }

        string[] candidates =
        {
            @"C:\Users\Bros\Videos\ffmpeg.exe",
            @"C:\Program Files\DownloadHelper CoApp\ffmpeg.exe",
            @"C:\Program Files\FormatFactory5.22.0.0\ffmpeg.exe",
            "/usr/bin/ffmpeg",
            "/usr/local/bin/ffmpeg"
        };

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "ffmpeg";
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _renderQueue.Writer.TryComplete();
        try
        {
            await _workerTask;
        }
        catch
        {
            // Ignora cancelamento no encerramento
        }
        _cts.Dispose();
        GC.SuppressFinalize(this);
    }
}
