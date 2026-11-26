using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Search;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class CreateSmartCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ISearchTargets searchTargets,
    ISmartCollectionCache smartCollectionCache) :
    IRequestHandler<CreateSmartCollection, Either<BaseError, SmartCollectionViewModel>>
{
    public async Task<Either<BaseError, SmartCollectionViewModel>> Handle(
        CreateSmartCollection request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> nameValidation = request.NotEmpty(c => c.Name)
            .Bind(_ => request.NotLongerThan(50)(c => c.Name));

        if (nameValidation.IsFail)
        {
            return nameValidation.FailToSeq().Head();
        }

        Either<BaseError, SmartCollection> result = await mediaCollectionRepository.CreateSmartCollection(
            request.Name,
            request.Query,
            cancellationToken);

        foreach (SmartCollection _ in result.RightToSeq())
        {
            searchTargets.SearchTargetsChanged();
            await smartCollectionCache.Refresh(cancellationToken);
        }

        return result.Map(ProjectToViewModel);
    }
}
