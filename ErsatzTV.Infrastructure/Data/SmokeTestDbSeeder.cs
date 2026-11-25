using System.Globalization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ErsatzTV.Infrastructure.Data;

public static class SmokeTestDbSeeder
{
    public static async Task SeedSmokeTestChannels(
        TvContext context,
        string smokeMediaDir,
        IScreenLayoutPngRenderer pngRenderer,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(smokeMediaDir) || !Directory.Exists(smokeMediaDir))
        {
            return;
        }

        // 1. Configura FFmpegPath e FFprobePath dinamicamente se ainda não configurados
        string ffmpegExe = FindExecutable("ffmpeg", context, ConfigElementKey.FFmpegPath);
        string ffprobeExe = FindExecutable("ffprobe", context, ConfigElementKey.FFprobePath);

        if (!string.IsNullOrWhiteSpace(ffmpegExe) && File.Exists(ffmpegExe))
        {
            ConfigElement ffmpegConfig = await context.ConfigElements
                .FirstOrDefaultAsync(c => c.Key == ConfigElementKey.FFmpegPath.Key, cancellationToken);
            if (ffmpegConfig == null)
            {
                await context.ConfigElements.AddAsync(new ConfigElement
                {
                    Key = ConfigElementKey.FFmpegPath.Key,
                    Value = ffmpegExe
                }, cancellationToken);
            }
            else
            {
                ffmpegConfig.Value = ffmpegExe;
            }
        }

        if (!string.IsNullOrWhiteSpace(ffprobeExe) && File.Exists(ffprobeExe))
        {
            ConfigElement ffprobeConfig = await context.ConfigElements
                .FirstOrDefaultAsync(c => c.Key == ConfigElementKey.FFprobePath.Key, cancellationToken);
            if (ffprobeConfig == null)
            {
                await context.ConfigElements.AddAsync(new ConfigElement
                {
                    Key = ConfigElementKey.FFprobePath.Key,
                    Value = ffprobeExe
                }, cancellationToken);
            }
            else
            {
                ffprobeConfig.Value = ffprobeExe;
            }
        }

        string timeoutSecStr = Environment.GetEnvironmentVariable("ETV_SMOKE_SEGMENTER_TIMEOUT_SECONDS");
        if (int.TryParse(timeoutSecStr, out int timeoutSec) && timeoutSec > 0)
        {
            ConfigElement timeoutConfig = await context.ConfigElements
                .FirstOrDefaultAsync(c => c.Key == ConfigElementKey.FFmpegSegmenterTimeout.Key, cancellationToken);
            if (timeoutConfig == null)
            {
                await context.ConfigElements.AddAsync(new ConfigElement
                {
                    Key = ConfigElementKey.FFmpegSegmenterTimeout.Key,
                    Value = timeoutSec.ToString(CultureInfo.InvariantCulture)
                }, cancellationToken);
            }
            else
            {
                timeoutConfig.Value = timeoutSec.ToString(CultureInfo.InvariantCulture);
            }
        }

        // Resolução FHD para TV
        Resolution res1080 = await context.Resolutions.FirstOrDefaultAsync(r => r.Width == 1920 && r.Height == 1080, cancellationToken)
            ?? await context.Resolutions.FirstAsync(cancellationToken);

        FFmpegProfile fhdProfile = await context.FFmpegProfiles.FirstOrDefaultAsync(p => p.Name == "1080p FHD", cancellationToken);
        if (fhdProfile == null)
        {
            fhdProfile = FFmpegProfile.New("1080p FHD", res1080);
            fhdProfile.VideoBitrate = 6000;
            fhdProfile.VideoBufferSize = 12000;
            fhdProfile.AudioBitrate = 192;
            fhdProfile.AudioBufferSize = 384;
            await context.FFmpegProfiles.AddAsync(fhdProfile, cancellationToken);
        }

