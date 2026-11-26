using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using static ErsatzTV.Application.Playouts.Mapper;

namespace ErsatzTV.Application.Playouts;

public class GetPagedPlayoutsHandler(
    IPlayoutRepository playoutRepository,
    IChannelRepository channelRepository,
    IPlayoutCalendarEvaluator calendarEvaluator)
    : IRequestHandler<GetPagedPlayouts, PagedPlayoutsViewModel>
{
    public async Task<PagedPlayoutsViewModel> Handle(
        GetPagedPlayouts request,
        CancellationToken cancellationToken)
    {
        (int count, List<Playout> playouts) = await playoutRepository.GetPaged(
            request.Query,
            request.PageNum,
            request.PageSize,
            cancellationToken);

        DateTimeOffset now = DateTimeOffset.UtcNow;

        var playlistIds = playouts
            .Where(p => p.SourceKind == ProgramScheduleSourceKind.Playlist && p.SourceId.HasValue)
            .Select(p => p.SourceId.Value)
            .Distinct()
            .ToList();
        var libraryIds = playouts
            .Where(p => p.SourceKind == ProgramScheduleSourceKind.Library && p.SourceId.HasValue)
            .Select(p => p.SourceId.Value)
            .Distinct()
            .ToList();
        var collectionIds = playouts
            .Where(p => p.SourceKind == ProgramScheduleSourceKind.Collection && p.SourceId.HasValue)
            .Select(p => p.SourceId.Value)
            .Distinct()
            .ToList();

        Dictionary<int, string> playlistNames =
            await channelRepository.GetPlaylistNames(playlistIds, cancellationToken);
        Dictionary<int, string> libraryNames =
            await channelRepository.GetLibraryNames(libraryIds, cancellationToken);
        Dictionary<int, string> collectionNames =
            await channelRepository.GetCollectionNames(collectionIds, cancellationToken);

        var page = new List<PlayoutNameViewModel>();
        foreach (Playout p in playouts)
        {
            string sourceName = p.SourceKind switch
            {
                ProgramScheduleSourceKind.Schedule => p.ProgramSchedule?.Name ?? (!string.IsNullOrWhiteSpace(p.ScheduleFile) ? Path.GetFileName(p.ScheduleFile) : null),
                ProgramScheduleSourceKind.Folder => !string.IsNullOrWhiteSpace(p.Folder) ? p.Folder : null,
                ProgramScheduleSourceKind.Playlist => p.SourceId.HasValue && playlistNames.TryGetValue(p.SourceId.Value, out var n) ? n : null,
                ProgramScheduleSourceKind.Library => p.SourceId.HasValue && libraryNames.TryGetValue(p.SourceId.Value, out var n) ? n : null,
                ProgramScheduleSourceKind.Collection => p.SourceId.HasValue && collectionNames.TryGetValue(p.SourceId.Value, out var n) ? n : null,
                ProgramScheduleSourceKind.MediaItem => "Mídia",
                _ => null
            };

            page.Add(ProjectToViewModel(p, calendarEvaluator, now, sourceName));
        }

        return new PagedPlayoutsViewModel(count, page);
    }
}
