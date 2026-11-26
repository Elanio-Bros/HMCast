using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using static ErsatzTV.Application.MediaCollections.Mapper;

namespace ErsatzTV.Application.MediaCollections;

public class CreateCollectionHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    ISearchTargets searchTargets) :
    IRequestHandler<CreateCollection, Either<BaseError, MediaCollectionViewModel>>
{
    public async Task<Either<BaseError, MediaCollectionViewModel>> Handle(
        CreateCollection request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, string> nameValidation = request.NotEmpty(c => c.Name)
            .Bind(_ => request.NotLongerThan(50)(c => c.Name));

        if (nameValidation.IsFail)
        {
            return nameValidation.FailToSeq().Head();
        }

        Either<BaseError, Collection> result =
            await mediaCollectionRepository.CreateCollection(request.Name, cancellationToken);

        foreach (Collection _ in result.RightToSeq())
        {
            searchTargets.SearchTargetsChanged();
        }

        return result.Map(ProjectToViewModel);
    }
}
