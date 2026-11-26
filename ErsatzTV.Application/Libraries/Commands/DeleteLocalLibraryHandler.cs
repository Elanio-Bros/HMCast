using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;

namespace ErsatzTV.Application.Libraries;

public class DeleteLocalLibraryHandler(ILibraryRepository libraryRepository, ISearchIndex searchIndex)
    : LocalLibraryHandlerBase, IRequestHandler<DeleteLocalLibrary, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteLocalLibrary request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, LocalLibrary> validation = await LocalLibraryMustExist(request, cancellationToken);
        return await validation.Apply(localLibrary => DoDeletion(localLibrary, cancellationToken));
    }

    private async Task<Unit> DoDeletion(LocalLibrary localLibrary, CancellationToken cancellationToken)
    {
        List<int> ids = await libraryRepository.GetMediaItemIdsForLibrary(localLibrary.Id, cancellationToken);

        await searchIndex.RemoveItems(ids);
        searchIndex.Commit();

        await libraryRepository.DeleteLocalLibrary(localLibrary, cancellationToken);

        return Unit.Default;
    }

    private Task<Validation<BaseError, LocalLibrary>> LocalLibraryMustExist(
        DeleteLocalLibrary request,
        CancellationToken cancellationToken) =>
        libraryRepository.GetLocalLibraryWithPaths(request.LocalLibraryId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>($"Local library {request.LocalLibraryId} does not exist."));
}
