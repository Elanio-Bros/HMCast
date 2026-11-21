#nullable enable

using ErsatzTV.Core.Domain;
using LanguageExt;

namespace ErsatzTV.Core.Interfaces.Streaming;

public interface IScreenLayoutEngine
{
    Option<ScreenLayout> ResolveActiveLayout(ProgramScheduleItem? scheduleItem, Playout? playout, Channel? channel);

    Option<ScreenLayout> ResolveActiveLayout(Playout? playout, Channel? channel);
}
