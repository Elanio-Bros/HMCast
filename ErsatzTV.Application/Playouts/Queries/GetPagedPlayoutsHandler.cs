using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Infrastructure.Data;
using LanguageExt;
using MediatR;
using Microsoft.EntityFrameworkCore;
using static ErsatzTV.Application.Playouts.Mapper;

namespace ErsatzTV.Application.Playouts;

public class GetPagedPlayoutsHandler(
    IDbContextFactory<TvContext> dbContextFactory,
    IPlayoutCalendarEvaluator calendarEvaluator)
    : IRequestHandler<GetPagedPlayouts, PagedPlayoutsViewModel>
{
    public async Task<PagedPlayoutsViewModel> Handle(
        GetPagedPlayouts request,
        CancellationToken cancellationToken)
    {
        await using TvContext dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        int count = await dbContext.Playouts.CountAsync(cancellationToken);

        IQueryable<Playout> query = dbContext.Playouts
            .AsNoTracking()
            .Include(p => p.Channel)
            .Include(p => p.ProgramSchedule)
            .Include(p => p.BuildStatus)
            .Include(p => p.CalendarRules)
            .Filter(p => p.Channel != null);

        if (!string.IsNullOrWhiteSpace(request.Query))
        {
            query = query.Where(p => EF.Functions.Like(p.Channel.Name, $"%{request.Query}%"));
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        List<Playout> playouts = await query
            .OrderBy(p => p.Channel.SortNumber)
            .Skip(request.PageNum * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        var playlistIds = playouts.Where(p => p.SourceKind == ProgramScheduleSourceKind.Playlist && p.SourceId.HasValue).Select(p => p.SourceId.Value).Distinct().ToList();
        var libraryIds = playouts.Where(p => p.SourceKind == ProgramScheduleSourceKind.Library && p.SourceId.HasValue).Select(p => p.SourceId.Value).Distinct().ToList();
        var collectionIds = playouts.Where(p => p.SourceKind == ProgramScheduleSourceKind.Collection && p.SourceId.HasValue).Select(p => p.SourceId.Value).Distinct().ToList();

        var playlistNames = playlistIds.Count > 0
            ? await dbContext.Playlists.Where(pl => playlistIds.Contains(pl.Id)).ToDictionaryAsync(pl => pl.Id, pl => pl.Name, cancellationToken)
            : new Dictionary<int, string>();

        var libraryNames = libraryIds.Count > 0
            ? await dbContext.Libraries.Where(l => libraryIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, cancellationToken)
            : new Dictionary<int, string>();

        var collectionNames = collectionIds.Count > 0
            ? await dbContext.Collections.Where(c => collectionIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken)
            : new Dictionary<int, string>();

        var page = new List<PlayoutNameViewModel>();
        foreach (Playout p in playouts)
        {
            string sourceName = p.SourceKind switch
            {
                ProgramScheduleSourceKind.Schedule => p.ProgramSchedule?.Name ?? (!string.IsNullOrWhiteSpace(p.ScheduleFile) ? System.IO.Path.GetFileName(p.ScheduleFile) : null),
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
