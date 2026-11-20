using ErsatzTV.Core.FFmpeg;
using CliWrap;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.FFmpeg.Engine;

namespace ErsatzTV.Core.Interfaces.FFmpeg;

public interface IMpegTsScriptService
{
    Task RefreshScripts(CancellationToken cancellationToken);

    List<MpegTsScript> GetScripts();

    Task<Option<Command>> Execute(MpegTsScript script, Channel channel, string hlsUrl, string ffmpegPath);
}
