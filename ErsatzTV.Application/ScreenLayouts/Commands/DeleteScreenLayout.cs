using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Commands;

public record DeleteScreenLayout(int Id) : IRequest<Either<BaseError, Unit>>;

public class DeleteScreenLayoutHandler(IScreenLayoutRepository screenLayoutRepository)
    : IRequestHandler<DeleteScreenLayout, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        DeleteScreenLayout request,
        CancellationToken cancellationToken)
    {
        await screenLayoutRepository.Delete(request.Id, cancellationToken);
        return Unit.Default;
    }
}
