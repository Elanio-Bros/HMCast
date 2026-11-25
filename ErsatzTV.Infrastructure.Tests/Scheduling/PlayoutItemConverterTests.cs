using MediaStream = ErsatzTV.Core.Domain.MediaStream;
using System.Collections.Immutable;
using System.Text.Json;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.Emby;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Jellyfin;
using ErsatzTV.Core.Interfaces.Plex;
using ErsatzTV.Core.Security;
using ErsatzTV.Core.FFmpeg.Engine.State;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Scheduling;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using SkiaSharp;
using Testably.Abstractions.Testing;
using static LanguageExt.Prelude;
using Next = ErsatzTV.Core.Next;

namespace ErsatzTV.Infrastructure.Tests.Scheduling;

[TestFixture]
public class PlayoutItemConverterTests
{
    private const string VideoPath = "/media/movie.mkv";
    private MockFileSystem _fileSystem = null!;
    private PlayoutItemConverter _converter = null!;
    private Channel _channel = null!;
    private DateTimeOffset _start;

    [SetUp]
    public void SetUp()
    {
        _start = DateTimeOffset.UtcNow.AddDays(1);
        _fileSystem = new MockFileSystem();
        _fileSystem.Directory.CreateDirectory("/media");
        _fileSystem.File.WriteAllText(VideoPath, string.Empty);
        var plex = Substitute.For<IPlexPathReplacementService>();
        plex.GetReplacementPlexPath(default, default!, default, default).ReturnsForAnyArgs(VideoPath);
        var jellyfin = Substitute.For<IJellyfinPathReplacementService>();
        jellyfin.GetReplacementJellyfinPath(default, default!, default, default).ReturnsForAnyArgs(VideoPath);
        var emby = Substitute.For<IEmbyPathReplacementService>();
        emby.GetReplacementEmbyPath(default, default!, default, default).ReturnsForAnyArgs(VideoPath);

        var selector = Substitute.For<IFFmpegStreamSelector>();
        selector.SelectSubtitleStream(default!, default!, default!, default, default, default)
            .ReturnsForAnyArgs(call => Task.FromResult(
                call.Arg<ImmutableList<Subtitle>>().HeadOrNone()));
        _converter = new PlayoutItemConverter(
            _fileSystem, plex, jellyfin, emby,
            Substitute.For<ICustomStreamSelector>(), selector,
            Substitute.For<IDbContextFactory<TvContext>>(),
            Substitute.For<ILogger<PlayoutItemConverter>>());
        _channel = new Channel(Guid.NewGuid())
        {
            Number = "1",
            StreamSelectorMode = ChannelStreamSelectorMode.Default,
            FFmpegProfile = new FFmpegProfile { Resolution = new Resolution { Width = 1920, Height = 1080 } }
        };
    }

    [TestCase("jellyfin", null)]
    [TestCase("plex", "/library/streams/123")]
    [TestCase("emby", "media-source-id")]
    [TestCase("jellyfin-episode", null)]
    [TestCase("plex-episode", "/library/streams/123")]
    [TestCase("emby-episode", "media-source-id")]
    public async Task Server_sidecars_use_signed_subtitle_proxy(string server, string? path)
    {
        MediaItem movie = server switch
        {
            "jellyfin" => new JellyfinMovie(),
            "plex" => new PlexMovie(),
            "jellyfin-episode" => new JellyfinEpisode(),
            "plex-episode" => new PlexEpisode(),
            "emby-episode" => new EmbyEpisode(),
            _ => new EmbyMovie()
        };
        var subtitle = new Subtitle
        {
            Id = 9873, SubtitleKind = SubtitleKind.Sidecar, Codec = "subrip",
            StreamIndex = 100000, Path = path!
        };

        Next.PlayoutItem result = await Convert(movie, [subtitle]);
        Next.Source source = result.Tracks!.Subtitle!.Source!;
        source.SourceType.ShouldBe(Next.SourceType.Http);
        source.Path.ShouldBeNull();
        var uri = new Uri(source.Uri!);
        uri.AbsolutePath.ShouldBe("/internal/media/subtitle/9873");
        var query = uri.Query.TrimStart('?').Split('&')
            .Select(part => part.Split('=', 2)).ToDictionary(part => part[0], part => part[1]);
        InternalUrlSigner.Verify(query["exp"], query["sig"], "subtitle", "9873").ShouldBeTrue();
        long.Parse(query["exp"]).ShouldBe(_start.AddSeconds(30).AddHours(2).ToUnixTimeSeconds());
        query.ContainsKey("seekToMs").ShouldBeFalse();
        AssertTiming(source);
        subtitle.Path.ShouldBe(path);

        using JsonDocument json = JsonDocument.Parse(Next.Serialize.ToJson(new Next.Playout
        {
            Version = Next.NextConstants.PlayoutVersion, Items = [result]
        }));
        JsonElement serialized = json.RootElement.GetProperty("items")[0]
            .GetProperty("tracks").GetProperty("subtitle").GetProperty("source");
        serialized.GetProperty("source_type").GetString().ShouldBe("http");
        serialized.GetProperty("uri").GetString().ShouldBe(source.Uri);
    }

