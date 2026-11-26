using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaItems;

public class GetRemoteStreamByIdHandler(IRemoteStreamRepository remoteStreamRepository)
    : IRequestHandler<GetRemoteStreamById, Option<RemoteStreamViewModel>>
{
    public async Task<Option<RemoteStreamViewModel>> Handle(
        GetRemoteStreamById request,
        CancellationToken cancellationToken) =>
        await remoteStreamRepository
            .GetById(request.RemoteStreamId, cancellationToken)
            .MapT(Mapper.ProjectToViewModel);
}