        // Resolução mínima para Rádio (320x180 ou menor)
        Resolution minRes = await context.Resolutions.FirstOrDefaultAsync(r => r.Width == 320 && r.Height == 180, cancellationToken)
            ?? await context.Resolutions.FirstOrDefaultAsync(r => r.Width == 640 && r.Height == 360, cancellationToken)
            ?? await context.Resolutions.OrderBy(r => r.Width * r.Height).FirstAsync(cancellationToken);

        FFmpegProfile radioProfile = await context.FFmpegProfiles.FirstOrDefaultAsync(p => p.Name == "Rádio Web Mínima", cancellationToken)
            ?? await context.FFmpegProfiles.FirstOrDefaultAsync(p => p.Name == "Rádio Web", cancellationToken);
        if (radioProfile == null)
        {
            radioProfile = CreateRadioProfile(minRes);
            await context.FFmpegProfiles.AddAsync(radioProfile, cancellationToken);
        }
        else
        {
            radioProfile.ResolutionId = minRes.Id;
            radioProfile.Resolution = minRes;
            radioProfile.FrameRate = "10";
            radioProfile.VideoFormat = FFmpegProfileVideoFormat.H264;
            radioProfile.VideoBitrate = 64;
            radioProfile.VideoBufferSize = 128;
            radioProfile.NormalizeVideo = true;
            radioProfile.AudioFormat = FFmpegProfileAudioFormat.Aac;
            radioProfile.AudioBitrate = 192;
            radioProfile.AudioBufferSize = 384;
        }

