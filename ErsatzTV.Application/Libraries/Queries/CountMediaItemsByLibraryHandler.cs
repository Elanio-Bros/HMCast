using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Libraries;

public class CountMediaItemsByLibraryHandler(ILibraryRepository libraryRepository)
    : IRequestHandler<CountMediaItemsByLibrary, int>
{
    public Task<int> Handle(CountMediaItemsByLibrary request, CancellationToken cancellationToken) =>
        libraryRepository.CountMediaItemsByLibrary(request.LibraryId, cancellationToken);
}
