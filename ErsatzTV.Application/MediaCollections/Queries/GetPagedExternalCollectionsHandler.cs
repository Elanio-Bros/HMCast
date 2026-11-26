using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public class GetPagedExternalCollectionsHandler(IMediaCollectionRepository mediaCollectionRepository)
    : IRequestHandler<GetPagedExternalCollections, PagedExternalCollectionsViewModel>
{
    public async Task<PagedExternalCollectionsViewModel> Handle(
        GetPagedExternalCollections request,
        CancellationToken cancellationToken)
    {
        (int count, List<ExternalCollection> rawPage) = await mediaCollectionRepository.GetPagedExternalCollections(
            request.Query,
            request.PageNum,
            request.PageSize,
            cancellationToken);

        List<ExternalCollectionViewModel> page = rawPage
            .Select(e => new ExternalCollectionViewModel(
                e.Id,
                e.Name,
                e.Description,
                e.Provider,
                e.ExternalId,
                e.Url,
                e.AutoSync,
                e.SyncFrequencyHours,
                e.LastSync,
                e.LastSyncResult,
                e.ItemCount,
                e.CollectionId))
            .ToList();

        return new PagedExternalCollectionsViewModel(count, page);
    }
}
