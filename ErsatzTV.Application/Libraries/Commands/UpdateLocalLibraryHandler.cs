using System.Threading.Channels;
using ErsatzTV.Application.MediaSources;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Libraries;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using static ErsatzTV.Application.Libraries.Mapper;

namespace ErsatzTV.Application.Libraries;

public class UpdateLocalLibraryHandler(
    ChannelWriter<IScannerBackgroundServiceRequest> scannerWorkerChannel,
    IEntityLocker entityLocker,
    ISearchIndex searchIndex,
    ILibraryRepository libraryRepository)
    : LocalLibraryHandlerBase, IRequestHandler<UpdateLocalLibrary, Either<BaseError, LocalLibraryViewModel>>
{
    public async Task<Either<BaseError, LocalLibraryViewModel>> Handle(
        UpdateLocalLibrary request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, Parameters> validation = await Validate(request, cancellationToken);
        return await validation.Apply(parameters => UpdateLocalLibrary(parameters, cancellationToken));
    }

    private async Task<LocalLibraryViewModel> UpdateLocalLibrary(
        Parameters parameters,
        CancellationToken cancellationToken)
    {
        (LocalLibrary existing, LocalLibrary incoming) = parameters;
        existing.Name = incoming.Name;

        var toAdd = incoming.Paths
            .Filter(p => existing.Paths.All(ep => LocalLibraryPaths.NormalizePath(ep.Path) != LocalLibraryPaths.NormalizePath(p.Path)))
            .ToList();
        var toRemove = existing.Paths
            .Filter(ep => incoming.Paths.All(p => LocalLibraryPaths.NormalizePath(p.Path) != LocalLibraryPaths.NormalizePath(ep.Path)))
            .ToList();

        var toRemoveIds = toRemove.Map(lp => lp.Id).ToHashSet();

        (int changeCount, List<int> itemsToRemove) = await libraryRepository.UpdateLocalLibrary(
            existing.Id,
            incoming.Name,
            toAdd,
            toRemoveIds,
            cancellationToken);

        existing.Paths.RemoveAll(lp => toRemoveIds.Contains(lp.Id));
        existing.Paths.AddRange(toAdd);

        if (changeCount > 0)
        {
            await searchIndex.RemoveItems(itemsToRemove);
            searchIndex.Commit();

            if (entityLocker.LockLibrary(existing.Id))
            {
                await scannerWorkerChannel.WriteAsync(new ForceScanLocalLibrary(existing.Id), cancellationToken);
            }
        }

        return ProjectToViewModel(existing);
    }

    private Task<Validation<BaseError, Parameters>> Validate(
        UpdateLocalLibrary request,
        CancellationToken cancellationToken) =>
        LocalLibraryMustExist(request, cancellationToken)
            .BindT(parameters => NameMustBeValid(request, parameters.Incoming).MapT(_ => parameters))
            .BindT(parameters => PathsMustBeFullyQualified(parameters.Incoming).MapT(_ => parameters))
            .BindT(parameters => PathsMustBeValid(libraryRepository, parameters.Incoming, cancellationToken, parameters.Existing.Id)
                .MapT(_ => parameters));

    private Task<Validation<BaseError, Parameters>> LocalLibraryMustExist(
        UpdateLocalLibrary request,
        CancellationToken cancellationToken) =>
        libraryRepository.GetLocalLibraryWithPaths(request.Id, cancellationToken)
            .MapT(existing =>
            {
                var incoming = new LocalLibrary
                {
                    Name = request.Name,
                    Paths = request.Paths.Map(p => new LibraryPath { Id = p.Id, Path = p.Path }).ToList(),
                    MediaKind = existing.MediaKind,
                    MediaSourceId = existing.Id
                };

                return new Parameters(existing, incoming);
            })
            .Map(o => o.ToValidation<BaseError>("LocalLibrary does not exist."));

    private sealed record Parameters(LocalLibrary Existing, LocalLibrary Incoming);
}
