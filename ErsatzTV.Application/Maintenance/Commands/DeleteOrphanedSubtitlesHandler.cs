using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Maintenance;

public class DeleteOrphanedSubtitlesHandler(IMediaItemRepository mediaItemRepository)
    : IRequestHandler<DeleteOrphanedSubtitles, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteOrphanedSubtitles request,
        CancellationToken cancellationToken)
    {
        try
        {
            await mediaItemRepository.DeleteOrphanedSubtitles(cancellationToken);
            return Unit.Default;
        }
        catch (Exception ex)
        {
            return BaseError.New(ex.Message);
        }
    }
}