    [Test]
    public async Task Persisted_local_sidecar_uses_proxy_after_checking_file_exists()
    {
        _fileSystem.File.WriteAllText("/media/movie.srt", string.Empty);
        Next.PlayoutItem result = await Convert(new Movie(),
            [new Subtitle { Id = 123, SubtitleKind = SubtitleKind.Sidecar, Path = "/media/movie.srt" }]);
        Next.Source source = result.Tracks!.Subtitle!.Source!;
        source.SourceType.ShouldBe(Next.SourceType.Http);
        new Uri(source.Uri!).AbsolutePath.ShouldBe("/internal/media/subtitle/123");
        AssertTiming(source);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    [TestCase("/media/missing.srt")]
    public async Task Unavailable_local_sidecars_do_not_emit_subtitle_tracks(string? path)
    {
        var subtitle = new Subtitle { Id = 123, SubtitleKind = SubtitleKind.Sidecar, Path = path! };
        Next.PlayoutItem result = await Convert(new Movie(), [subtitle]);
        result.Tracks?.Subtitle.ShouldBeNull();
    }

    [TestCase("jellyfin", 0, null)]
    [TestCase("plex", 123, null)]
    [TestCase("emby", 123, "")]
    public async Task Unresolvable_server_sidecars_do_not_emit_subtitle_tracks(string server, int id, string? path)
    {
        Movie movie = server switch
        {
            "jellyfin" => new JellyfinMovie(),
            "plex" => new PlexMovie(),
            _ => new EmbyMovie()
        };
        Next.PlayoutItem result = await Convert(movie,
            [new Subtitle { Id = id, SubtitleKind = SubtitleKind.Sidecar, Path = path! }]);
        result.Tracks?.Subtitle.ShouldBeNull();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Extracted_subtitle_requires_existing_cache_file(bool exists)
    {
        string path = Path.Combine(FileSystemLayout.SubtitleCacheFolder, "movie.srt");
        if (exists)
        {
            _fileSystem.Directory.CreateDirectory(FileSystemLayout.SubtitleCacheFolder);
            _fileSystem.File.WriteAllText(path, string.Empty);
        }

        Next.PlayoutItem result = await Convert(new Movie(),
            [new Subtitle { SubtitleKind = SubtitleKind.Embedded, IsExtracted = true, Path = "movie.srt" }]);
        if (exists)
        {
            Next.Source source = result.Tracks!.Subtitle!.Source!;
            source.Path.ShouldBe(path);
            source.SourceType.ShouldBe(Next.SourceType.Local);
            AssertTiming(source);
        }
        else
        {
            result.Tracks?.Subtitle.ShouldBeNull();
        }
    }

    [TestCase("http://localhost:8409/subtitle.srt")]
    [TestCase("http://127.0.0.1:8409/subtitle.srt")]
    [TestCase("https://example.com/subtitle.srt")]
    public async Task Remote_subtitles_preserve_uri_and_media_timing(string uri)
    {
        Next.PlayoutItem result = await Convert(new Movie(),
            [new Subtitle { SubtitleKind = SubtitleKind.Sidecar, Path = uri }]);
        Next.Source source = result.Tracks!.Subtitle!.Source!;
        source.SourceType.ShouldBe(Next.SourceType.Http);
        source.Uri.ShouldBe(uri);
        AssertTiming(source);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Embedded_image_subtitle_has_effective_video_source(bool hasAudio)
    {
        Next.PlayoutItem result = await Convert(new Movie(),
            [new Subtitle { SubtitleKind = SubtitleKind.Embedded, Codec = "hdmv_pgs_subtitle", StreamIndex = 4 }],
            hasAudio);
        Next.TrackSelection track = result.Tracks!.Subtitle!;
        track.StreamIndex.ShouldBe(4);
        track.Source.ShouldBeNull();
        result.Tracks.Video.ShouldBeNull();
        Next.Source source = result.Source!;
        source.Path.ShouldBe(VideoPath);
        AssertTiming(source);
    }

    [Test]
    public async Task Music_video_uses_metadata_subtitles_when_credits_are_disabled()
    {
        _fileSystem.File.WriteAllText("/media/music.srt", string.Empty);
        Next.PlayoutItem result = await Convert(new MusicVideo(),
            [new Subtitle { SubtitleKind = SubtitleKind.Sidecar, Path = "/media/music.srt" }]);
        result.Tracks!.Subtitle!.Source!.Path.ShouldBe("/media/music.srt");
    }

    [Test]
    public async Task Generated_credits_do_not_apply_in_point_twice()
    {
        _channel.MusicVideoCreditsMode = ChannelMusicVideoCreditsMode.GenerateSubtitles;
        Next.PlayoutItem result = await Convert(new MusicVideo(), []);
        Next.Source source = result.Tracks!.Subtitle!.Source!;
        source.SourceType.ShouldBe(Next.SourceType.Http);
        source.Uri.ShouldEndWith("/internal/ffmpeg/music-video-credits/42?seekToMs=10000");
        source.InPointMs.ShouldBeNull();
        source.OutPointMs.ShouldBeNull();
    }

    [Test]
    public async Task Filtering_does_not_mutate_metadata_or_supplied_subtitles()
    {
        List<Subtitle> subtitles =
        [
            new() { SubtitleKind = SubtitleKind.Embedded, Codec = "eia_608" },
            new() { SubtitleKind = SubtitleKind.Sidecar, Codec = "dvd_subtitle" }
        ];
        await Convert(new JellyfinMovie(), subtitles);
        subtitles.Count.ShouldBe(2);
        await Convert(new JellyfinMovie(), subtitles, suppliedSubtitles: Some(subtitles));
        subtitles.Count.ShouldBe(2);
    }

    [TestCase("png", "png_pipe")]
    [TestCase("mjpeg", "jpeg_pipe")]
    [TestCase("webp", "webp_pipe")]
    [TestCase("gif", "gif")]
    public async Task Image_hint_has_image_format_name(string codec, string formatName)
    {
        Next.PlayoutItem result = await Convert(new Image(), [], hasAudio: false, videoCodec: codec);
        Next.ProbeHint hint = result.Source!.ProbeHint!;
        hint.FormatName.ShouldBe(formatName);
        hint.Video.ShouldHaveSingleItem().Codec.ShouldBe(codec);
    }

    [TestCase("/media/movie.avi", "avi")]
    [TestCase("/media/movie.AVI", "avi")]
    [TestCase(VideoPath, null)]
    public async Task Video_hint_identifies_avi(string path, string? formatName)
    {
        _fileSystem.File.WriteAllText(path, string.Empty);
        Next.PlayoutItem result = await Convert(new Movie(), [], path: path);
        result.Source!.ProbeHint!.FormatName.ShouldBe(formatName);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Song_uses_signed_song_background_as_video(bool hasCoverArt)
    {
        _channel.Id = 7;
        Next.PlayoutItem result = await Convert(new Song(), [], hasVideo: hasCoverArt, attachedPic: hasCoverArt);

        result.Source.ShouldBeNull();
        Next.Source audio = result.Tracks!.Audio!.Source!;
        audio.Path.ShouldBe(VideoPath);
        AssertTiming(audio);

        Next.Source video = result.Tracks.Video!.Source!;
        video.SourceType.ShouldBe(Next.SourceType.Http);
        var uri = new Uri(video.Uri!);
        uri.AbsolutePath.ShouldBe("/internal/ffmpeg/song-background/7/42");
        var query = uri.Query.TrimStart('?').Split('&')
            .Select(part => part.Split('=', 2)).ToDictionary(part => part[0], part => part[1]);
        InternalUrlSigner.Verify(query["exp"], query["sig"], "song-background", "7", "42").ShouldBeTrue();
        video.ProbeHint!.FormatName.ShouldBe("png_pipe");
        Next.VideoHint hint = video.ProbeHint.Video.ShouldHaveSingleItem();
        hint.Codec.ShouldBe("png");
        hint.Width.ShouldBe(1920);
        hint.Height.ShouldBe(1080);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Audio_only_item_uses_black_video(bool hasCoverArt)
    {
        Next.PlayoutItem result = await Convert(new Movie(), [], hasVideo: hasCoverArt, attachedPic: hasCoverArt);

        result.Source.ShouldBeNull();
        result.Tracks!.Audio!.Source!.Path.ShouldBe(VideoPath);
        Next.Source video = result.Tracks.Video!.Source!;
        video.SourceType.ShouldBe(Next.SourceType.Lavfi);
        video.Params.ShouldBe("color=c=black:s=1920x1080:r=30");
        video.ProbeHint!.FormatName.ShouldBeNull();
        video.ProbeHint.Video.ShouldHaveSingleItem().Codec.ShouldBe("rawvideo");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Radio_channel_with_song_uses_black_video_instead_of_song_background(bool hasCoverArt)
    {
        _channel.Id = 7;
        _channel.Mode = ChannelMode.Radio;
        Next.PlayoutItem result = await Convert(new Song(), [], hasVideo: hasCoverArt, attachedPic: hasCoverArt);

        result.Source.ShouldBeNull();
        result.Tracks.ShouldNotBeNull();
        result.Tracks.Video.ShouldNotBeNull();
        result.Tracks.Video.Source.ShouldNotBeNull();
        result.Tracks.Video.Source.SourceType.ShouldBe(Next.SourceType.Lavfi);
        result.Tracks.Video.Source.Params.ShouldBe("color=c=black:s=1920x1080:r=30");
        result.Tracks.Video.Source.ProbeHint.ShouldNotBeNull();
        result.Tracks.Video.Source.ProbeHint.Video.ShouldHaveSingleItem().Codec.ShouldBe("rawvideo");

        result.Tracks.Audio.ShouldNotBeNull();
        result.Tracks.Audio.Source.ShouldNotBeNull();
        result.Tracks.Audio.Source.Path.ShouldBe(VideoPath);
        result.Tracks.Audio.StreamIndex.ShouldBe(1);
    }

    [Test]
    public async Task Radio_channel_with_custom_profile_uses_black_video_with_specified_fps()
    {
        _channel.Mode = ChannelMode.Radio;
        _channel.FFmpegProfile.Resolution = new Resolution { Width = 640, Height = 360 };
        _channel.FFmpegProfile.FrameRate = "24";

        Next.PlayoutItem result = await Convert(new Movie(), [], hasVideo: false);

        result.Source.ShouldBeNull();
        result.Tracks.ShouldNotBeNull();
        result.Tracks.Video.ShouldNotBeNull();
        result.Tracks.Video.Source.ShouldNotBeNull();
        result.Tracks.Video.Source.SourceType.ShouldBe(Next.SourceType.Lavfi);
        result.Tracks.Video.Source.Params.ShouldBe("color=c=black:s=640x360:r=24");
        result.Tracks.Audio.ShouldNotBeNull();
        result.Tracks.Audio.StreamIndex.ShouldBe(1);
    }

    [Test]
    public async Task Radio_channel_with_low_cost_profile_uses_320x180_and_10fps()
    {
        _channel.Mode = ChannelMode.Radio;
        _channel.FFmpegProfile.Resolution = new Resolution { Width = 320, Height = 180 };
        _channel.FFmpegProfile.FrameRate = "10";

        Next.PlayoutItem result = await Convert(new Song(), [], hasVideo: false);

        result.Source.ShouldBeNull();
        result.Tracks.ShouldNotBeNull();
        result.Tracks.Video.ShouldNotBeNull();
        result.Tracks.Video.Source.ShouldNotBeNull();
        result.Tracks.Video.Source.SourceType.ShouldBe(Next.SourceType.Lavfi);
        result.Tracks.Video.Source.Params.ShouldBe("color=c=black:s=320x180:r=10");
        result.Tracks.Video.Source.ProbeHint.ShouldNotBeNull();
        result.Tracks.Video.Source.ProbeHint!.Video.ShouldHaveSingleItem();
        result.Tracks!.Video!.Source!.ProbeHint!.Video[0].Width.ShouldBe(320);
        result.Tracks!.Video!.Source!.ProbeHint!.Video[0].Height.ShouldBe(180);
        result.Tracks.Audio.ShouldNotBeNull();
    }

    [Test]
    public async Task Radio_channel_synthetic_black_video_D14_mutation_proof()
    {
        // D14 Mutation Proof:
        // No modo Rádio, o Next rejeita itens sem vídeo ("video input is required").
        // Portanto, a conversão DEVE garantir que tracks.video existe com source lavfi color=c=black.
        _channel.Mode = ChannelMode.Radio;

        Next.PlayoutItem result = await Convert(new Song(), []);

        result.Tracks.ShouldNotBeNull();
        result.Tracks.Video.ShouldNotBeNull();
        result.Tracks.Video.Source.ShouldNotBeNull();
        result.Tracks.Video.Source.SourceType.ShouldBe(Next.SourceType.Lavfi);
        result.Tracks.Video.Source.Params!.ShouldContain("color=c=black");
        result.Tracks.Video.Source.Params!.ShouldContain(":r=");
        result.Tracks.Audio.ShouldNotBeNull();
        result.Tracks.Audio.StreamIndex.ShouldNotBeNull();
    }

    [Test]
    public async Task Video_only_item_keeps_single_source()
    {
        Next.PlayoutItem result = await Convert(new Movie(), [], hasAudio: false);

        result.Source!.Path.ShouldBe(VideoPath);
        result.Source.ProbeHint!.Audio.ShouldBeEmpty();
        result.Tracks.ShouldBeNull();
    }

    [Test]
    public async Task Item_without_known_streams_keeps_source_as_video()
    {
        Next.PlayoutItem result = await Convert(new Movie(), [], hasAudio: false, hasVideo: false);

        result.Source!.Path.ShouldBe(VideoPath);
        result.Tracks.ShouldBeNull();
    }

    private async Task<Next.PlayoutItem> Convert(
        MediaItem mediaItem,
        List<Subtitle> subtitles,
        bool hasAudio = true,
        Option<List<Subtitle>> suppliedSubtitles = default,
        string path = VideoPath,
        string? videoCodec = null,
        bool hasVideo = true,
        bool attachedPic = false)
    {
        var version = new MediaVersion
        {
            Duration = TimeSpan.FromMinutes(2),
            MediaFiles = [new MediaFile { Path = path }],
            Streams = []
        };
        if (hasVideo)
        {
            version.Streams.Add(new MediaStream
            {
                MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = videoCodec!, AttachedPic = attachedPic
            });
        }

        if (hasAudio)
        {
            version.Streams.Add(new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 1 });
        }

        switch (mediaItem)
        {
            case Episode episode:
                episode.MediaVersions = [version];
                episode.EpisodeMetadata = [new EpisodeMetadata { Subtitles = subtitles }];
                break;
            case Movie movie:
                movie.MediaVersions = [version];
                movie.MovieMetadata = [new MovieMetadata { Subtitles = subtitles }];
                break;
            case MusicVideo musicVideo:
                musicVideo.MediaVersions = [version];
                musicVideo.MusicVideoMetadata = [new MusicVideoMetadata { Subtitles = subtitles }];
                break;
            case Image image:
                image.MediaVersions = [version];
                image.ImageMetadata = [new ImageMetadata()];
                break;
            case Song song:
                song.MediaVersions = [version];
                song.SongMetadata = [new SongMetadata { Subtitles = subtitles }];
                break;
        }

        var playoutItem = new PlayoutItem
        {
            Id = 42,
            MediaItem = mediaItem,
            Start = _start.UtcDateTime,
            Finish = _start.AddSeconds(30).UtcDateTime,
            InPoint = TimeSpan.FromSeconds(10),
            OutPoint = TimeSpan.FromSeconds(40)
        };
        Option<Next.PlayoutItem> result = await _converter.ToNext(
            Some(_channel), TimeSpan.Zero, playoutItem, suppliedSubtitles, true, CancellationToken.None);
        result.IsSome.ShouldBeTrue();
        return result.Match(item => item, () => throw new InvalidOperationException("No playout item"));
    }

    private static void AssertTiming(Next.Source source)
    {
        source.InPointMs.ShouldBe(10000);
        source.OutPointMs.ShouldBe(40000);
    }
}
