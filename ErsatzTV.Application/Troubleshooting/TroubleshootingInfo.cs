using ErsatzTV.Application.FFmpegProfiles;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine.Capabilities;

namespace ErsatzTV.Application.Troubleshooting;

public record TroubleshootingInfo(
    string Version,
    string NextVersion,
    string FFmpegVersion,
    Dictionary<string, string> Environment,
    List<CpuModel> Cpus,
    List<VideoControllerModel> VideoControllers,
    List<HealthCheckResultSummary> Health,
    FFmpegSettingsViewModel FFmpegSettings,
    List<FFmpegProfile> FFmpegProfiles,
    List<Channel> Channels,
    bool AviSynthDemuxer,
    bool AviSynthInstalled,
    string NvidiaCapabilities,
    string QsvCapabilities,
    string VaapiCapabilities,
    string VideoToolboxCapabilities);
