using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.MediaCards.Mapper;

namespace ErsatzTV.Application.MediaCards;

public class GetCollectionCardsHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    IMediaSourceRepository mediaSourceRepository) :
    IRequestHandler<GetCollectionCards, Either<BaseError, CollectionCardResultsViewModel>>
{
    public async Task<Either<BaseError, CollectionCardResultsViewModel>> Handle(
        GetCollectionCards request,
        CancellationToken cancellationToken)
    {
        Option<JellyfinMediaSource> maybeJellyfin = await mediaSourceRepository.GetAllJellyfin(cancellationToken)
            .Map(list => list.HeadOrNone());

        Option<EmbyMediaSource> maybeEmby = await mediaSourceRepository.GetAllEmby(cancellationToken)
            .Map(list => list.HeadOrNone());

        return await mediaCollectionRepository
            .GetCollectionForCards(request.Id, cancellationToken)
            .Map(c => c.ToEither(BaseError.New("Unable to load collection")))
            .MapT(c => ProjectToViewModel(c, maybeJellyfin, maybeEmby));
    }
}
