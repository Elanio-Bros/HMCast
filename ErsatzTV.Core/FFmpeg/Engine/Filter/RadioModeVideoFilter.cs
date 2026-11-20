#nullable enable
using ErsatzTV.Core.FFmpeg.Engine.Environment;

namespace ErsatzTV.Core.FFmpeg.Engine.Filter;

/// <summary>
/// Filtro de Vídeo Preto para conteúdo puramente de áudio em canais de TV (Decisão D7 / T2.7 do HMCast 3.0).
/// Substitui o vídeo por uma cor sólida preta a 1fps quando um canal de televisão transmite conteúdo só de áudio.
/// Canais no modo Rádio (ChannelMode.Radio) geram saída de áudio puro com -vn (sem stream de vídeo).
/// </summary>
public class RadioModeVideoFilter : BaseFilter
{
    /// <summary>
    /// Substitui o vídeo original por fundo preto estático de 1fps.
    /// O filtro "color=c=black" cria um frame preto estático a 1fps.
    /// </summary>
    public override string Filter => "color=c=black:size=128x72:rate=1[v]";

    public override string[] FilterOptions => ["-filter_complex", Filter, "-map", "[v]", "-map", "0:a"];

    public override FrameState NextState(FrameState currentState) => currentState with
    {
        VideoFormat = "rawvideo"
    };
}
