using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Streaming;
using LanguageExt;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Core.Streaming;

public class ScreenLayoutEngine : IScreenLayoutEngine
{
    private readonly ILogger<ScreenLayoutEngine> _logger;

    public ScreenLayoutEngine(ILogger<ScreenLayoutEngine> logger)
    {
        _logger = logger;
    }

    public Option<ScreenLayout> ResolveActiveLayout(ProgramScheduleItem scheduleItem, Playout playout, Channel channel)
    {
        // Prioridade de resolução de layout: faixa (scheduleItem) > playout > canal
        if (scheduleItem?.ScreenLayout != null)
        {
            return Option<ScreenLayout>.Some(scheduleItem.ScreenLayout);
        }

        if (playout?.ScreenLayout != null)
        {
            return Option<ScreenLayout>.Some(playout.ScreenLayout);
        }

        if (channel?.ScreenLayout != null)
        {
            return Option<ScreenLayout>.Some(channel.ScreenLayout);
        }

        return Option<ScreenLayout>.None;
    }

    public Option<ScreenLayout> ResolveActiveLayout(Playout playout, Channel channel) =>
        ResolveActiveLayout(null, playout, channel);
}
