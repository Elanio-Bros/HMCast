using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Application.Libraries;

public class MoveLocalLibraryPathHandler(
    ISearchIndex searchIndex,
    ISearchRepository searchRepository,
    IFallbackMetadataProvider fallbackMetadataProvider,
    ILanguageCodeService languageCodeService,
    ILibraryRepository libraryRepository,
    ILogger<MoveLocalLibraryPathHandler> logger)
    : IRequestHandler<MoveLocalLibraryPath, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        MoveLocalLibraryPath request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Parameters> validation = await Validate(request, cancellationToken);
        return await validation.Apply(parameters => MovePath(parameters, cancellationToken));
    }

    private async Task<Unit> MovePath(Parameters parameters, CancellationToken cancellationToken)
    {
        LibraryPath path = parameters.LibraryPath;
        LocalLibrary newLibrary = parameters.Library;

        await libraryRepository.MoveLibraryPath(path, newLibrary.Id, cancellationToken);

        List<int> ids = await libraryRepository.GetMediaItemIdsForLibraryPath(path.Id, cancellationToken);

        foreach (int id in ids)
        {
            Option<MediaItem> maybeMediaItem = await searchRepository.GetItemToIndex(id, cancellationToken);
            foreach (MediaItem mediaItem in maybeMediaItem)
            {
                logger.LogInformation(
                    "Moving item at {Path}",
                    await libraryRepository.GetMediaItemPath(mediaItem, cancellationToken));
                await searchIndex.UpdateItems(
                    searchRepository,
                    fallbackMetadataProvider,
                    languageCodeService,
                    [mediaItem]);
            }
        }

        return Unit.Default;
    }

    private async Task<Validation<BaseError, Parameters>> Validate(
        MoveLocalLibraryPath request,
        CancellationToken cancellationToken) =>
        (await LibraryPathMustExist(request, cancellationToken),
            await LocalLibraryMustExist(request, cancellationToken))
        .Apply((libraryPath, localLibrary) => new Parameters(libraryPath, localLibrary));

    private Task<Validation<BaseError, LibraryPath>> LibraryPathMustExist(
        MoveLocalLibraryPath request,
        CancellationToken cancellationToken) =>
        libraryRepository.GetLibraryPathWithLibrary(request.LibraryPathId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("LibraryPath does not exist."));

    private Task<Validation<BaseError, LocalLibrary>> LocalLibraryMustExist(
        MoveLocalLibraryPath request,
        CancellationToken cancellationToken) =>
        libraryRepository.GetLocalLibraryWithPaths(request.TargetLibraryId, cancellationToken)
            .Map(o => o.ToValidation<BaseError>("LocalLibrary does not exist"));

    private sealed record Parameters(LibraryPath LibraryPath, LocalLibrary Library);
}
