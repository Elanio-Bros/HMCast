using MediatR;

namespace ErsatzTV.Application.MediaCollections;

public record GetPagedExternalCollections(string Query, int PageNum, int PageSize)
    : IRequest<PagedExternalCollectionsViewModel>;
