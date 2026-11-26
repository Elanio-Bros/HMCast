using System.Globalization;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.Playouts.Mapper;

namespace ErsatzTV.Application.Playouts;

public class GetFuturePlayoutItemsByIdHandler(IPlayoutRepository playoutRepository)
    : IRequestHandler<GetFuturePlayoutItemsById, PagedPlayoutItemsViewModel>
{
    public async Task<PagedPlayoutItemsViewModel> Handle(
        GetFuturePlayoutItemsById request,
        CancellationToken cancellationToken)
    {
        DateTime now = DateTimeOffset.Now.UtcDateTime;

        FuturePlayoutItemsPage result = await playoutRepository.GetFuturePlayoutItems(
            request.PlayoutId,
            request.ShowFiller,
            now,
            request.PageNum,
            request.PageSize,
            cancellationToken);

        List<PlayoutItemViewModel> page = result.Entries.Select(entry =>
        {
            if (entry.Item is not null)
            {
                return ProjectToViewModel(entry.Item);
            }

            PlayoutGap gap = entry.Gap;
            TimeSpan gapDuration = gap.Finish - gap.Start;
            return new PlayoutItemViewModel(
                "UNSCHEDULED",
                gap.StartOffset,
                gap.FinishOffset,
                TimeSpan.FromSeconds(Math.Round(gapDuration.TotalSeconds)).ToString(
                    gapDuration.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss",
                    CultureInfo.CurrentCulture.DateTimeFormat),
                string.Empty,
                None);
        }).ToList();

        return new PagedPlayoutItemsViewModel(result.TotalCount, page);
    }
}
