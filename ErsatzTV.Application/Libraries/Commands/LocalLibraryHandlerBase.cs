using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Core.Libraries.LocalLibraryPaths;

namespace ErsatzTV.Application.Libraries;

public abstract class LocalLibraryHandlerBase
{
    protected static Task<Validation<BaseError, LocalLibrary>> NameMustBeValid(
        ILocalLibraryRequest request,
        LocalLibrary localLibrary) =>
        request.NotEmpty(c => c.Name)
            .Bind(_ => request.NotLongerThan(50)(c => c.Name))
            .Map(_ => localLibrary).AsTask();

    protected static Task<Validation<BaseError, LocalLibrary>> PathsMustBeFullyQualified(LocalLibrary localLibrary) =>
        localLibrary.Paths.Map(lp => lp.Path)
            .Find(path => !IsFullyQualified(path))
            .Match(
                path => Fail<BaseError, LocalLibrary>($"Path [{path}] must be an absolute path"),
                () => Success<BaseError, LocalLibrary>(localLibrary))
            .AsTask();

    protected static async Task<Validation<BaseError, LocalLibrary>> PathsMustBeValid(
        ILibraryRepository libraryRepository,
        LocalLibrary localLibrary,
        CancellationToken cancellationToken,
        int? existingLibraryId = null)
    {
        List<LocalLibrary> allLibraries = await libraryRepository.GetAllLocalWithPaths(cancellationToken);
        List<LocalPath> allPaths = allLibraries
            .Filter(ll => existingLibraryId == null || ll.Id != existingLibraryId)
            .SelectMany(ll => ll.Paths.Map(lp => new LocalPath(ll.MediaKind, lp.Path)))
            .ToList();

        var localPaths = localLibrary.Paths.Map(lp => new LocalPath(localLibrary.MediaKind, lp.Path)).ToList();

        // List<T>.Find shadows the LanguageExt Find extension
        return Optional(localPaths.Find(folder => allPaths.Any(f => Conflicts(f, folder))))
            .Match(
                folder => Fail<BaseError, LocalLibrary>($"Path [{folder.Path}] must not belong to another library path"),
                () => Success<BaseError, LocalLibrary>(localLibrary));
    }
}
