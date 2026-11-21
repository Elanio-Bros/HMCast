using System.Diagnostics;
using CliWrap;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Images;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Errors;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Iptv;
using ErsatzTV.Extensions;
using ErsatzTV.Filters;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[ServiceFilter(typeof(ConditionalIptvAuthorizeFilter))]
public class IptvController : StreamingControllerBase
{
    private readonly IFFmpegSegmenterService _ffmpegSegmenterService;
    private readonly IChannelPreCacheService _channelPreCacheService;
    private readonly ILogger<IptvController> _logger;
    private readonly IMediator _mediator;

    public IptvController(
        IMediator mediator,
        IGraphicsEngine graphicsEngine,
        ILogger<IptvController> logger,
        IFFmpegSegmenterService ffmpegSegmenterService,
        IChannelPreCacheService channelPreCacheService)
        : base(graphicsEngine, logger)
    {
        _mediator = mediator;
        _logger = logger;
        _ffmpegSegmenterService = ffmpegSegmenterService;
        _channelPreCacheService = channelPreCacheService;
    }

    [HttpHead("iptv/channels.m3u")]
    [HttpGet("iptv/channels.m3u")]
    public Task<IActionResult> GetChannelPlaylist(
        [FromQuery]
        string mode = "mixed") =>
        _mediator.Send(
                new GetChannelPlaylist(
                    Request.Scheme,
                    Request.Host.ToString(),
                    Request.PathBase,
                    mode,
                    Request.Headers.UserAgent,
                    Request.Query["access_token"]))
            .Map<ChannelPlaylist, IActionResult>(Ok);

    [HttpHead("iptv/xmltv.xml")]
    [HttpGet("iptv/xmltv.xml")]
    public Task<IActionResult> GetGuide() =>
        _mediator.Send(
                new GetChannelGuide(
                    Request.Scheme,
                    Request.Host.ToString(),
                    Request.PathBase,
                    Request.Query["access_token"]))
            .ToActionResult();

    [HttpHead("iptv/hdhr/channel/{channelNumber}.ts")]
    [HttpGet("iptv/hdhr/channel/{channelNumber}.ts")]
    public Task<IActionResult> GetHDHRVideo(string channelNumber, [FromQuery] string mode = "ts")
    {
        // don't redirect to the correct channel mode for HDHR clients; always use TS
        if (mode != "ts" && mode != "ts-legacy")
        {
            mode = "ts";
        }

        return GetTransportStreamVideo(channelNumber, mode);
    }

    [HttpHead("iptv/channel/{channelNumber}.ts")]
    [HttpGet("iptv/channel/{channelNumber}.ts")]
    public async Task<IActionResult> GetTransportStreamVideo(
        string channelNumber,
        [FromQuery]
        string mode = null)
    {
        Option<ChannelViewModel> maybeChannel = await _mediator.Send(new GetChannelByNumber(channelNumber));
        if (maybeChannel.IsNone || !await maybeChannel.Map(c => c.IsEnabled).IfNoneAsync(false))
        {
            return NotFound();
        }

        return Redirect($"~/iptv/channel/{channelNumber}.m3u8{AccessTokenQuery()}");
    }

    [HttpHead("iptv/channel/{channelNumber}.m3u8")]
    [HttpGet("iptv/channel/{channelNumber}.m3u8")]
    public async Task<IActionResult> GetHttpLiveStreamingVideo(
        string channelNumber,
        CancellationToken cancellationToken,
        [FromQuery]
        string mode = "mixed",
        [FromQuery]
        bool subtitles = true)
    {
        Option<ChannelViewModel> maybeChannel = await _mediator.Send(
            new GetChannelByNumber(channelNumber),
            cancellationToken);
        if (maybeChannel.IsNone || !await maybeChannel.Map(c => c.IsEnabled).IfNoneAsync(false))
        {
            return NotFound();
        }

        string actualMode = mode switch
        {
            "segmenter-v2" => "segmenter-v2",
            "segmenter-fmp4" => "segmenter-fmp4",
            _ => "segmenter"
        };

        _logger.LogDebug(
            "Starting ffmpeg next session for channel {Channel}, mode {Mode}",
            channelNumber,
            actualMode);

        var request = new StartFFmpegNextSession(
            channelNumber,
            actualMode,
            Request.Scheme,
            Request.Host.ToString(),
            Request.PathBase,
            AccessTokenQuery(),
            subtitles);

        Either<BaseError, string> result = await _mediator.Send(request, cancellationToken);
        return result.Match<IActionResult>(
            multiVariantPlaylist =>
            {
                _logger.LogDebug(
                    "Session started; returning multi-variant playlist for channel {Channel}",
                    channelNumber);

                return Content(multiVariantPlaylist, "application/vnd.apple.mpegurl");
            },
            error =>
            {
                switch (error)
                {
                    case ChannelSessionAlreadyActive active:
                        _logger.LogDebug(
                            "Session is already active; returning multi-variant playlist for channel {Channel}",
                            channelNumber);

                        return Content(active.MultiVariantPlaylist, "application/vnd.apple.mpegurl");
                    default:
                        _logger.LogWarning(
                            "Failed to start segmenter for channel {ChannelNumber}: {Error}",
                            channelNumber,
                            error.ToString());
                        return NotFound();
                }
            });
    }

    [HttpHead("iptv/logos/{fileName:hex}")]
    [HttpGet("iptv/logos/{fileName:hex}")]
    [HttpHead("iptv/logos/{fileName:hex}.jpg")]
    [HttpGet("iptv/logos/{fileName:hex}.jpg")]
    public async Task<IActionResult> GetImage(string fileName, [FromQuery] string contentType)
    {
        Either<BaseError, CachedImagePathViewModel> cachedImagePath =
            await _mediator.Send(new GetCachedImagePath(fileName, ArtworkKind.Logo, contentType));
        return cachedImagePath.Match<IActionResult>(
            Left: _ => new NotFoundResult(),
            Right: r => new PhysicalFileResult(r.FileName, r.MimeType));
    }

    private string AccessTokenQuery() => string.IsNullOrWhiteSpace(Request.Query["access_token"])
        ? string.Empty
        : $"?access_token={Request.Query["access_token"]}";
}