        // 2. Media Source e Libraries
        LocalMediaSource mediaSource = await context.LocalMediaSources.FirstOrDefaultAsync(cancellationToken);
        if (mediaSource == null)
        {
            mediaSource = new LocalMediaSource();
            await context.LocalMediaSources.AddAsync(mediaSource, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);

        LocalLibrary videoLib = await context.LocalLibraries
            .Include(l => l.Paths)
            .FirstOrDefaultAsync(l => l.Name == "Smoke Video Library", cancellationToken);
        if (videoLib == null)
        {
            videoLib = new LocalLibrary
            {
                Name = "Smoke Video Library",
                MediaKind = LibraryMediaKind.Movies,
                MediaSourceId = mediaSource.Id,
                Paths = [new LibraryPath { Path = smokeMediaDir }]
            };
            await context.LocalLibraries.AddAsync(videoLib, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        LibraryPath videoLibraryPath = videoLib.Paths.First();

        LocalLibrary musicLib = await context.LocalLibraries
            .Include(l => l.Paths)
            .FirstOrDefaultAsync(l => l.Name == "Smoke Music Library", cancellationToken);
        if (musicLib == null)
        {
            musicLib = new LocalLibrary
            {
                Name = "Smoke Music Library",
                MediaKind = LibraryMediaKind.Songs,
                MediaSourceId = mediaSource.Id,
                Paths = [new LibraryPath { Path = smokeMediaDir }]
            };
            await context.LocalLibraries.AddAsync(musicLib, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        LibraryPath musicLibraryPath = musicLib.Paths.First();

        // 3. Arquivos de Mídia e Entidades
        string blueVideoPath = Path.Combine(smokeMediaDir, "test_video.mp4");
        string greenVideoPath = Path.Combine(smokeMediaDir, "test_fallback_green.mp4");
        string radioAudioPath = Path.Combine(smokeMediaDir, "test_radio.mp3");
        string redOverlayPath = Path.Combine(smokeMediaDir, "test_overlay_red.png");
        string yellowVideoOverlayPath = Path.Combine(smokeMediaDir, "yellow_overlay.mp4");
        string customPageOverlayPath = Path.Combine(smokeMediaDir, "custompage_overlay.png");

        Movie blueMovie = await context.Movies
            .Include(m => m.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .FirstOrDefaultAsync(m => m.MediaVersions.Any(mv => mv.MediaFiles.Any(mf => mf.Path == blueVideoPath)), cancellationToken);

        if (blueMovie == null)
        {
            blueMovie = new Movie
            {
                LibraryPathId = videoLibraryPath.Id,
                MediaVersions =
                [
                    new MediaVersion
                    {
                        Duration = TimeSpan.FromSeconds(60),
                        Width = 1920,
                        Height = 1080,
                        RFrameRate = "30/1",
                        MediaFiles = [new MediaFile { Path = blueVideoPath, PathHash = "hash-blue-video" }],
                        Streams =
                        [
                            new MediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" },
                            new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 1, Codec = "aac", Channels = 2 }
                        ]
                    }
                ],
                MovieMetadata = [new MovieMetadata { Title = "Test Video Blue", SortTitle = "Test Video Blue", Year = 2026 }]
            };
            await context.Movies.AddAsync(blueMovie, cancellationToken);
        }

        Movie greenMovie = await context.Movies
            .Include(m => m.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .FirstOrDefaultAsync(m => m.MediaVersions.Any(mv => mv.MediaFiles.Any(mf => mf.Path == greenVideoPath)), cancellationToken);

        if (greenMovie == null)
        {
            greenMovie = new Movie
            {
                LibraryPathId = videoLibraryPath.Id,
                MediaVersions =
                [
                    new MediaVersion
                    {
                        Duration = TimeSpan.FromSeconds(60),
                        Width = 1920,
                        Height = 1080,
                        RFrameRate = "30/1",
                        MediaFiles = [new MediaFile { Path = greenVideoPath, PathHash = "hash-green-video" }],
                        Streams =
                        [
                            new MediaStream { MediaStreamKind = MediaStreamKind.Video, Index = 0, Codec = "h264" },
                            new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 1, Codec = "aac", Channels = 2 }
                        ]
                    }
                ],
                MovieMetadata = [new MovieMetadata { Title = "Test Fallback Green", SortTitle = "Test Fallback Green", Year = 2026 }]
            };
            await context.Movies.AddAsync(greenMovie, cancellationToken);
        }

        Song radioSong = await context.Songs
            .Include(s => s.MediaVersions)
                .ThenInclude(mv => mv.MediaFiles)
            .FirstOrDefaultAsync(s => s.MediaVersions.Any(mv => mv.MediaFiles.Any(mf => mf.Path == radioAudioPath)), cancellationToken);

        if (radioSong == null)
        {
            radioSong = new Song
            {
                LibraryPathId = musicLibraryPath.Id,
                MediaVersions =
                [
                    new MediaVersion
                    {
                        Duration = TimeSpan.FromSeconds(30),
                        MediaFiles = [new MediaFile { Path = radioAudioPath, PathHash = "hash-radio-audio" }],
                        Streams =
                        [
                            new MediaStream { MediaStreamKind = MediaStreamKind.Audio, Index = 0, Codec = "mp3", Channels = 2 }
                        ]
                    }
                ],
                SongMetadata = [new SongMetadata { Title = "Test Radio Song", SortTitle = "Test Radio Song" }]
            };
            await context.Songs.AddAsync(radioSong, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);

        // 4. Coleção de Fallback
        Collection fallbackCollection = await context.Collections
            .Include(c => c.CollectionItems)
            .FirstOrDefaultAsync(c => c.Name == "Smoke Fallback Collection", cancellationToken);

        if (fallbackCollection == null)
        {
            fallbackCollection = new Collection
            {
                Name = "Smoke Fallback Collection",
                CollectionItems = [new CollectionItem { MediaItemId = greenMovie.Id }]
            };
            await context.Collections.AddAsync(fallbackCollection, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        // 5. ScreenLayout com Imagem, Vídeo, Texto e CustomPage
        ScreenLayout screenLayout = await context.ScreenLayouts
            .Include(s => s.Elements)
            .FirstOrDefaultAsync(s => s.Name == "Smoke ScreenLayout", cancellationToken);

        if (screenLayout == null)
        {
            screenLayout = new ScreenLayout
            {
                Name = "Smoke ScreenLayout",
                AspectRatio = "16:9",
                Elements =
                [
                    new ScreenLayoutElement
                    {
                        Name = "Red Overlay",
                        ElementType = ScreenLayoutElementType.Image,
                        ContentPath = redOverlayPath,
                        X = 100,
                        Y = 100,
                        Width = 200,
                        Height = 200,
                        Opacity = 1.0,
                        ZIndex = 1
                    },
                    new ScreenLayoutElement
                    {
                        Name = "Live Text",
                        ElementType = ScreenLayoutElementType.Text,
                        TextContent = "HMCast Ao Vivo",
                        X = 500,
                        Y = 100,
                        Width = 300,
                        Height = 60,
                        Opacity = 1.0,
                        ZIndex = 2
                    },
                    new ScreenLayoutElement
                    {
                        Name = "Yellow Video Overlay",
                        ElementType = ScreenLayoutElementType.Video,
                        ContentPath = yellowVideoOverlayPath,
                        X = 100,
                        Y = 500,
                        Width = 200,
                        Height = 200,
                        Opacity = 1.0,
                        ZIndex = 3
                    },
                    new ScreenLayoutElement
                    {
                        Name = "CustomPage Overlay",
                        ElementType = ScreenLayoutElementType.CustomPage,
                        ContentPath = customPageOverlayPath,
                        HtmlContent = "<html><body><div style='background:magenta;width:100%;height:100%;'></div></body></html>",
                        X = 500,
                        Y = 500,
                        Width = 200,
                        Height = 200,
                        Opacity = 1.0,
                        ZIndex = 4
                    }
                ]
            };
            await context.ScreenLayouts.AddAsync(screenLayout, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
        else
        {
            bool elementsAdded = false;
            if (!screenLayout.Elements.Any(e => e.ElementType == ScreenLayoutElementType.Video))
            {
                screenLayout.Elements.Add(new ScreenLayoutElement
                {
                    Name = "Yellow Video Overlay",
                    ElementType = ScreenLayoutElementType.Video,
                    ContentPath = yellowVideoOverlayPath,
                    X = 100,
                    Y = 500,
                    Width = 200,
                    Height = 200,
                    Opacity = 1.0,
                    ZIndex = 3
                });
                elementsAdded = true;
            }

            if (!screenLayout.Elements.Any(e => e.ElementType == ScreenLayoutElementType.CustomPage))
            {
                screenLayout.Elements.Add(new ScreenLayoutElement
                {
                    Name = "CustomPage Overlay",
                    ElementType = ScreenLayoutElementType.CustomPage,
                    ContentPath = customPageOverlayPath,
                    HtmlContent = "<html><body><div style='background:magenta;width:100%;height:100%;'></div></body></html>",
                    X = 500,
                    Y = 500,
                    Width = 200,
                    Height = 200,
                    Opacity = 1.0,
                    ZIndex = 4
                });
                elementsAdded = true;
            }

            if (elementsAdded)
            {
                await context.SaveChangesAsync(cancellationToken);
            }
        }

        // Pré-renderiza PNG do elemento de texto do ScreenLayout
        if (pngRenderer != null && screenLayout.Elements != null)
        {
            foreach (ScreenLayoutElement el in screenLayout.Elements)
            {
                el.ScreenLayoutId = screenLayout.Id;
                if (el.ElementType == ScreenLayoutElementType.Text)
                {
                    try
                    {
                        string renderedPath = await pngRenderer.RenderTextElement(el, 300, 60);
                        el.ContentPath = renderedPath;
                    }
                    catch
                    {
                        // Defensivo
                    }
                }
            }
            await context.SaveChangesAsync(cancellationToken);
        }

        // 6. Canais 1, 2, 3, 4
        // Canal 1: TV (IdleBehavior = PreCache para teste de aquecimento preditivo zero-delay)
        Channel channel1 = await context.Channels.FirstOrDefaultAsync(c => c.Number == "1", cancellationToken);
        if (channel1 == null)
        {
            channel1 = new Channel(Guid.NewGuid())
            {
                Number = "1",
                Name = "TV Test",
                Mode = ChannelMode.Television,
                FFmpegProfileId = fhdProfile.Id,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.PreCache
            };
            await context.Channels.AddAsync(channel1, cancellationToken);
        }
        else
        {
            channel1.Name = "TV Test";
            channel1.Mode = ChannelMode.Television;
            channel1.FFmpegProfileId = fhdProfile.Id;
            channel1.IsEnabled = true;
            channel1.IdleBehavior = ChannelIdleBehavior.PreCache;
        }

        // Canal 2: Rádio (com perfil de resolução mínima)
        Channel channel2 = await context.Channels.FirstOrDefaultAsync(c => c.Number == "2", cancellationToken);
        if (channel2 == null)
        {
            channel2 = new Channel(Guid.NewGuid())
            {
                Number = "2",
                Name = "Radio Test",
                Mode = ChannelMode.Radio,
                FFmpegProfileId = radioProfile.Id,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.KeepRunning
            };
            await context.Channels.AddAsync(channel2, cancellationToken);
        }
        else
        {
            channel2.Name = "Radio Test";
            channel2.Mode = ChannelMode.Radio;
            channel2.FFmpegProfileId = radioProfile.Id;
            channel2.IsEnabled = true;
            channel2.IdleBehavior = ChannelIdleBehavior.KeepRunning;
        }

        // Canal 3: Fallback (IdleBehavior = KeepRunning)
        Channel channel3 = await context.Channels
            .Include(c => c.FallbackSlate)
            .FirstOrDefaultAsync(c => c.Number == "3", cancellationToken);
        if (channel3 == null)
        {
            channel3 = new Channel(Guid.NewGuid())
            {
                Number = "3",
                Name = "Fallback Test",
                Mode = ChannelMode.Television,
                FFmpegProfileId = fhdProfile.Id,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.KeepRunning,
                FallbackSlate = new ChannelFallbackSlate
                {
                    Mode = FallbackSlateMode.Collection,
                    CollectionId = fallbackCollection.Id,
                    IsLoop = true
                }
            };
            await context.Channels.AddAsync(channel3, cancellationToken);
        }
        else
        {
            channel3.Name = "Fallback Test";
            channel3.Mode = ChannelMode.Television;
            channel3.FFmpegProfileId = fhdProfile.Id;
            channel3.IsEnabled = true;
            channel3.IdleBehavior = ChannelIdleBehavior.KeepRunning;
            if (channel3.FallbackSlate == null)
            {
                channel3.FallbackSlate = new ChannelFallbackSlate
                {
                    ChannelId = channel3.Id,
                    Mode = FallbackSlateMode.Collection,
                    CollectionId = fallbackCollection.Id,
                    IsLoop = true
                };
            }
            else
            {
                channel3.FallbackSlate.Mode = FallbackSlateMode.Collection;
                channel3.FallbackSlate.CollectionId = fallbackCollection.Id;
                channel3.FallbackSlate.IsLoop = true;
            }
        }

        // Canal 4: ScreenLayout (IdleBehavior = KeepRunning)
        Channel channel4 = await context.Channels.FirstOrDefaultAsync(c => c.Number == "4", cancellationToken);
        if (channel4 == null)
        {
            channel4 = new Channel(Guid.NewGuid())
            {
                Number = "4",
                Name = "ScreenLayout Test",
                Mode = ChannelMode.Television,
                FFmpegProfileId = fhdProfile.Id,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.KeepRunning,
                ScreenLayoutId = screenLayout.Id
            };
            await context.Channels.AddAsync(channel4, cancellationToken);
        }
        else
        {
            channel4.Name = "ScreenLayout Test";
            channel4.Mode = ChannelMode.Television;
            channel4.FFmpegProfileId = fhdProfile.Id;
            channel4.IsEnabled = true;
            channel4.IdleBehavior = ChannelIdleBehavior.KeepRunning;
            channel4.ScreenLayoutId = screenLayout.Id;
        }

        await context.SaveChangesAsync(cancellationToken);

        // 7. Playouts e Itens de Playout
        // Playout Canal 1 (TV): itens cobrindo agora
        await EnsurePlayoutItems(context, channel1.Id, blueMovie.Id, TimeSpan.FromSeconds(60), cancellationToken);

        // Playout Canal 2 (Rádio): itens cobrindo agora
        await EnsurePlayoutItems(context, channel2.Id, radioSong.Id, TimeSpan.FromSeconds(30), cancellationToken);

        // Playout Canal 3 (Fallback): Playout SEM itens (para forçar o fallback na lacuna)
        Playout playout3 = await context.Playouts.FirstOrDefaultAsync(p => p.ChannelId == channel3.Id, cancellationToken);
        if (playout3 == null)
        {
            playout3 = new Playout
            {
                ChannelId = channel3.Id,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                ScheduleKind = PlayoutScheduleKind.Sequential
            };
            await context.Playouts.AddAsync(playout3, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        // Playout Canal 4 (ScreenLayout): itens cobrindo agora
        await EnsurePlayoutItems(context, channel4.Id, blueMovie.Id, TimeSpan.FromSeconds(60), cancellationToken);

        // Canal 5: Timeline Consolidada com virada de 2 playouts concorrentes (T12.15) (IdleBehavior = KeepRunning)
        Channel channel5 = await context.Channels.FirstOrDefaultAsync(c => c.Number == "5", cancellationToken);
        if (channel5 == null)
        {
            channel5 = new Channel(Guid.NewGuid())
            {
                Number = "5",
                Name = "Transition Test",
                Mode = ChannelMode.Television,
                FFmpegProfileId = fhdProfile.Id,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.KeepRunning
            };
            await context.Channels.AddAsync(channel5, cancellationToken);
        }
        else
        {
            channel5.Name = "Transition Test";
            channel5.Mode = ChannelMode.Television;
            channel5.FFmpegProfileId = fhdProfile.Id;
            channel5.IsEnabled = true;
            channel5.IdleBehavior = ChannelIdleBehavior.KeepRunning;
        }

        await context.SaveChangesAsync(cancellationToken);

        // Playout 5A: Dias da Semana (Vídeo Azul, 60s)
        Playout playout5A = await context.Playouts
            .Include(p => p.CalendarRules)
            .FirstOrDefaultAsync(p => p.ChannelId == channel5.Id && p.CalendarMode == PlayoutCalendarMode.DiasDaSemana, cancellationToken);

        if (playout5A == null)
        {
            playout5A = new Playout
            {
                ChannelId = channel5.Id,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                ScheduleKind = PlayoutScheduleKind.Sequential,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                DaysToBuild = 2,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        DaysOfWeek = CalendarDayOfWeek.All,
                        DailyStartTime = TimeSpan.Zero,
                        DailyEndTime = TimeSpan.FromMinutes(23 * 60 + 59)
                    }
                ]
            };
            await context.Playouts.AddAsync(playout5A, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        DateTimeOffset nowOffset = DateTimeOffset.Now;
        DateTimeOffset transitionTime = nowOffset.AddSeconds(20);

        // Playout 5B: Datas Específicas com ano (Vídeo Verde, 60s) a partir de now + 8s (Nível 4 - Maior Precedência)
        Playout playout5B = await context.Playouts
            .Include(p => p.CalendarRules)
            .FirstOrDefaultAsync(p => p.ChannelId == channel5.Id && p.CalendarMode == PlayoutCalendarMode.DatasEspecificas, cancellationToken);

        if (playout5B == null)
        {
            playout5B = new Playout
            {
                ChannelId = channel5.Id,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                ScheduleKind = PlayoutScheduleKind.Sequential,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                DaysToBuild = 2,
                CalendarRules =
                [
                    new PlayoutCalendarRule
                    {
                        StartDate = transitionTime,
                        EndDate = transitionTime.AddDays(2)
                    }
                ]
            };
            await context.Playouts.AddAsync(playout5B, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
        else
        {
            var rule = playout5B.CalendarRules.FirstOrDefault();
            if (rule != null)
            {
                rule.StartDate = transitionTime;
                rule.EndDate = transitionTime.AddDays(2);
            }
            await context.SaveChangesAsync(cancellationToken);
        }

        // Criar/atualizar itens para Playout 5A (Vídeo Azul)
        List<PlayoutItem> oldItems5A = await context.PlayoutItems.Where(i => i.PlayoutId == playout5A.Id).ToListAsync(cancellationToken);
        context.PlayoutItems.RemoveRange(oldItems5A);

        DateTime cur5A = nowOffset.AddHours(-1).UtcDateTime;
        DateTime limit5A = nowOffset.AddHours(2).UtcDateTime;
        var items5A = new List<PlayoutItem>();
        while (cur5A < limit5A)
        {
            items5A.Add(new PlayoutItem
            {
                PlayoutId = playout5A.Id,
                MediaItemId = blueMovie.Id,
                Start = cur5A,
                Finish = cur5A.AddSeconds(60),
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(60)
            });
            cur5A = cur5A.AddSeconds(60);
        }
        await context.PlayoutItems.AddRangeAsync(items5A, cancellationToken);

        // Criar/atualizar itens para Playout 5B (Vídeo Verde) a partir de transitionTime
        List<PlayoutItem> oldItems5B = await context.PlayoutItems.Where(i => i.PlayoutId == playout5B.Id).ToListAsync(cancellationToken);
        context.PlayoutItems.RemoveRange(oldItems5B);

        DateTime cur5B = transitionTime.UtcDateTime;
        DateTime limit5B = transitionTime.AddHours(2).UtcDateTime;
        var items5B = new List<PlayoutItem>();
        while (cur5B < limit5B)
        {
            items5B.Add(new PlayoutItem
            {
                PlayoutId = playout5B.Id,
                MediaItemId = greenMovie.Id,
                Start = cur5B,
                Finish = cur5B.AddSeconds(60),
                InPoint = TimeSpan.Zero,
                OutPoint = TimeSpan.FromSeconds(60)
            });
            cur5B = cur5B.AddSeconds(60);
        }
        await context.PlayoutItems.AddRangeAsync(items5B, cancellationToken);

        // Canal 6: Sem playout e sem Fallback Slate (IdleBehavior = StopOnDisconnect)
        Channel channel6 = await context.Channels.FirstOrDefaultAsync(c => c.Number == "6", cancellationToken);
        if (channel6 == null)
        {
            channel6 = new Channel(Guid.NewGuid())
            {
                Number = "6",
                Name = "Clean Black Test",
                Mode = ChannelMode.Television,
                FFmpegProfileId = fhdProfile.Id,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.StopOnDisconnect,
                FallbackSlate = null
            };
            await context.Channels.AddAsync(channel6, cancellationToken);
        }
        else
        {
            channel6.Name = "Clean Black Test";
            channel6.Mode = ChannelMode.Television;
            channel6.FFmpegProfileId = fhdProfile.Id;
            channel6.IsEnabled = true;
            channel6.IdleBehavior = ChannelIdleBehavior.StopOnDisconnect;
            channel6.FallbackSlate = null;
        }

        // Canal 7: StopOnDisconnect Test (com playout contínuo de vídeo para testar desligamento por inatividade)
        Channel channel7 = await context.Channels.FirstOrDefaultAsync(c => c.Number == "7", cancellationToken);
        if (channel7 == null)
        {
            channel7 = new Channel(Guid.NewGuid())
            {
                Number = "7",
                Name = "StopOnDisconnect Test",
                Mode = ChannelMode.Television,
                FFmpegProfileId = fhdProfile.Id,
                IsEnabled = true,
                IdleBehavior = ChannelIdleBehavior.StopOnDisconnect
            };
            await context.Channels.AddAsync(channel7, cancellationToken);
        }
        else
        {
            channel7.Name = "StopOnDisconnect Test";
            channel7.Mode = ChannelMode.Television;
            channel7.FFmpegProfileId = fhdProfile.Id;
            channel7.IsEnabled = true;
            channel7.IdleBehavior = ChannelIdleBehavior.StopOnDisconnect;
        }

        await context.SaveChangesAsync(cancellationToken);

        // Playout Canal 7: itens cobrindo agora em loop contínuo
        await EnsurePlayoutItems(context, channel7.Id, blueMovie.Id, TimeSpan.FromSeconds(60), cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
    }

    public static FFmpegProfile CreateRadioProfile(Resolution minRes)
    {
        var radioProfile = FFmpegProfile.New("Rádio Web Mínima", minRes);
        radioProfile.FrameRate = "10";
        radioProfile.VideoFormat = FFmpegProfileVideoFormat.H264;
        radioProfile.VideoBitrate = 64;
        radioProfile.VideoBufferSize = 128;
        radioProfile.NormalizeVideo = true;
        radioProfile.AudioFormat = FFmpegProfileAudioFormat.Aac;
        radioProfile.AudioBitrate = 192;
        radioProfile.AudioBufferSize = 384;
        return radioProfile;
    }

    private static string FindExecutable(string name, TvContext context, ConfigElementKey configKey)
    {
        try
        {
            ConfigElement existing = context.ConfigElements.FirstOrDefault(c => c.Key == configKey.Key);
            if (existing != null && !string.IsNullOrWhiteSpace(existing.Value) && File.Exists(existing.Value))
            {
                return existing.Value;
            }
        }
        catch
        {
            // Contexto pode não estar pronto
        }

        string pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignora caminhos inválidos no PATH
            }
        }

        string[] commonPaths = OperatingSystem.IsWindows()
            ?
            [
                @"G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\" + name + ".exe",
                @"C:\Program Files\DownloadHelper CoApp\" + name + ".exe",
                @"C:\ffmpeg\bin\" + name + ".exe"
            ]
            : [ @"/usr/bin/" + name, @"/usr/local/bin/" + name ];

        foreach (string common in commonPaths)
        {
            if (File.Exists(common))
            {
                return common;
            }
        }

        return null;
    }

    private static async Task EnsurePlayoutItems(
        TvContext context,
        int channelId,
        int mediaItemId,
        TimeSpan itemDuration,
        CancellationToken cancellationToken)
    {
        Playout playout = await context.Playouts
            .Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.ChannelId == channelId, cancellationToken);

        if (playout == null)
        {
            playout = new Playout
            {
                ChannelId = channelId,
                PlayoutMode = ChannelPlayoutMode.Continuous,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                ScheduleKind = PlayoutScheduleKind.Sequential,
                SourceKind = ProgramScheduleSourceKind.MediaItem,
                SourceId = mediaItemId
            };
            await context.Playouts.AddAsync(playout, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
        else
        {
            playout.SourceKind = ProgramScheduleSourceKind.MediaItem;
            playout.SourceId = mediaItemId;
            await context.SaveChangesAsync(cancellationToken);
        }

        DateTime now = DateTime.UtcNow;
        DateTime startTarget = now.AddHours(-1);
        DateTime endTarget = now.AddDays(1);

        bool needsItems = !context.PlayoutItems.Any(i => i.PlayoutId == playout.Id && i.Start <= now && i.Finish >= now);
        if (needsItems)
        {
            List<PlayoutItem> oldItems = await context.PlayoutItems
                .Where(i => i.PlayoutId == playout.Id)
                .ToListAsync(cancellationToken);
            context.PlayoutItems.RemoveRange(oldItems);

            DateTime cur = startTarget;
            var newItems = new List<PlayoutItem>();
            while (cur < endTarget)
            {
                newItems.Add(new PlayoutItem
                {
                    PlayoutId = playout.Id,
                    MediaItemId = mediaItemId,
                    Start = cur,
                    Finish = cur + itemDuration,
                    InPoint = TimeSpan.Zero,
                    OutPoint = itemDuration
                });
                cur += itemDuration;
            }

            await context.PlayoutItems.AddRangeAsync(newItems, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
    }
}
