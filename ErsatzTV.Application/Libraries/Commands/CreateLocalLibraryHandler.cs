using System.Threading.Channels;
using ErsatzTV.Application.MediaSources;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.Libraries.Mapper;

namespace ErsatzTV.Application.Libraries;

public class CreateLocalLibraryHandler : LocalLibraryHandlerBase,
    IRequestHandler<CreateLocalLibrary, Either<BaseError, LocalLibraryViewModel>>
{
    private readonly ILibraryRepository _libraryRepository;
    private readonly IEntityLocker _entityLocker;
    private readonly ChannelWriter<IScannerBackgroundServiceRequest> _scannerWorkerChannel;

    public CreateLocalLibraryHandler(
        ChannelWriter<IScannerBackgroundServiceRequest> scannerWorkerChannel,
        IEntityLocker entityLocker,
        ILibraryRepository libraryRepository)
    {
        _scannerWorkerChannel = scannerWorkerChannel;
        _entityLocker = entityLocker;
        _libraryRepository = libraryRepository;
    }

    public async Task<Either<BaseError, LocalLibraryViewModel>> Handle(
        CreateLocalLibrary request,
        CancellationToken cancellationToken)
    {
        Validation<BaseError, LocalLibrary> validation = await Validate(request, cancellationToken);
        return await validation.Apply(localLibrary => PersistLocalLibrary(localLibrary, cancellationToken));
    }

    private async Task<LocalLibraryViewModel> PersistLocalLibrary(
        LocalLibrary localLibrary,
        CancellationToken cancellationToken)
    {
        await _libraryRepository.AddLocalLibrary(localLibrary, cancellationToken);

        if (_entityLocker.LockLibrary(localLibrary.Id))
        {
            await _scannerWorkerChannel.WriteAsync(new ForceScanLocalLibrary(localLibrary.Id), cancellationToken);
        }

        return ProjectToViewModel(localLibrary);
    }

    private Task<Validation<BaseError, LocalLibrary>> Validate(
        CreateLocalLibrary request,
        CancellationToken cancellationToken) =>
        MediaSourceMustExist(request, cancellationToken)
            .BindT(localLibrary => NameMustBeValid(request, localLibrary))
            .BindT(PathsMustBeFullyQualified)
            .BindT(localLibrary => PathsMustBeValid(_libraryRepository, localLibrary, cancellationToken));

    private Task<Validation<BaseError, LocalLibrary>> MediaSourceMustExist(
        CreateLocalLibrary request,
        CancellationToken cancellationToken) =>
        _libraryRepository.GetDefaultLocalMediaSource(cancellationToken)
            .MapT(lms => new LocalLibrary
            {
                Name = request.Name,
                Paths = request.Paths.Map(p => new LibraryPath { Path = p }).ToList(),
                MediaKind = request.MediaKind,
                MediaSourceId = lms.Id
            })
            .Map(o => o.ToValidation<BaseError>("LocalMediaSource does not exist."));
}
