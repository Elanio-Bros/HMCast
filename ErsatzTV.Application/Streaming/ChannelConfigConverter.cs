using System.Globalization;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Next;
using ErsatzTV.Core.Next.Config;
using Subtitle = ErsatzTV.Core.Next.Config.Subtitle;
using ErsatzTV.Core.FFmpeg;

namespace ErsatzTV.Application.Streaming;

public class ChannelConfigConverter(IConfigElementRepository configElementRepository, IFileSystem fileSystem)
    : IChannelConfigConverter
{
    public static readonly string ChannelConfigVersion = NextConstants.ChannelConfigVersion;

    public async Task<ChannelConfig> ToNext(
        ChannelViewModel channel,
        FFmpegProfileViewModel ffmpegProfile,
        Option<FrameRate> targetFramerate,
        CancellationToken cancellationToken)
    {
        var ffmpeg = new Ffmpeg
        {
            // next only keeps errors, so always pass the folder
            ReportsFolder = FileSystemLayout.FFmpegReportsFolder
        };

        Option<string> ffmpegPath = await configElementRepository.GetValue<string>(
            ConfigElementKey.FFmpegPath,
            cancellationToken);

        foreach (string path in ffmpegPath)
        {
            ffmpeg.FfmpegPath = path;
        }

        Option<string> ffprobePath = await configElementRepository.GetValue<string>(
            ConfigElementKey.FFprobePath,
            cancellationToken);

        foreach (string path in ffprobePath)
        {
            ffmpeg.FfprobePath = path;
        }

        // Option<bool> maybeSaveReports = await configElementRepository.GetValue<bool>(
        //     ConfigElementKey.FFmpegSaveReports,
        //     cancellationToken);

        bool audioCopy = ffmpegProfile.AudioFormat is FFmpegProfileAudioFormat.Copy;
        bool videoCopy = ffmpegProfile.VideoFormat is FFmpegProfileVideoFormat.Copy;

        // next transcodes items that it cannot copy, so copy profiles also need transcode settings
        var audioNormalization = new Audio
        {
            Mode = audioCopy ? StreamMode.Copy : StreamMode.Transcode,
            Format = ffmpegProfile.AudioFormat switch
            {
                FFmpegProfileAudioFormat.Ac3 => AudioFormat.Ac3,
                _ => AudioFormat.Aac
            },
            BitrateKbps = ffmpegProfile.AudioBitrate,
            BufferKbps = ffmpegProfile.AudioBufferSize,
            Channels = ffmpegProfile.AudioChannels,
            SampleRateHz = ffmpegProfile.AudioSampleRate * 1000
        };

        // next rejects loudness normalization with audio copy
        if (!audioCopy && ffmpegProfile.NormalizeLoudnessMode is NormalizeLoudnessMode.LoudNorm)
        {
            audioNormalization.NormalizeLoudness = true;
            audioNormalization.Loudness = new LoudnessClass
            {
                IntegratedTarget = ffmpegProfile.TargetLoudness
            };
        }

        string tonemapAlgorithm = ffmpegProfile.TonemapAlgorithm switch
        {
            FFmpegProfileTonemapAlgorithm.Clip => "clip",
            FFmpegProfileTonemapAlgorithm.Gamma => "gamma",
            FFmpegProfileTonemapAlgorithm.Reinhard => "reinhard",
            FFmpegProfileTonemapAlgorithm.Mobius => "mobius",
            FFmpegProfileTonemapAlgorithm.Hable => "hable",
            _ => "linear"
        };

        var videoNormalization = new Video
        {
            Mode = videoCopy ? StreamMode.Copy : StreamMode.Transcode,
            Format = ffmpegProfile.VideoFormat switch
            {
                FFmpegProfileVideoFormat.Hevc => VideoFormat.Hevc,
                FFmpegProfileVideoFormat.Mpeg2Video => VideoFormat.Mpeg2Video,
                _ => VideoFormat.H264
            },
            BitDepth = (ffmpegProfile.VideoFormat, ffmpegProfile.BitDepth) switch
            {
                (FFmpegProfileVideoFormat.Mpeg2Video, _) => 8,
                (_, FFmpegProfileBitDepth.TenBit) => 10,
                _ => 8
            },
            Accel = ffmpegProfile.HardwareAcceleration switch
            {
                HardwareAccelerationKind.Amf => AccelEnum.Amf,
                HardwareAccelerationKind.Nvenc => AccelEnum.Cuda,
                HardwareAccelerationKind.Qsv => AccelEnum.Qsv,
                HardwareAccelerationKind.Rkmpp => AccelEnum.Rkmpp,
                HardwareAccelerationKind.Vaapi => AccelEnum.Vaapi,
                HardwareAccelerationKind.VideoToolbox => AccelEnum.Videotoolbox,
                _ => null
            },
            Height = ffmpegProfile.Resolution.Height,
            Width = ffmpegProfile.Resolution.Width,
            BitrateKbps = ffmpegProfile.VideoBitrate,
            BufferKbps = ffmpegProfile.VideoBufferSize,
            ScalingMode = ffmpegProfile.ScalingBehavior switch
            {
                ScalingBehavior.Stretch => ScalingMode.Stretch,
                ScalingBehavior.Crop => ScalingMode.Crop,
                _ => ScalingMode.ScaleAndPad
            },
            Deinterlace = ffmpegProfile.DeinterlaceVideo,
            Filters = new Filters
            {
                Tonemap = new TonemapClass
                {
                    Tonemap = tonemapAlgorithm
                },
                TonemapOpencl = new TonemapOpenclClass
                {
                    Tonemap = tonemapAlgorithm
                },
                Libplacebo = new LibplaceboClass
                {
                    Tonemapping = tonemapAlgorithm
                }
            },
            VaapiDevice = ffmpegProfile.VaapiDevice,
            VaapiDriver = ffmpegProfile.VaapiDriver switch
            {
                VaapiDriver.iHD => VaapiDriverEnum.Ihd,
                VaapiDriver.i965 => VaapiDriverEnum.I965,
                VaapiDriver.RadeonSI => VaapiDriverEnum.Radeonsi,
                _ => null
            }
        };

        foreach (string frameRate in targetFramerate.Bind(ToNextFrameRate))
        {
            videoNormalization.FrameRate = frameRate;
        }

        var subtitleNormalization = new Subtitle
        {
            Mode = channel.NextEngineTextSubtitleMode switch
            {
                NextEngineTextSubtitleMode.Convert => SubtitleMode.Convert,
                _ => SubtitleMode.Burn
            },
            FontsFolder = FileSystemLayout.FontsCacheFolder
        };

        string playoutFolder = fileSystem.Path.Combine(FileSystemLayout.NextPlayoutsFolder, channel.Number, "current");

        return new ChannelConfig
        {
            Version = ChannelConfigVersion,
            Playout = new Core.Next.Config.Playout
            {
                Folder = playoutFolder
            },
            Ffmpeg = ffmpeg,
            Normalization = new Normalization
            {
                Audio = audioNormalization,
                Video = videoNormalization,
                Subtitle = subtitleNormalization
            },
            Fallback = new Fallback
            {
                ShowError = false
            }
        };
    }

    private const int MaxNextFrameRate = 240;

    // reject decimals
    public static Option<string> ToNextFrameRate(FrameRate frameRate)
    {
        string value = frameRate.RFrameRate.Trim();

        string[] parts = value.Split('/');
        if (parts.Length <= 2 && parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit)))
        {
            if (!long.TryParse(parts[0], out long num) ||
                !long.TryParse(parts.Length == 2 ? parts[1] : "1", out long den) ||
                num == 0 || den == 0 || num < den || num > den * MaxNextFrameRate)
            {
                return Option<string>.None;
            }

            return value;
        }

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double rate) ||
            rate < 1 || rate > MaxNextFrameRate)
        {
            return Option<string>.None;
        }

        double integer = Math.Round(rate);
        if (Math.Abs(rate - integer) < 0.001)
        {
            return ((long)integer).ToString(CultureInfo.InvariantCulture);
        }

        double ntsc = Math.Round(rate * 1.001);
        if (Math.Abs(rate * 1.001 - ntsc) < 0.005)
        {
            return $"{(long)ntsc * 1000}/1001";
        }

        return $"{(long)Math.Round(rate * 1000)}/1000";
    }

    public GraphicsLayer ToGraphicsLayer(ScreenLayoutElement element, string pngPath = null, ICustomPageRenderer customPageRenderer = null) =>
        ToGraphicsLayerStatic(element, pngPath, customPageRenderer);

    public static GraphicsLayer ToGraphicsLayerStatic(
        ScreenLayoutElement element,
        string pngPath = null,
        ICustomPageRenderer customPageRenderer = null)
    {
        if (element == null)
        {
            return null;
        }

        string uri = pngPath;
        if (string.IsNullOrWhiteSpace(uri))
        {
            switch (element.ElementType)
            {
                case ScreenLayoutElementType.Image:
                case ScreenLayoutElementType.Video:
                    uri = element.ContentPath;
                    break;

                case ScreenLayoutElementType.Text:
                    uri = !string.IsNullOrWhiteSpace(element.ContentPath) && File.Exists(element.ContentPath)
                        ? element.ContentPath
                        : Path.Combine(
                            FileSystemLayout.NextChannelConfigOverlaysFolder,
                            element.ScreenLayoutId.ToString(CultureInfo.InvariantCulture),
                            $"{element.Id.ToString(CultureInfo.InvariantCulture)}.png");
                    break;

                case ScreenLayoutElementType.CustomPage:
                    if (!string.IsNullOrWhiteSpace(element.ContentPath) && File.Exists(element.ContentPath))
                    {
                        uri = element.ContentPath;
                    }
                    else
                    {
                        int w = element.Width > 1.0 ? (int)Math.Round(element.Width) : 1920;
                        int h = element.Height > 1.0 ? (int)Math.Round(element.Height) : 1080;
                        int fps = element.AnimationFps > 0 ? element.AnimationFps : 30;

                        var req = new CustomPageRenderRequest(
                            element.HtmlContent,
                            element.CssContent,
                            element.AnimationDurationSeconds,
                            fps,
                            w,
                            h);

                        if (customPageRenderer != null)
                        {
                            CustomPageRenderResult cached = customPageRenderer.GetCachedResult(req);
                            if (cached?.Status == CustomPageRenderStatus.Ready && !string.IsNullOrWhiteSpace(cached.ContentPath) && File.Exists(cached.ContentPath))
                            {
                                uri = cached.ContentPath;
                            }
                        }

                        if (string.IsNullOrWhiteSpace(uri) && (!string.IsNullOrWhiteSpace(element.HtmlContent) || !string.IsNullOrWhiteSpace(element.CssContent)))
                        {
                            string raw = $"html:{element.HtmlContent}|css:{element.CssContent}|dur:{element.AnimationDurationSeconds}|fps:{fps}|w:{w}|h:{h}";
                            byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
                            string hash = Convert.ToHexString(hashBytes).ToLowerInvariant();

                            string movPath = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, $"{hash}.mov");
                            string pngCached = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, $"{hash}.png");

                            if (File.Exists(movPath) && new FileInfo(movPath).Length > 0)
                            {
                                uri = movPath;
                            }
                            else if (File.Exists(pngCached) && new FileInfo(pngCached).Length > 0)
                            {
                                uri = pngCached;
                            }
                        }
                    }

                    // Se CustomPage ainda não estiver pronto/gerado, ignorar defensivamente
                    if (string.IsNullOrWhiteSpace(uri) || !File.Exists(uri))
                    {
                        return null;
                    }
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(uri))
        {
            return null;
        }

        double hMargin = (element.X <= 1.0 ? element.X : element.X / 1920.0) * 100.0;
        double vMargin = (element.Y <= 1.0 ? element.Y : element.Y / 1080.0) * 100.0;
        double opacity = Math.Clamp(element.Opacity * 100.0, 0.0, 100.0);

        double? widthPercent = null;
        if (element.Width > 0)
        {
            double w = (element.Width <= 1.0 ? element.Width : element.Width / 1920.0) * 100.0;
            widthPercent = Math.Round(Math.Clamp(w, 0.0, 100.0), 2);
        }

        return new GraphicsLayer
        {
            Kind = GraphicsLayerKind.Media,
            Location = GraphicsLocation.TopLeft,
            HorizontalMarginPercent = Math.Round(hMargin, 2),
            VerticalMarginPercent = Math.Round(vMargin, 2),
            OpacityPercent = Math.Round(opacity, 2),
            WidthPercent = widthPercent,
            Source = new PlayoutItemSource
            {
                SourceType = SourceType.Local,
                Path = uri,
                Uri = uri
            }
        };
    }
}
